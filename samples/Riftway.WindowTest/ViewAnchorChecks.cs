using System.Diagnostics;
using System.Net;
using System.Text;
using Riftway;

/// <summary>BrowserWindow.AttachViewToElement: a WebContentsView following an element of the host page (bounds, clipping,
/// visibility, removal, freezing), with its page isolated from the host (own partition, no bridge). Input is synthetic
/// (ExecuteJavaScriptAsync, SendInputEvent): it proves the page and host logic, not a real mouse.</summary>
static class ViewAnchorChecks
{
    internal const string Name = "view-anchor";

    internal delegate void CheckFn(string name, bool pass, object? detail = null);

    // The host page: magenta around the anchors, so a screen pixel tells the guest's green from the host. Besides the
    // scrolled anchor: edge cases for the clip walk, a custom-element anchor, and one that no attachment follows.
    const string HostPage = """
        <!doctype html><title>anchor host</title>
        <style>
          html, body { margin: 0; background: #ff00ff; }
          #scroller { position: absolute; left: 40px; top: 30px; width: 400px; height: 300px; overflow: auto; }
          #spacer { height: 120px; }
          #anchor { width: 320px; height: 240px; margin-left: 20px; }
          #tail { height: 800px; }
          #wrapper { display: contents; overflow: hidden; }
          #contents-anchor { margin: 30px 0 0 480px; width: 120px; height: 60px; }
          #positioned { position: absolute; left: 480px; top: 120px; width: 260px; height: 120px; }
          #clipper { overflow: hidden; width: 80px; height: 40px; }
          #abs-anchor { position: absolute; left: 0; top: 0; width: 200px; height: 60px; }
          #plain-anchor { position: absolute; left: 620px; top: 30px; width: 100px; height: 60px; }
          #loose { position: absolute; left: 700px; top: 300px; width: 20px; height: 20px; }
          #custom-anchor { position: absolute; left: 600px; top: 250px; width: 90px; height: 40px; }
          #roller { position: absolute; left: 40px; top: 360px; width: 300px; height: 100px; overflow: auto; scrollbar-width: none; }
          #card { position: relative; overflow: hidden; width: 200px; height: 80px; margin: 40px 0 0 20px; }
          #card-anchor { position: absolute; left: 100px; top: 10px; width: 300px; height: 120px; }
          #is-anchor { position: absolute; left: 600px; top: 310px; width: 80px; height: 40px; }
          #cb-wrap { position: absolute; left: 360px; top: 360px; }
          #cb { width: 120px; height: 80px; overflow: hidden; }
          #cb-anchor { position: absolute; left: 0; top: 0; width: 300px; height: 200px; }
          #inset-anchor { position: absolute; left: 520px; top: 470px; width: 200px; height: 100px; clip-path: inset(10px 20px 30px 40px); }
          #inset-box { position: absolute; left: 360px; top: 480px; width: 100px; height: 100px; clip-path: inset(10% 20% 30% 0 round 8px); }
          #inset-child { width: 300px; height: 100px; }
          #kw-anchor { position: absolute; left: 20px; top: 480px; width: 150px; height: 60px; clip-path: inset(10px) content-box; }
          #circle-anchor { position: absolute; left: 200px; top: 480px; width: 120px; height: 60px; clip-path: circle(50%); }
        </style>
        <script>customElements.define('my-anchor', class extends HTMLElement { constructor() { super(); this.i = this.attachInternals(); } });</script>
        <div id="scroller"><div id="spacer"></div><div id="anchor" riftway-view="preview"></div><div id="tail"></div></div>
        <div id="wrapper"><div id="contents-anchor" riftway-view="contents"></div></div>
        <div id="positioned"><div id="clipper"><div id="abs-anchor" riftway-view="abs"></div></div></div>
        <div id="plain-anchor" riftway-view="constructor"></div>
        <div id="loose" riftway-view="loose"></div>
        <my-anchor id="custom-anchor" riftway-view="custom"></my-anchor>
        <div id="is-anchor" is="x-y" riftway-view="isattr"></div>
        <div id="cb-wrap"><div id="cb"><div id="cb-anchor" riftway-view="cb"></div></div></div>
        <div id="inset-anchor" riftway-view="inset"></div>
        <div id="inset-box"><div id="inset-child" riftway-view="inset-pct"></div></div>
        <div id="circle-anchor" riftway-view="circle"></div>
        <div id="kw-anchor" riftway-view="kw"></div>
        <div id="roller"><div id="card"><div id="card-anchor" riftway-view="card"></div></div></div>
        """;

    // The guest page: green, with a CSS :hover menu, served over HTTP so its cookie lands in its partition.
    const string GuestPage = """
        <!doctype html><title>anchor guest</title>
        <style>
          html, body { margin: 0; background: #00ff00; height: 100%; }
          #menu-host { position: absolute; left: 10px; top: 10px; width: 120px; height: 30px; }
          #menu { display: none; }
          #menu-host:hover #menu { display: block; }
        </style>
        <div id="menu-host">Menu<div id="menu">Item</div></div>
        """;

    internal static async Task RunAsync(CheckFn check, TimeSpan step)
    {
        using var server = GuestServer.Start(GuestPage);
        var hostFile = Path.Combine(Path.GetTempPath(), "riftway-anchor-host.html");
        File.WriteAllText(hostFile, HostPage);

        // A setup step that did not finish is a failure of its own, not a silent pass of the checks after it.
        void Setup(string what, bool done, object? detail = null)
        {
            if (!done) check("setup: " + what, false, detail ?? "timed out");
        }
        async Task Loaded(string what, Task load)
        {
            try { await load.WaitAsync(TimeSpan.FromSeconds(30)); }
            catch (Exception e) { check("setup: " + what, false, e.GetType().Name + ": " + e.Message); }
        }
        // Pixels come from macOS's screencapture; elsewhere the check is skipped, not failed.
        void Pixels(string name, bool pass, string detail)
        {
            if (!OperatingSystem.IsMacOS()) Console.WriteLine($"SKIP  {name}  [screen pixels are read with macOS screencapture]");
            else check(name, pass, detail);
        }

        // On top: an occluded window's pages go hidden and stop painting, which the screen pixels need.
        var host = new BrowserWindow(new BrowserWindowOptions { Title = "Riftway anchor test", Width = 800, Height = 600, UseContentSize = true, BackgroundColor = "#ff00ff", AlwaysOnTop = true });
        var guest = new WebContentsView(new WebContentsViewOptions { WebPreferences = new WebPreferences { Partition = "persist:riftway-anchor-test" } });
        var contentsGuest = new WebContentsView();
        var absGuest = new WebContentsView();
        var plainGuest = new WebContentsView();
        var customGuest = new WebContentsView();
        var cardGuest = new WebContentsView();
        var isGuest = new WebContentsView();
        var attached = 0;
        var removed = 0;
        var contentsAttached = 0;
        ViewAttachment anchor, contents, abs, plain, custom, card, isAttr;
        try
        {
            // Attached before the host page loads: the page's new document must pick the tracking up.
            anchor = host.AttachViewToElement(guest, "preview");
            contents = host.AttachViewToElement(contentsGuest, "contents");
            abs = host.AttachViewToElement(absGuest, "abs");
            plain = host.AttachViewToElement(plainGuest, "constructor");
            custom = host.AttachViewToElement(customGuest, "custom");
            card = host.AttachViewToElement(cardGuest, "card");
            isAttr = host.AttachViewToElement(isGuest, "isattr");
        }
        catch (Exception e)
        {
            check("AttachViewToElement returns an attachment", false, e.GetType().Name + ": " + e.Message);
            host.Destroy();
            return;
        }
        // The first attachment's handler throws on every report that attaches it: the attachments after it must still be placed.
        anchor.ElementAttached += (_, _) =>
        {
            Interlocked.Increment(ref attached);
            throw new InvalidOperationException("handler under test");
        };
        anchor.ElementRemoved += (_, _) => Interlocked.Increment(ref removed);
        contents.ElementAttached += (_, _) => Interlocked.Increment(ref contentsAttached);
        check("AttachViewToElement adds the view to the window's content view, hidden until the element is seen",
            host.ContentView.Children.Contains(guest) && !guest.GetVisible(), $"children={host.ContentView.Children.Count} visible={guest.GetVisible()}");
        host.WebContents.ConsoleMessage += (_, e) => Console.WriteLine($"console(host): {e.Message}");
        await Loaded("the host page loads", host.LoadFile(hostFile));
        // Kept for the element's removal and return, when its id no longer names it.
        await host.WebContents.ExecuteJavaScriptAsync("window.kept = anchor");
        await Loaded("the guest page loads", guest.WebContents.LoadUrl(server.Url));
        // Not the guest server: its cookie must stay out of the host's session.
        await Loaded("the second guest page loads", absGuest.WebContents.LoadUrl("about:blank"));
        // Green pages for the views whose frozen picture is looked at.
        const string GreenPage = "data:text/html,<body style=background:%2300ff00>";
        await Loaded("the contents guest page loads", contentsGuest.WebContents.LoadUrl(GreenPage));
        await Loaded("the custom guest page loads", customGuest.WebContents.LoadUrl(GreenPage));
        await Loaded("the is-attribute guest page loads", isGuest.WebContents.LoadUrl(GreenPage));

        async Task<string> Js(string code) => (await host.WebContents.ExecuteJavaScriptAsync(code))?.ToString() ?? "null";
        // The page has run a few frames (or a second has passed): what its observers had to report, they have reported.
        async Task Settle() => await Js("new Promise(r => { let n = 0; const f = () => ++n < 3 ? requestAnimationFrame(f) : r(); requestAnimationFrame(f); setTimeout(r, 1000); })");

        // A cookie left in the host's session by an earlier run would fail the partition check below.
        await host.WebContents.Session.Cookies.RemoveAsync(server.Url, GuestServer.CookieName);

        // (1) Anchor in a scrolled container: element (60,150 320x240) cut by the container's box (40,30 400x300).
        var clipped = new Rectangle(60, 150, 320, 180);
        check("the view takes the element's rect cut by its clipping container", await Until(() => guest.GetBounds() == clipped, step),
            $"bounds={guest.GetBounds()} expected={clipped} rects={await Js("JSON.stringify([anchor.getBoundingClientRect(), scroller.getBoundingClientRect()])")}");
        check("ElementAttached is raised once the element is seen, and the view is shown", Volatile.Read(ref attached) == 1 && guest.GetVisible(),
            $"attached={attached} visible={guest.GetVisible()}");

        // The first attachment's handler threw; the others got the same report.
        var contentsRect = new Rectangle(480, 30, 120, 60);
        check("an attachment whose ElementAttached handler throws does not stop the next attachment's update",
            await Until(() => contentsGuest.GetBounds() == contentsRect && contentsGuest.GetVisible() && Volatile.Read(ref contentsAttached) == 1, step),
            $"bounds={contentsGuest.GetBounds()} visible={contentsGuest.GetVisible()} attached={contentsAttached}");

        // (9) Clip computation. display:contents ancestors have no box; an absolute element is not clipped by an overflow
        // ancestor between it and its containing block.
        check("an ancestor with display:contents and overflow does not clip the anchor", contentsGuest.GetBounds() == contentsRect,
            $"bounds={contentsGuest.GetBounds()} expected={contentsRect}");
        var absRect = new Rectangle(480, 120, 200, 60);
        check("a position:absolute anchor is not clipped by an overflow ancestor before its containing block",
            await Until(() => absGuest.GetBounds() == absRect && absGuest.GetVisible(), step), $"bounds={absGuest.GetBounds()} visible={absGuest.GetVisible()} expected={absRect}");

        // (5) Names that are Object.prototype members are ordinary names.
        var plainRect = new Rectangle(620, 30, 100, 60);
        check("an anchor named 'constructor' is followed like any other",
            await Until(() => plainGuest.GetBounds() == plainRect && plainGuest.GetVisible(), step), $"bounds={plainGuest.GetBounds()} visible={plainGuest.GetVisible()} expected={plainRect}");

        // An absolute anchor in a positioned, overflow:hidden card inside a scroller: the card clips its right, the scroller its bottom.
        var cardRect = new Rectangle(160, 410, 100, 50);
        check("a position:absolute anchor is clipped by its positioned card and by the scroller around the card",
            await Until(() => cardGuest.GetBounds() == cardRect && cardGuest.GetVisible(), step), $"bounds={cardGuest.GetBounds()} visible={cardGuest.GetVisible()} expected={cardRect}");

        // After scrolling it moves with the element. The lag: from the page's scroll (its clock) to GetBounds following.
        var scrolled = new Rectangle(60, 50, 320, 240);
        var lags = new List<double>();
        var followed = true;
        foreach (var top in new[] { 90, 60, 30, 70, 100 })
        {
            var scrolledAt = double.Parse(await Js($"scroller.scrollTop = {top}, performance.timeOrigin + performance.now()"), System.Globalization.CultureInfo.InvariantCulture);
            var expected = AnchorRectAt(top);
            followed &= await Until(() => guest.GetBounds() == expected, step, poll: 1);
            lags.Add(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - scrolledAt);
        }
        check("scrolling the container moves the view with the element", followed && guest.GetBounds() == scrolled, $"bounds={guest.GetBounds()} expected={scrolled}");
        Console.WriteLine($"ANCHOR LAG: scroll to GetBounds following, ms: {string.Join(", ", lags.Select(l => l.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))}; page visibility {await Js("document.visibilityState")}");

        // (2) A splitter changing the element's width.
        await Js("anchor.style.width = '200px'");
        var narrower = scrolled with { Width = 200 };
        check("resizing the element resizes the view", await Until(() => guest.GetBounds() == narrower, step), $"bounds={guest.GetBounds()} expected={narrower}");

        // (3) display:none hides the view and restoring shows it, at the same place.
        await Js("anchor.style.display = 'none'");
        check("display:none hides the view", await Until(() => !guest.GetVisible(), step), $"visible={guest.GetVisible()}");
        await Js("anchor.style.display = ''");
        check("restoring the element shows the view again where it was", await Until(() => guest.GetVisible(), step) && guest.GetBounds() == narrower,
            $"visible={guest.GetVisible()} bounds={guest.GetBounds()}");

        await Js("anchor.style.visibility = 'hidden'");
        check("visibility:hidden hides the view", await Until(() => !guest.GetVisible(), step), $"visible={guest.GetVisible()}");
        await Js("anchor.style.visibility = ''");
        Setup("the view is shown again after visibility:hidden", await Until(() => guest.GetVisible(), step));

        // Scrolled fully out of the container: no visible area, so hidden.
        await Js("scroller.scrollTop = 600");
        check("an element scrolled out of its container hides the view", await Until(() => !guest.GetVisible(), step), $"visible={guest.GetVisible()} bounds={guest.GetBounds()}");
        await Js("scroller.scrollTop = 100");
        Setup("the view is shown again after scrolling back", await Until(() => guest.GetVisible(), step));

        // Page zoom: CSS pixels times the zoom factor are the view's DIPs.
        host.WebContents.SetZoomFactor(1.5);
        var zoomed = new Rectangle(90, 75, 300, 360);
        var zoomCheck = await Until(() => guest.GetBounds() == zoomed, step);
        check("at page zoom 1.5 the view's DIPs are the element's CSS pixels times 1.5", zoomCheck, $"bounds={guest.GetBounds()} expected={zoomed}");
        host.WebContents.SetZoomFactor(1);
        Setup("the view is back at zoom 1", await Until(() => guest.GetBounds() == narrower, step), $"bounds={guest.GetBounds()} expected={narrower}");

        // (5) The guest page has no Riftway bridge in its main world. Riftway's runtime does run in its isolated world, as in every
        // page (so `riftway` is there, out of the page's reach), but the raw channel and Electron's renderer API are not.
        var globals = (await guest.WebContents.ExecuteJavaScriptAsync(
            "[typeof riftway, typeof __riftwayIpc, typeof __riftwayDeliver, typeof ipcRenderer].join()"))?.ToString();
        check("the guest page has no bridge globals in its main world (riftway, __riftwayIpc, ...)", globals == "undefined,undefined,undefined,undefined", globals);
        var isolated = (await guest.WebContents.ExecuteJavaScriptInIsolatedWorldAsync(WebContents.PreloadWorldId,
            [new WebSource("[typeof __riftwayIpc, typeof ipcRenderer, typeof require, typeof process].join() + ' | ' + [typeof riftway, typeof __riftwayDeliver].join()")]))?.ToString();
        check("the guest page has no raw channel or renderer API in Riftway's isolated world either", isolated?.StartsWith("undefined,undefined,undefined,undefined |", StringComparison.Ordinal) == true, isolated);
        var (hostPid, guestPid) = (host.WebContents.GetOSProcessId(), guest.WebContents.GetOSProcessId());
        check("a persist: partition gives the guest its own session and renderer process",
            guest.WebContents.Session != host.WebContents.Session && guestPid > 0 && guestPid != hostPid, $"host={hostPid} guest={guestPid}");

        // (6) The cookie the guest's server set stays in the guest's partition.
        var guestCookies = await guest.WebContents.Session.Cookies.GetAsync(new CookieFilter { Name = GuestServer.CookieName });
        var hostCookies = await host.WebContents.Session.Cookies.GetAsync(new CookieFilter { Name = GuestServer.CookieName });
        check("a cookie set in the guest's partition is not in the host's session", guestCookies.Count == 1 && hostCookies.Count == 0,
            $"guest={guestCookies.Count} host={hostCookies.Count}");

        // (7) A CSS :hover menu in the guest opens on a sent mouse move.
        guest.WebContents.SendInputEvent(new MouseInputEvent(MouseInputEventType.MouseMove, 50, 25));
        string? menu = null;
        var hovered = await Until(async () => (menu = (await guest.WebContents.ExecuteJavaScriptAsync("getComputedStyle(menu).display"))?.ToString()) == "block", step);
        check("a CSS :hover menu in the guest opens on SendInputEvent mouseMove", hovered, menu);

        // (9) On screen, the guest's green fills the element's area and the host's magenta is just outside it.
        host.Focus();
        var shown = await Until(async () => await Js("document.visibilityState") == "visible", step);
        Setup("the host page is visible", shown);
        var bounds = guest.GetBounds();
        var live = await ScreenPixels.ReadAsync(host, [(bounds.X + 3, bounds.Y + 3), (bounds.X + bounds.Width - 4, bounds.Y + bounds.Height - 4), (bounds.X - 3, bounds.Y + 3), (bounds.X + bounds.Width + 3, bounds.Y + bounds.Height - 4)]);
        Pixels("on screen the guest's page is where the element is (inside green, just outside magenta)",
            live is [var a, var b, var c, var d] && Green(a) && Green(b) && Magenta(c) && Magenta(d), ScreenPixels.Describe(live, bounds));

        // (8) Freeze: a picture drawn for the element, the view hidden; Unfreeze restores. The picture lives in a closed shadow
        // root, so the host page's own script finds nothing of it.
        await anchor.FreezeAsync();
        check("FreezeAsync hides the view", anchor.IsFrozen && !guest.GetVisible(), $"frozen={anchor.IsFrozen} visible={guest.GetVisible()}");
        var leak = await Js("""
            (() => {
              const e = document.getElementById('anchor');
              const c = getComputedStyle(e);
              const where = { style: e.getAttribute('style') ?? '', background: c.backgroundImage, content: c.content, inner: e.innerHTML, outer: e.outerHTML, page: document.documentElement.outerHTML };
              return JSON.stringify({ leaks: Object.entries(where).filter(([, v]) => v.includes('data:')).map(([k]) => k), shadowRoot: e.shadowRoot === null, children: e.children.length });
            })()
            """);
        check("host-page script finds no picture in the element's style, computed background, innerHTML or outerHTML, and no shadowRoot",
            leak == """{"leaks":[],"shadowRoot":true,"children":0}""", leak);
        var frozen = await ScreenPixels.ReadAsync(host, [(bounds.X + 3, bounds.Y + 3)]);
        Pixels("on screen the frozen picture shows the guest's page", frozen is [var f] && Green(f), ScreenPixels.Describe(frozen, bounds));
        anchor.Unfreeze();
        check("Unfreeze shows the view again", !anchor.IsFrozen && guest.GetVisible(), $"frozen={anchor.IsFrozen} visible={guest.GetVisible()}");
        // With the view hidden by hand, any picture left in the element would show; the host's magenta must.
        guest.SetVisible(false);
        var thawed = await ScreenPixels.ReadAsync(host, [(bounds.X + 3, bounds.Y + 3)]);
        Pixels("Unfreeze clears the picture (with the view hidden the host's own colour shows)", thawed is [var t] && Magenta(t), ScreenPixels.Describe(thawed, bounds));
        guest.SetVisible(true);

        // A defined custom element that calls attachInternals: Blink would hand it the closed root, so it gets no picture.
        await custom.FreezeAsync();
        var internals = await Js("""
            (() => {
              const r = document.getElementById('custom-anchor').i.shadowRoot;
              return JSON.stringify({ root: r !== null, img: r?.querySelectorAll('img').length ?? 0, canvas: r?.querySelectorAll('canvas').length ?? 0, data: (r?.innerHTML ?? '').includes('data:') });
            })()
            """);
        check("a custom-element anchor's ElementInternals shows the host page no picture, and its view is hidden",
            custom.IsFrozen && !customGuest.GetVisible() && internals == """{"root":false,"img":0,"canvas":0,"data":false}""", $"frozen={custom.IsFrozen} visible={customGuest.GetVisible()} internals={internals}");
        custom.Unfreeze();

        // An `is` attribute marks a customized built-in: Blink would hand it the closed root as well, so it gets no picture. With
        // the view hidden by the freeze, the host's own colour shows where a picture would be.
        Setup("the is-attribute anchor's view is shown", await Until(() => isGuest.GetVisible(), step));
        var isBounds = isGuest.GetBounds();
        await isAttr.FreezeAsync();
        var isPicture = await ScreenPixels.ReadAsync(host, [(isBounds.X + 3, isBounds.Y + 3)]);
        check("an anchor with an is attribute gets no picture, and its view is hidden", isAttr.IsFrozen && !isGuest.GetVisible(),
            $"frozen={isAttr.IsFrozen} visible={isGuest.GetVisible()}");
        Pixels("on screen the frozen is-attribute anchor shows the host's colour, not a picture", isPicture is [var ip] && Magenta(ip), ScreenPixels.Describe(isPicture, isBounds));
        isAttr.Unfreeze();

        // The picture goes with the element it was drawn for: renamed while frozen, it is still cleared on unfreeze.
        await contents.FreezeAsync();
        var contentsBounds = contentsGuest.GetBounds();
        var contentsFrozen = await ScreenPixels.ReadAsync(host, [(contentsBounds.X + 3, contentsBounds.Y + 3)]);
        Pixels("on screen the frozen picture of the contents anchor shows its guest's page", contentsFrozen is [var cf] && Green(cf), ScreenPixels.Describe(contentsFrozen, contentsBounds));
        await Js("document.getElementById('contents-anchor').setAttribute('riftway-view', 'renamed')");
        contents.Unfreeze();
        var renamed = await ScreenPixels.ReadAsync(host, [(contentsBounds.X + 3, contentsBounds.Y + 3)]);
        Pixels("a picture is cleared on unfreeze although its element was renamed meanwhile", renamed is [var rn] && Magenta(rn), ScreenPixels.Describe(renamed, contentsBounds));
        await Js("document.getElementById('contents-anchor').setAttribute('riftway-view', 'contents')");

        // An element that has a shadow root of its own gets no picture; the view is hidden all the same.
        await Js("document.getElementById('abs-anchor').attachShadow({ mode: 'open' })");
        await abs.FreezeAsync();
        var shadowChildren = await Js("document.getElementById('abs-anchor').shadowRoot.childElementCount");
        check("an element with a shadow root of its own gets no picture, and its view is hidden", abs.IsFrozen && !absGuest.GetVisible() && shadowChildren == "0",
            $"frozen={abs.IsFrozen} visible={absGuest.GetVisible()} shadowChildren={shadowChildren}");
        abs.Unfreeze();

        // riftway-view-freeze-when: frozen while an element matches the selector.
        await Js("anchor.setAttribute('riftway-view-freeze-when', '.overlay'); document.body.insertAdjacentHTML('beforeend', '<div class=overlay></div>')");
        check("a matching riftway-view-freeze-when selector freezes the view", await Until(() => anchor.IsFrozen && !guest.GetVisible(), step), $"frozen={anchor.IsFrozen} visible={guest.GetVisible()}");
        await Js("document.querySelector('.overlay').remove()");
        check("once nothing matches it the view is live again", await Until(() => !anchor.IsFrozen && guest.GetVisible(), step), $"frozen={anchor.IsFrozen} visible={guest.GetVisible()}");

        // An explicit freeze during a selector freeze is the app's: the selector stopping does not thaw it.
        await Js("document.body.insertAdjacentHTML('beforeend', '<div class=overlay></div>')");
        await Until(() => anchor.IsFrozen && !guest.GetVisible(), step);
        await anchor.FreezeAsync();
        await Js("document.querySelector('.overlay').remove()");
        await Js("new Promise(r => { let n = 0; const f = () => ++n < 3 ? requestAnimationFrame(f) : r(); requestAnimationFrame(f); setTimeout(r, 1000); })");
        await Task.Delay(300);
        check("an explicit FreezeAsync during a selector freeze stays frozen once the selector stops matching", anchor.IsFrozen && !guest.GetVisible(), $"frozen={anchor.IsFrozen} visible={guest.GetVisible()}");
        anchor.Unfreeze();
        await Js("anchor.removeAttribute('riftway-view-freeze-when')");
        check("Unfreeze shows the view again", await Until(() => !anchor.IsFrozen && guest.GetVisible(), step), $"frozen={anchor.IsFrozen} visible={guest.GetVisible()}");

        // (4) Removing the element hides the view and raises ElementRemoved; it can come back.
        await Js("anchor.remove()");
        check("removing the element hides the view and raises ElementRemoved", await Until(() => Volatile.Read(ref removed) == 1 && !guest.GetVisible(), step),
            $"removed={removed} visible={guest.GetVisible()}");
        await Js("scroller.insertBefore(kept, tail)");
        check("the element coming back raises ElementAttached again and shows the view", await Until(() => Volatile.Read(ref attached) == 2 && guest.GetVisible(), step),
            $"attached={attached} visible={guest.GetVisible()}");

        // Host navigation: a manual freeze does not outlive the document, and the view waits for the new document's report.
        await anchor.FreezeAsync();
        var frozenBeforeReload = anchor.IsFrozen && !guest.GetVisible();
        host.WebContents.Reload();
        check("reloading the host page clears a manual freeze and shows the view once the element is reported",
            frozenBeforeReload && await Until(() => !anchor.IsFrozen && guest.GetVisible() && guest.GetBounds() == clipped, step),
            $"frozenBefore={frozenBeforeReload} frozen={anchor.IsFrozen} visible={guest.GetVisible()} bounds={guest.GetBounds()}");

        // The host's renderer dying leaves nothing to follow: the view must not stay over a dead page.
        host.WebContents.ForcefullyCrashRenderer();
        check("when the host page's renderer is gone the view is hidden", await Until(() => !guest.GetVisible(), step), $"visible={guest.GetVisible()}");
        host.WebContents.Reload();
        check("reloading the crashed host page shows the view again", await Until(() => guest.GetVisible() && guest.GetBounds() == clipped, step),
            $"visible={guest.GetVisible()} bounds={guest.GetBounds()}");

        // A view follows one element at a time, in this window or another.
        var twice = Record.Exception(() => host.AttachViewToElement(guest, "preview"));
        check("attaching a view that already has a live attachment throws InvalidOperationException", twice is InvalidOperationException, twice?.GetType().Name ?? "no exception");
        var host2 = new BrowserWindow(new BrowserWindowOptions { Title = "Riftway anchor test 2", Width = 800, Height = 600, UseContentSize = true, BackgroundColor = "#ff00ff", AlwaysOnTop = true });
        await Loaded("the second host page loads", host2.LoadFile(hostFile));
        var elsewhere = Record.Exception(() => host2.AttachViewToElement(guest, "preview"));
        check("attaching it to another window throws too, and the first attachment keeps the view",
            elsewhere is InvalidOperationException && host.ContentView.Children.Contains(guest) && !host2.ContentView.Children.Contains(guest),
            elsewhere?.GetType().Name ?? "no exception");

        await ClippingChecksAsync(check, host, step);

        // The page reports only the elements an attachment follows: an unfollowed one changing costs no report.
        await Settle();
        var looseBefore = host.WebContents.ViewAnchorReportCount;
        await Js("document.getElementById('loose').style.width = '50px'");
        await Settle();
        check("an element no attachment follows is not reported", host.WebContents.ViewAnchorReportCount == looseBefore,
            $"reports before={looseBefore} after={host.WebContents.ViewAnchorReportCount}");

        // Dispose stops following; with the last attachment gone the page's script goes idle (no more reports).
        var boundsBeforeDispose = guest.GetBounds();
        abs.Dispose();
        contents.Dispose();
        plain.Dispose();
        custom.Dispose();
        card.Dispose();
        // Last, so the element resized below is the one the page was still told to follow.
        anchor.Dispose();
        await Settle();
        var reports = host.WebContents.ViewAnchorReportCount;
        await Js("document.getElementById('anchor').style.width = '100px'");
        await Settle();
        check("Dispose stops following the element and takes the view out of the window",
            !host.ContentView.Children.Contains(guest) && guest.GetBounds() == boundsBeforeDispose, $"children={host.ContentView.Children.Count} bounds={guest.GetBounds()}");
        check("with the last attachment disposed the page's script reports nothing more", host.WebContents.ViewAnchorReportCount == reports,
            $"reports before={reports} after={host.WebContents.ViewAnchorReportCount}");

        // Disposing freed the view: it can follow an element in the other window now.
        ViewAttachment? again = null;
        var reattach = Record.Exception(() => again = host2.AttachViewToElement(guest, "preview"));
        check("a disposed attachment frees its view for the next one", reattach is null, reattach?.GetType().Name);
        Setup("the view is shown in the second window", await Until(() => guest.GetVisible(), step));

        // FreezeAsync always completes, also when the host closes while the picture is on its way. The closing is tried at a
        // range of delays, so one of them lands between the delivery and its reply.
        again?.Dispose();
        host2.Destroy();
        var stuck = new List<int>();
        foreach (var delay in new[] { 0, 10, 20, 30, 45, 60, 80, 100, 130, 170 })
        {
            var closing = new BrowserWindow(new BrowserWindowOptions { Title = "Riftway anchor close", Width = 800, Height = 600, AlwaysOnTop = true });
            var view = new WebContentsView();
            using var attachment = closing.AttachViewToElement(view, "preview");
            await Loaded("the closing host page loads", closing.LoadFile(hostFile));
            await Loaded("the closing guest page loads", view.WebContents.LoadUrl(server.Url));
            Setup("the closing host shows its view", await Until(() => view.GetVisible(), step));
            var freezeTask = attachment.FreezeAsync();
            if (delay > 0) await Task.Delay(delay);
            closing.Destroy();
            if (await Task.WhenAny(freezeTask, Task.Delay(TimeSpan.FromSeconds(2))) != freezeTask || !freezeTask.IsCompletedSuccessfully) stuck.Add(delay);
            view.WebContents.Close();
        }
        check("FreezeAsync completes within 2 s however soon the host window closes", stuck.Count == 0, $"stuck at delays (ms): {string.Join(", ", stuck)}");

        // A host window destroyed without Dispose must not keep the view claimed.
        var orphan = new WebContentsView();
        var doomed = new BrowserWindow(new BrowserWindowOptions { Title = "Riftway anchor doomed", Width = 400, Height = 300, AlwaysOnTop = true });
        var doomedAttachment = doomed.AttachViewToElement(orphan, "preview");
        doomed.Destroy();
        var survivor = new BrowserWindow(new BrowserWindowOptions { Title = "Riftway anchor survivor", Width = 400, Height = 300, AlwaysOnTop = true });
        Exception? moved = new InvalidOperationException("not tried");
        var movedOn = await Until(() => (moved = Record.Exception(() => survivor.AttachViewToElement(orphan, "preview"))) is null, step);
        check("a view can follow an element in another window after its host window was closed without Dispose", movedOn && survivor.ContentView.Children.Contains(orphan),
            moved?.GetType().Name + ": " + moved?.Message);
        doomedAttachment.Dispose();
        orphan.WebContents.Close();
        survivor.Destroy();

        isAttr.Dispose();
        foreach (var view in new[] { guest, contentsGuest, absGuest, plainGuest, customGuest, cardGuest, isGuest }) view.WebContents.Close();
        host.Destroy();
    }

    // Containing blocks and clip-path: the view's bounds are the anchor's rect cut by what clips it.
    static async Task ClippingChecksAsync(CheckFn check, BrowserWindow host, TimeSpan step)
    {
        async Task<string> Js(string code) => (await host.WebContents.ExecuteJavaScriptAsync(code))?.ToString() ?? "null";
        async Task Settle() => await Js("new Promise(r => { let n = 0; const f = () => ++n < 3 ? requestAnimationFrame(f) : r(); requestAnimationFrame(f); setTimeout(r, 1000); })");
        var view = new WebContentsView();
        var insetView = new WebContentsView();
        var percentView = new WebContentsView();
        var circleView = new WebContentsView();
        var boxKeywordView = new WebContentsView();
        var block = host.AttachViewToElement(view, "cb");
        var inset = host.AttachViewToElement(insetView, "inset");
        var percent = host.AttachViewToElement(percentView, "inset-pct");
        var circle = host.AttachViewToElement(circleView, "circle");
        var boxKeyword = host.AttachViewToElement(boxKeywordView, "kw");

        // An ancestor that is the containing block of absolute and fixed descendants clips them, whichever property makes it one.
        // The individual transform properties leave style.transform at none; content-visibility: auto applies paint containment,
        // so it clips like an overflow ancestor (the inline overflow:visible leaves it the only clip). translate moves the block.
        var blocks = new (string Style, int Dx)[]
        {
            ("transform: translateX(0px)", 0), ("perspective: 100px", 0), ("filter: opacity(1)", 0), ("backdrop-filter: blur(1px)", 0), ("contain: paint", 0),
            ("contain: layout", 0), ("contain: strict", 0), ("contain: content", 0),
            ("will-change: transform", 0), ("will-change: perspective", 0), ("will-change: filter", 0),
            ("translate: 10px", 10), ("rotate: 0.0001deg", 0), ("scale: 1.0001", 0),
            ("will-change: translate", 0), ("will-change: rotate", 0), ("will-change: scale", 0),
            ("overflow: visible; content-visibility: auto", 0),
        };
        var notBlocks = new[] { "will-change: opacity", "contain: style", "container-type: size", "container-type: inline-size", "translate: none", "scale: none" };
        var clipped = new Rectangle(360, 360, 120, 80);
        var failures = new List<string>();
        foreach (var (position, plain) in new[] { ("absolute", new Rectangle(360, 360, 300, 200)), ("fixed", new Rectangle(0, 0, 300, 200)) })
        {
            await Js($"cb.removeAttribute('style'); document.getElementById('cb-anchor').style.position = '{position}'");
            if (!await Until(() => view.GetBounds() == plain && view.GetVisible(), step)) failures.Add($"{position}: base {view.GetBounds()}");
            foreach (var (style, dx) in blocks)
            {
                await Js($"cb.setAttribute('style', '{style}')");
                var expected = new Rectangle(clipped.X + dx, clipped.Y, clipped.Width, clipped.Height);
                if (!await Until(() => view.GetBounds() == expected, step)) failures.Add($"{position} + {style}: {view.GetBounds()}");
                await Js("cb.removeAttribute('style')");
                await Until(() => view.GetBounds() == plain, step);
            }
            foreach (var style in notBlocks)
            {
                await Js($"cb.setAttribute('style', '{style}')");
                await Settle();
                if (view.GetBounds() != plain) failures.Add($"{position} + {style} is not a containing block: {view.GetBounds()}");
                await Js("cb.removeAttribute('style')");
            }
        }
        check("an ancestor that is a containing block (transform, translate, rotate, scale, perspective, filter, backdrop-filter, contain, will-change, content-visibility) clips its absolute and fixed descendants; one that is not does not",
            failures.Count == 0, string.Join("; ", failures));

        // clip-path: inset() clips to the inset rectangle of the element's border box (percentages too, radii ignored); other shapes do not clip.
        var insetRect = new Rectangle(560, 480, 140, 60);
        check("clip-path: inset() on the anchor clips the view to the inset rectangle",
            await Until(() => insetView.GetBounds() == insetRect && insetView.GetVisible(), step), $"bounds={insetView.GetBounds()} expected={insetRect}");
        var percentRect = new Rectangle(360, 490, 80, 60);
        check("clip-path: inset() with percentages and a round radius on an ancestor clips its descendant, ignoring the radius",
            await Until(() => percentView.GetBounds() == percentRect && percentView.GetVisible(), step), $"bounds={percentView.GetBounds()} expected={percentRect}");
        var circleRect = new Rectangle(200, 480, 120, 60);
        check("clip-path: circle() is not followed: the view keeps the element's whole rect",
            await Until(() => circleView.GetBounds() == circleRect && circleView.GetVisible(), step), $"bounds={circleView.GetBounds()} expected={circleRect}");

        var keywordRect = new Rectangle(20, 480, 150, 60);
        check("clip-path: inset() followed by content-box is not followed: the view keeps the element's whole rect",
            await Until(() => boxKeywordView.GetBounds() == keywordRect && boxKeywordView.GetVisible(), step), $"bounds={boxKeywordView.GetBounds()} expected={keywordRect}");

        foreach (var attachment in new[] { block, inset, percent, circle, boxKeyword }) attachment.Dispose();
        foreach (var v in new[] { view, insetView, percentView, circleView, boxKeywordView }) v.WebContents.Close();
    }

    // The element (60, 150 - scrollTop, 320x240) cut by the container (40, 30, 400x300).
    static Rectangle AnchorRectAt(int scrollTop)
    {
        var top = Math.Max(150 - scrollTop, 30);
        return new Rectangle(60, top, 320, Math.Min(150 - scrollTop + 240, 330) - top);
    }

    // Loose: the capture is in the display's colour space (sRGB #00FF00 reads about #75FB4C on a P3 display).
    static bool Green((byte R, byte G, byte B) p) => p.G > 200 && p.R < 160 && p.B < 120;

    static bool Magenta((byte R, byte G, byte B) p) => p.R > 200 && p.B > 200 && p.G < 100;

    static async Task<bool> Until(Func<bool> condition, TimeSpan timeout, int poll = 50)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(poll);
        }
        return condition();
    }

    static async Task<bool> Until(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return true;
            await Task.Delay(50);
        }
        return await condition();
    }

    /// <summary>A local HTTP server for the guest page, which sets a cookie.</summary>
    sealed class GuestServer : IDisposable
    {
        internal const string CookieName = "riftway_anchor_guest";
        readonly HttpListener _listener = new();

        internal string Url { get; private set; } = "";

        internal static GuestServer Start(string page)
        {
            var server = new GuestServer();
            for (var port = 18431; ; port++)
            {
                try
                {
                    server._listener.Prefixes.Clear();
                    server._listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                    server._listener.Start();
                    server.Url = $"http://127.0.0.1:{port}/";
                    break;
                }
                catch (HttpListenerException) when (port < 18530) { }
            }
            _ = Task.Run(async () =>
            {
                var body = Encoding.UTF8.GetBytes(page);
                while (server._listener.IsListening)
                {
                    HttpListenerContext context;
                    try { context = await server._listener.GetContextAsync(); }
                    catch (Exception) { return; }
                    context.Response.ContentType = "text/html; charset=utf-8";
                    context.Response.Headers.Add("Set-Cookie", $"{CookieName}=1; Path=/; Max-Age=600");
                    context.Response.OutputStream.Write(body);
                    context.Response.Close();
                }
            });
            return server;
        }

        public void Dispose() => _listener.Close();
    }

    /// <summary>Pixels of a window as on screen, by content DIP: <c>screencapture -l</c> of its window (macOS).</summary>
    static class ScreenPixels
    {
        internal static async Task<(byte R, byte G, byte B)[]> ReadAsync(BrowserWindow window, (int X, int Y)[] points)
        {
            if (!OperatingSystem.IsMacOS()) return [];
            // Let the compositor show the latest frame.
            await Task.Delay(400);
            var number = window.GetMediaSourceId().Split(':')[1];
            var file = Path.Combine(Path.GetTempPath(), $"riftway-anchor-{Guid.NewGuid():N}.png");
            using (var capture = Process.Start(new ProcessStartInfo("/usr/sbin/screencapture", ["-x", "-o", "-l", number, file])))
                if (capture is not null) await capture.WaitForExitAsync();
            if (!File.Exists(file)) return [];
            var image = NativeImage.CreateFromPath(file);
            File.Delete(file);
            var (width, height) = image.GetSize();
            var pixels = image.ToBitmap();
            var frame = window.GetBounds();
            var content = window.GetContentBounds();
            var scale = (double)width / frame.Width;
            return [.. points.Select(p =>
            {
                var x = (int)((content.X - frame.X + p.X + 0.5) * scale);
                var y = (int)((content.Y - frame.Y + p.Y + 0.5) * scale);
                if (x < 0 || y < 0 || x >= width || y >= height) return ((byte)0, (byte)0, (byte)0);
                var i = (y * width + x) * 4;
                return (pixels[i + 2], pixels[i + 1], pixels[i]);
            })];
        }

        internal static string Describe((byte R, byte G, byte B)[] pixels, Rectangle bounds)
            => pixels.Length == 0 ? "no capture (screencapture failed or not macOS)" : $"view={bounds} pixels=" + string.Join(" ", pixels.Select(p => $"#{p.R:X2}{p.G:X2}{p.B:X2}"));
    }
}
