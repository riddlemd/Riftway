using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Riftway;

// End-to-end protocol check: the page is served from app://, runs its checks against the handler
// below and reports them; the exit code is the number of failures (or -1 when no report arrives).
var app = RiftwayApp.Create("Riftway.ProtocolTest");
if (args.Contains("--enable-sandbox")) app.EnableSandbox();
var failures = -1;
// The loopback checks give up before this app-wide limit fires, so a hang is a named FAIL, not "no report".
var testTimeout = TimeSpan.FromSeconds(int.Parse(Environment.GetEnvironmentVariable("RIFTWAY_TEST_TIMEOUT") ?? "60"));
var clock = System.Diagnostics.Stopwatch.StartNew();
BrowserWindow? window = null;
var web = Path.Combine(AppContext.BaseDirectory, "web");

Protocol.RegisterSchemesAsPrivileged(new PrivilegedScheme("app", new SchemePrivileges
{
    Standard = true,
    Secure = true,
    SupportFetchApi = true,
    CorsEnabled = true,
}));

var rangeBody = Enumerable.Range(0, 1024).Select(i => (byte)i).ToArray();
var bigBody = Enumerable.Range(0, 5 * 1024 * 1024).Select(i => (byte)(i % 251)).ToArray();

// loadURL checks: what each /nav?step=… request carried, and what navigator.userAgent said there.
var navRequests = new ConcurrentDictionary<string, ConcurrentQueue<ProtocolRequest>>();
var navPages = new ConcurrentDictionary<string, TaskCompletionSource<string>>();
string? initialHeader = null;
TaskCompletionSource<string> NavPage(string step) => navPages.GetOrAdd(step, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

Protocol.Handle("app", request =>
{
    var path = new Uri(request.Url).AbsolutePath;
    return path switch
    {
        "/echo" => ProtocolResponse.Text(
            new JsonObject
            {
                ["method"] = request.Method,
                ["header"] = request.Headers.GetValueOrDefault("X-Test"),
                ["body"] = request.BodyText,
                ["url"] = request.Url,
            }.ToJsonString(),
            "application/json"),
        "/nav" => RecordNav(request),
        "/index.html" when initialHeader is null => RecordInitial(request),
        "/range.bin" => ProtocolResponse.Bytes(rangeBody),
        "/big" => ProtocolResponse.Bytes(bigBody),
        "/throws" => throw new InvalidOperationException("handler failure"),
        // Which answer the H.264 checks expect: only a libcef built with proprietary_codecs plays it.
        "/codecs-expected" => ProtocolResponse.Text(Environment.GetEnvironmentVariable("RIFTWAY_PROPRIETARY_CODECS") == "1" ? "1" : "0", "text/plain"),
        _ => ProtocolResponse.File(Path.Combine(web, path.TrimStart('/'))),
    };
});

ProtocolResponse RecordInitial(ProtocolRequest request)
{
    initialHeader = request.Headers.GetValueOrDefault("X-Initial") ?? "";
    return ProtocolResponse.File(Path.Combine(web, "index.html"));
}

ProtocolResponse RecordNav(ProtocolRequest request)
{
    navRequests.GetOrAdd(new Uri(request.Url).Query, _ => new()).Enqueue(request);
    return ProtocolResponse.File(Path.Combine(web, "nav.html"));
}

// Each finished check, as it happens: shows where a run that never reports got stuck.
IpcMain.On("progress", e => Console.Error.WriteLine($"[progress] {e.Args[0].GetString()}"));

IpcMain.On("navigated", e => NavPage(e.Args[0].GetString()!).TrySetResult(e.Args[1].GetString()!));

IpcMain.Handle("report", e =>
{
    // Published only once fully read, so a malformed report still ends in the fallback below.
    var results = new List<(string Name, bool Pass, string Detail)>();
    foreach (var result in e.Args[0].EnumerateArray())
        results.Add((result.GetProperty("name").GetString()!, result.GetProperty("pass").GetBoolean(), result.GetProperty("detail").GetString()!));
    _ = RunLoadUrlChecks(results).ContinueWith(done =>
    {
        if (done.Exception is { } error) results.Add(("loadURL checks ran", false, error.InnerException?.Message ?? error.Message));
        // Collected apart: a task that outlives its wait must not change the list printed below.
        // A queue: the checks may still add while a timed-out run is read.
        var loopbackResults = new ConcurrentQueue<(string Name, bool Pass, string Detail)>();
        // The checks end before the app-wide timer, which reports "no report" and closes the window.
        var budget = TimeSpan.FromSeconds((testTimeout - clock.Elapsed).TotalSeconds - 5);
        if (budget < TimeSpan.FromSeconds(5)) results.Add(("loopback checks finished", false, $"only {Math.Max(0, budget.TotalSeconds + 5):0}s left"));
        else
        {
            var loopbackChecks = RunLoopbackChecks(loopbackResults);
            try
            {
                if (loopbackChecks.Wait(budget)) results.AddRange(loopbackResults.ToArray());
                else
                {
                    results.AddRange(loopbackResults.ToArray());
                    results.Add(("loopback checks finished", false, $"timeout after {budget.TotalSeconds:0}s"));
                }
            }
            catch (Exception loopback)
            {
                results.AddRange(loopbackResults.ToArray());
                results.Add(("loopback checks ran", false, loopback.InnerException?.Message ?? loopback.Message));
            }
        }
        foreach (var (name, pass, detail) in results) Console.WriteLine($"{(pass ? "PASS" : "FAIL")}  {name}  [{detail}]");
        failures = results.Count(r => !r.Pass);
        window?.Close();
    }, TaskScheduler.Default);
    return (JsonNode?)null;
});

// Navigates the window itself, so it runs after the page's own checks have reported.
async Task RunLoadUrlChecks(List<(string Name, bool Pass, string Detail)> results)
{
    void Check(string name, bool pass, string? detail)
    {
        results.Add((name, pass, detail ?? "null"));
        Console.Error.WriteLine($"[progress] {name}");
    }

    async Task<(ProtocolRequest Request, string PageUserAgent)> Load(string url, LoadUrlOptions? options = null)
    {
        var step = new Uri(url).Query;
        _ = window!.LoadUrl(url, options);
        var userAgent = await NavPage(step).Task.WaitAsync(TimeSpan.FromSeconds(10));
        return (navRequests[step].Last(), userAgent);
    }

    static string? Header(ProtocolRequest r, string name) => r.Headers.GetValueOrDefault(name);
    static string? Referrer(ProtocolRequest r) => r.Referrer ?? Header(r, "Referer");

    Check("loadURL options on a load queued before the page was ready", initialHeader == "queued", initialHeader);

    var upload = Path.Combine(Path.GetTempPath(), $"riftway-upload-{Environment.ProcessId}.txt");
    await File.WriteAllTextAsync(upload, "file part");

    var (withOptions, pageAgent) = await Load("app://test/nav?step=options", new LoadUrlOptions
    {
        ExtraHeaders = "X-One: 1\nX-Two:  two ",
        HttpReferrer = new Referrer("https://example.com/from/page?x=1", ReferrerPolicy.Origin),
        UserAgent = "RiftwayTest/1.0",
        PostData = [new UploadRawData("a=1&b=2"u8.ToArray()), new UploadFile(upload)],
    });
    Check("loadURL extraHeaders arrive", Header(withOptions, "X-One") == "1" && Header(withOptions, "X-Two") == "two",
        $"X-One={Header(withOptions, "X-One")} X-Two={Header(withOptions, "X-Two")}");
    Check("loadURL httpReferrer arrives, trimmed by its policy", Referrer(withOptions) == "https://example.com/", Referrer(withOptions));
    Check("loadURL postData: POST with raw bytes and file", withOptions.Method == "POST" && withOptions.BodyText == "a=1&b=2"
        && withOptions.UploadFiles.SequenceEqual([upload]),
        $"{withOptions.Method} body={withOptions.BodyText} files={string.Join(",", withOptions.UploadFiles)}");
    // Electron's UploadFile ranges: "file part" from byte 5, 3 bytes.
    var (slice, _) = await Load("app://test/nav?step=slice", new LoadUrlOptions { PostData = [new UploadFile(upload) { Offset = 5, Length = 3 }] });
    Check("loadURL postData: an UploadFile range sends that part", slice.BodyText == "par" && slice.UploadFiles.Count == 0, slice.BodyText);
    var stale = await Assert(() => window!.LoadUrl("app://test/nav?step=stale", new LoadUrlOptions { PostData = [new UploadFile(upload) { ModificationTime = 1 }] }));
    Check("loadURL postData: a file changed since its modificationTime fails the load", stale is LoadFailedException { ErrorDescription: "ERR_UPLOAD_FILE_CHANGED" }, stale?.Message);
    var written = new DateTimeOffset(File.GetLastWriteTimeUtc(upload)).ToUnixTimeMilliseconds() / 1000.0;
    var (current, _) = await Load("app://test/nav?step=current", new LoadUrlOptions { PostData = [new UploadFile(upload) { ModificationTime = written }] });
    Check("loadURL postData: an unchanged file's modificationTime passes", current.UploadFiles.SequenceEqual([upload]), string.Join(",", current.UploadFiles));
    Check("loadURL userAgent: request header", Header(withOptions, "User-Agent") == "RiftwayTest/1.0", Header(withOptions, "User-Agent"));
    Check("loadURL userAgent: navigator.userAgent", pageAgent == "RiftwayTest/1.0", pageAgent);
    Check("loadURL userAgent: getUserAgent", window!.WebContents.GetUserAgent() == "RiftwayTest/1.0", window.WebContents.GetUserAgent());

    var (plain, plainAgent) = await Load("app://test/nav?step=plain");
    Check("plain loadURL after options: no extra headers, referrer or body",
        Header(plain, "X-One") is null && Header(plain, "X-Two") is null && Referrer(plain) is null && plain.Method == "GET" && plain.Body is not { Length: > 0 },
        $"{plain.Method} X-One={Header(plain, "X-One")} referrer={Referrer(plain)} body={plain.BodyText}");
    // Electron's userAgent option is setUserAgent: it outlives the one navigation.
    Check("plain loadURL after options: user agent stays", Header(plain, "User-Agent") == "RiftwayTest/1.0" && plainAgent == "RiftwayTest/1.0",
        $"header={Header(plain, "User-Agent")} navigator={plainAgent}");

    // The first request may already be under way when the second load cancels it.
    _ = window.LoadUrl("app://test/nav?step=superseded", new LoadUrlOptions { ExtraHeaders = "X-One: stale" });
    var (superseded, _) = await Load("app://test/nav?step=superseded");
    Check("loadURL superseded by a plain loadURL of that URL: the plain request has no options", Header(superseded, "X-One") is null,
        $"requests={navRequests["?step=superseded"].Count} X-One={Header(superseded, "X-One")}");

    // A fragment-only load stays in the document and makes no request, so its options stay pending.
    await Load("app://test/nav?step=fragment");
    _ = window.LoadUrl("app://test/nav?step=fragment#a", new LoadUrlOptions { ExtraHeaders = "X-One: fragment" });
    await NavPage("#fetched").Task.WaitAsync(TimeSpan.FromSeconds(10));
    var fetched = navRequests["?step=fragment"].Last();
    Check("pending loadURL options skip the page's own fetch of that URL", Header(fetched, "X-One") is null, Header(fetched, "X-One"));
    navPages.TryRemove("?step=fragment", out _);
    var (afterFragment, _) = await Load("app://test/nav?step=fragment");
    Check("plain loadURL clears options a fragment-only loadURL left pending",
        Header(afterFragment, "X-One") is null && navRequests["?step=fragment"].Count == 3,
        $"requests={navRequests["?step=fragment"].Count} X-One={Header(afterFragment, "X-One")}");

    // nav.html navigates itself once to the same URL for this step.
    await Load("app://test/nav?step=again", new LoadUrlOptions { ExtraHeaders = "X-One: once" });
    var again = navRequests["?step=again"].ToArray();
    Check("loadURL options apply once: the page's own reload of that URL sends none",
        again.Length == 2 && Header(again[0], "X-One") == "once" && Header(again[1], "X-One") is null,
        $"requests={again.Length} X-One={string.Join(",", again.Select(r => Header(r, "X-One") ?? "-"))}");
    // The page's own navigation made a new entry without the options, so a reload sends none either.
    navPages.TryRemove("?step=again", out _);
    var againReload = NavPage("?step=again");
    window.WebContents.Reload();
    await againReload.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Check("reload after the page replaced loadURL's entry sends none of its options", Header(navRequests["?step=again"].Last(), "X-One") is null,
        Header(navRequests["?step=again"].Last(), "X-One"));

    // Chromium keeps loadURL's headers and referrer on the navigation entry, so webContents.reload() sends them again.
    await Load("app://test/nav?step=reloaded", new LoadUrlOptions { ExtraHeaders = "X-One: kept", HttpReferrer = new Referrer("https://example.com/r", ReferrerPolicy.UnsafeUrl) });
    var beforeReload = navRequests["?step=reloaded"].Count;
    var historyBefore = window.WebContents.NavigationHistory.Length();
    navPages.TryRemove("?step=reloaded", out _);
    var reloadSeen = NavPage("?step=reloaded");
    window.WebContents.Reload();
    await reloadSeen.Task.WaitAsync(TimeSpan.FromSeconds(10));
    var reloaded = navRequests["?step=reloaded"].Last();
    Check("reload sends loadURL's extraHeaders and referrer again, as Chromium's navigation entry keeps them",
        navRequests["?step=reloaded"].Count == beforeReload + 1 && Header(reloaded, "X-One") == "kept" && Referrer(reloaded) == "https://example.com/r"
        && window.WebContents.NavigationHistory.Length() == historyBefore,
        $"requests={navRequests["?step=reloaded"].Count - beforeReload} X-One={Header(reloaded, "X-One")} referrer={Referrer(reloaded)} history={historyBefore}->{window.WebContents.NavigationHistory.Length()}");
    // Electron reloads with check_for_repost and has no repost dialog, so reloading a POST does nothing.
    await Load("app://test/nav?step=posted", new LoadUrlOptions { PostData = [new UploadRawData("x=1"u8.ToArray())] });
    var postsBefore = navRequests["?step=posted"].Count;
    window.WebContents.Reload();
    await Task.Delay(1500);
    Check("reloading a page loaded with postData sends nothing, as Electron's", navRequests["?step=posted"].Count == postsBefore,
        $"requests={navRequests["?step=posted"].Count - postsBefore} method={navRequests["?step=posted"].Last().Method}");

    // A javascript: URL makes no request, so its options stay pending while the page navigates elsewhere.
    _ = window.LoadUrl("javascript:location.href='app://test/nav?step=after-js'", new LoadUrlOptions { ExtraHeaders = "X-One: js" });
    await NavPage("?step=after-js").Task.WaitAsync(TimeSpan.FromSeconds(10));
    var afterJs = navRequests["?step=after-js"].Last();
    Check("loadURL options never reach another URL's navigation", Header(afterJs, "X-One") is null, Header(afterJs, "X-One"));

    window.WebContents.SetUserAgent("RiftwayTest/2.0");
    Check("setUserAgent then getUserAgent", window.WebContents.GetUserAgent() == "RiftwayTest/2.0", window.WebContents.GetUserAgent());
    // Another origin: a new renderer, which must still get the override.
    var (other, otherAgent) = await Load("app://other/nav?step=set");
    Check("setUserAgent: header and navigator on another origin", Header(other, "User-Agent") == "RiftwayTest/2.0" && otherAgent == "RiftwayTest/2.0",
        $"header={Header(other, "User-Agent")} navigator={otherAgent}");

    window.WebContents.SetUserAgent("");
    var restored = window.WebContents.GetUserAgent();
    var (reset, resetAgent) = await Load("app://test/nav?step=reset");
    Check("setUserAgent(\"\") restores the default", restored.Contains("Chrome/") && !restored.Contains("RiftwayTest")
        && Header(reset, "User-Agent") == restored && resetAgent == restored,
        $"get={restored} header={Header(reset, "User-Agent")} navigator={resetAgent}");

    File.Delete(upload);
}

// Local Network Access: pages reach a server on the loopback address as in Electron, whose permission check handler
// decides it and grants by default, whatever the document's origin.
async Task RunLoopbackChecks(ConcurrentQueue<(string Name, bool Pass, string Detail)> results)
{
    var hits = new ConcurrentQueue<string>();
    using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    using var stop = new CancellationTokenSource();
    var connections = new ConcurrentQueue<Task>();
    var serving = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            var client = await listener.AcceptTcpClientAsync(stop.Token);
            // One task per connection: Chromium may open a preconnect that never sends a request.
            connections.Enqueue(Task.Run(async () =>
            {
                try
                {
                    using var owned = client;
                    using var stream = client.GetStream();
                    var buffer = new byte[8192];
                    var read = await stream.ReadAsync(buffer, stop.Token);
                    var target = System.Text.Encoding.ASCII.GetString(buffer, 0, read).Split("\r\n")[0].Split(' ').ElementAtOrDefault(1) ?? "";
                    hits.Enqueue(target);
                    // A "-page" path is a dev server's page: it loads a script and fetches from its own server.
                    var page = target.EndsWith("-page", StringComparison.Ordinal);
                    var body = page
                        ? System.Text.Encoding.UTF8.GetBytes($"<!doctype html><script src=\"{target}-script\"></script><script>fetch('{target}-fetch')</script>")
                        : target.EndsWith("-script", StringComparison.Ordinal) ? "void 0"u8.ToArray() : "loopback ok"u8.ToArray();
                    await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 200 OK\r\nContent-Type: {(page ? "text/html" : "text/plain")}\r\nAccess-Control-Allow-Origin: *\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), stop.Token);
                    await stream.WriteAsync(body, stop.Token);
                }
                catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or IOException) { }
            }));
        }
    });

    try
    {
        async Task<bool> Reached(params string[] paths)
        {
            for (var i = 0; i < 50 && !paths.All(hits.Contains); i++) await Task.Delay(100);
            return paths.All(hits.Contains);
        }

        async Task<string> Frame(BrowserWindow target, string setup)
            => (await target.WebContents.ExecuteJavaScriptAsync(
                $"(() => {{ const f = document.createElement('iframe'); {setup}; document.body.appendChild(f); return 'added'; }})()"))?.GetValue<string>() ?? "";

        // The app's page, a sandboxed srcdoc frame of it (an opaque origin, as a preview of generated HTML), and a framed
        // dev server page in a generated-HTML preview's sandbox.
        async Task Check(string name, BrowserWindow target, string page)
        {
            var console = new ConcurrentQueue<string>();
            void OnConsole(object? sender, ConsoleMessageEventArgs e) => console.Enqueue(e.Message);
            target.WebContents.ConsoleMessage += OnConsole;
            try
            {
                await target.LoadUrl(page);
                var path = $"/{name.Replace(' ', '-')}";
                var fetched = await target.WebContents.ExecuteJavaScriptAsync(
                    $"fetch('http://127.0.0.1:{port}{path}').then(r => r.text(), e => 'error: ' + e.message)");
                results.Enqueue(($"loopback fetch from {page} ({name})", fetched?.GetValue<string>() == "loopback ok" && hits.Contains(path),
                    $"{fetched} {string.Join(" | ", console)}"));
                await Frame(target, $"f.sandbox = 'allow-scripts'; f.srcdoc = '<script>fetch(\"http://localhost:{port}{path}-srcdoc\")</script>'");
                results.Enqueue(($"loopback fetch from a sandboxed srcdoc frame of {page} ({name})", await Reached(path + "-srcdoc"), string.Join(" | ", console)));
                var framed = path + "-framed-page";
                await Frame(target, $"f.sandbox = 'allow-scripts allow-forms allow-same-origin'; f.src = 'http://localhost:{port}{framed}'");
                results.Enqueue(($"loopback dev server page framed in {page} ({name})", await Reached(framed, framed + "-script", framed + "-fetch"),
                    $"page={hits.Contains(framed)} script={hits.Contains(framed + "-script")} fetch={hits.Contains(framed + "-fetch")} {string.Join(" | ", console)}"));
            }
            finally
            {
                target.WebContents.ConsoleMessage -= OnConsole;
            }
        }

        async Task<bool> SrcdocReaches(BrowserWindow target, string tag)
        {
            await Frame(target, $"f.sandbox = 'allow-scripts'; f.srcdoc = '<script>fetch(\"http://localhost:{port}/{tag}\")</script>'");
            return await Reached("/" + tag);
        }

        // The frame reports its fetch's outcome itself, so a refusal is seen rather than waited for.
        async Task<string> SrcdocOutcome(BrowserWindow target, string tag)
            => (await target.WebContents.ExecuteJavaScriptAsync(
                $"new Promise(done => {{ const f = document.createElement('iframe'); addEventListener('message', e => {{ done(String(e.data)); f.remove(); }}, {{ once: true }}); f.sandbox = 'allow-scripts'; "
                + $"f.srcdoc = '<script>fetch(\"http://localhost:{port}/{tag}\").then(() => parent.postMessage(\"reached\", \"*\"), () => parent.postMessage(\"refused\", \"*\"))</script>'; document.body.appendChild(f); }})"))?.GetValue<string>() ?? "";

        await Check("window", window!, "app://localhost/nav?step=lna-window");
        await Check("window custom host", window!, "app://test/nav?step=lna-test");
        var offscreen = new BrowserWindow(new BrowserWindowOptions
        {
            Show = false,
            WebPreferences = new WebPreferences { Preload = Path.Combine(web, "preload.js"), Offscreen = new OffscreenOptions() },
        });
        try { await Check("offscreen", offscreen, "app://localhost/nav?step=lna-offscreen"); }
        finally
        {
            var gone = new TaskCompletionSource();
            offscreen.WebContents.Destroyed += (_, _) => gone.TrySetResult();
            offscreen.Close();
            await gone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        // Closing a page must not take the grant from the session's other pages.
        await Task.Delay(500);
        results.Enqueue(("loopback fetch from a srcdoc frame after another page closed", await SrcdocReaches(window!, "after-close"), ""));

        // Electron decides Local Network Access with the check handler alone: the request handler is never asked.
        var checks = new ConcurrentQueue<string>();
        var requests = new ConcurrentQueue<string>();
        var session = window!.WebContents.Session;
        const string NotificationState = "Notification.permission";
        // An override the app set itself through the debugger, before the check handler.
        var debugger_ = window.WebContents.Debugger;
        debugger_.Attach();
        await debugger_.SendCommandAsync("Browser.setPermission", new JsonObject { ["permission"] = new JsonObject { ["name"] = "notifications" }, ["setting"] = "granted" });
        var notificationsBefore = (await window.WebContents.ExecuteJavaScriptAsync(NotificationState))?.GetValue<string>();
        session.SetPermissionRequestHandler((_, permission, _) => { requests.Enqueue(permission); return Task.FromResult(true); });
        session.SetPermissionCheckHandler((_, permission, origin, details) =>
        {
            if (permission != "loopback-network") return true;
            checks.Enqueue($"{origin} {details.RequestingUrl} main={details.IsMainFrame} embedding={details.EmbeddingOrigin}");
            return false;
        });
        try
        {
            var denied = await window.WebContents.ExecuteJavaScriptAsync(
                $"fetch('http://127.0.0.1:{port}/check-denied').then(r => r.text(), e => 'error: ' + e.message)");
            results.Enqueue(("a check handler refusing loopback-network refuses the fetch, unasked by the request handler",
                denied?.GetValue<string>() is { } text && text.StartsWith("error", StringComparison.Ordinal) && !hits.Contains("/check-denied")
                    && checks.Contains("app://test/ app://test/nav?step=lna-test main=True embedding=app://test/") && !requests.Contains("loopback-network"),
                $"{denied} checks=[{string.Join("; ", checks)}] requests=[{string.Join("; ", requests)}]"));
            var notifications = await window.WebContents.ExecuteJavaScriptAsync(NotificationState);
            // Riftway replays the app's recorded overrides after the reset it sends when a handler is first set (drift E49).
            results.Enqueue(("setting a check handler keeps the app's own DevTools permission overrides", notificationsBefore == "granted" && notifications?.GetValue<string>() == "granted", $"before={notificationsBefore} after={notifications}"));

            // With a handler already set, the app's override survives a swap to another handler: nothing is reset.
            await debugger_.SendCommandAsync("Browser.setPermission", new JsonObject { ["permission"] = new JsonObject { ["name"] = "notifications" }, ["setting"] = "granted" });
            session.SetPermissionCheckHandler((_, _, _, _) => true);
            await Task.Delay(500);
            var afterSwap = (await window.WebContents.ExecuteJavaScriptAsync(NotificationState))?.GetValue<string>();
            results.Enqueue(("replacing a check handler by another keeps the app's own DevTools permission overrides", afterSwap == "granted", $"after={afterSwap}"));
        }
        finally
        {
            session.SetPermissionCheckHandler(null);
        }

        // Electron asks the check handler on every request: a grant is not remembered, so the second request can be refused.
        var grant = true;
        var asked = 0;
        session.SetPermissionCheckHandler((_, permission, _, _) =>
        {
            if (permission == "loopback-network") Interlocked.Increment(ref asked);
            return permission != "loopback-network" || Volatile.Read(ref grant);
        });
        try
        {
            var first = await window.WebContents.ExecuteJavaScriptAsync(
                $"fetch('http://127.0.0.1:{port}/check-first').then(r => r.text(), e => 'error: ' + e.message)");
            var askedForFirst = Volatile.Read(ref asked);
            Volatile.Write(ref grant, false);
            var second = await window.WebContents.ExecuteJavaScriptAsync(
                $"fetch('http://127.0.0.1:{port}/check-second').then(r => r.text(), e => 'error: ' + e.message)");
            var askedForSecond = Volatile.Read(ref asked) - askedForFirst;
            results.Enqueue(("a check handler that granted a loopback fetch is asked again and can refuse the next",
                first?.GetValue<string>() == "loopback ok" && second?.GetValue<string>() is { } again && again.StartsWith("error", StringComparison.Ordinal) && !hits.Contains("/check-second")
                    && askedForFirst >= 1 && askedForSecond >= 1,
                $"first={first} second={second} askedForFirst={askedForFirst} askedForSecond={askedForSecond}"));
        }
        finally
        {
            session.SetPermissionCheckHandler(null);
            session.SetPermissionRequestHandler(null);
            // Granted, not prompt: a prompt override would refuse every later notification request unasked, and nothing after this reads it.
            await debugger_.SendCommandAsync("Browser.setPermission", new JsonObject { ["permission"] = new JsonObject { ["name"] = "notifications" }, ["setting"] = "granted" });
            debugger_.Detach();
        }
        results.Enqueue(("loopback fetch from a srcdoc frame once the check handler is removed", await SrcdocReaches(window, "handler-removed"), ""));

        // No handler: an app's debugger that set an override and detaches must not take Riftway's grant with it.
        debugger_.Attach();
        try { await debugger_.SendCommandAsync("Browser.setPermission", new JsonObject { ["permission"] = new JsonObject { ["name"] = "notifications" }, ["setting"] = "granted" }); }
        finally { debugger_.Detach(); }
        await Task.Delay(500);
        results.Enqueue(("loopback fetch from a srcdoc frame after an app's debugger that set an override detached", await SrcdocReaches(window, "debugger-detached"), ""));

        // No handler: the app's override survives a second default-session page that opens and closes, which drops the context's overrides.
        debugger_.Attach();
        try
        {
            await debugger_.SendCommandAsync("Browser.setPermission", new JsonObject { ["permission"] = new JsonObject { ["name"] = "notifications" }, ["setting"] = "granted" });
            var second = new BrowserWindow(new BrowserWindowOptions { Show = false, WebPreferences = new WebPreferences { Preload = Path.Combine(web, "preload.js") } });
            await second.LoadUrl("app://localhost/nav?step=lna-second");
            var secondGone = new TaskCompletionSource();
            second.WebContents.Destroyed += (_, _) => secondGone.TrySetResult();
            second.Close();
            await secondGone.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(1000);
            var afterClose = (await window.WebContents.ExecuteJavaScriptAsync(NotificationState))?.GetValue<string>();
            results.Enqueue(("the app's DevTools permission override survives another default-session page closing", afterClose == "granted", $"after={afterClose}"));
            results.Enqueue(("loopback fetch from a srcdoc frame after another page closed, the app's override set", await SrcdocReaches(window, "second-closed"), ""));

            // The app's own reset drops Riftway's grant too, which goes out again while no handler is set.
            await debugger_.SendCommandAsync("Browser.resetPermissions");
            results.Enqueue(("loopback fetch from a srcdoc frame after the app reset its permission overrides", await SrcdocReaches(window, "app-reset"), ""));
        }
        finally { debugger_.Detach(); }

        // The app's own override wins over Riftway's grant on every path: a wildcard denial of loopback-network stays in force
        // when another default-session page opens, which grants again first and replays the app's record after.
        debugger_.Attach();
        BrowserWindow? other = null;
        try
        {
            await debugger_.SendCommandAsync("Browser.setPermission", new JsonObject { ["permission"] = new JsonObject { ["name"] = "loopback-network" }, ["setting"] = "denied" });
            var otherArrived = new TaskCompletionSource<Task>();
            WebContents.ContextIdHoldForTests = release => otherArrived.TrySetResult(release());
            other = new BrowserWindow(new BrowserWindowOptions { Show = false, WebPreferences = new WebPreferences { Preload = Path.Combine(web, "preload.js") } });
            await other.LoadUrl("app://localhost/nav?step=lna-override-wins");
            // Its grant and the app's record are issued once its context id arrived, in that order.
            await (await otherArrived.Task.WaitAsync(TimeSpan.FromSeconds(10))).WaitAsync(TimeSpan.FromSeconds(10));
            WebContents.ContextIdHoldForTests = null;
            var outcome = await SrcdocOutcome(window, "override-wins");
            results.Enqueue(("the app's loopback-network denial still refuses a srcdoc frame's fetch after another page opened", outcome == "refused" && !hits.Contains("/override-wins"), $"outcome={outcome}"));
            await debugger_.SendCommandAsync("Browser.resetPermissions");
        }
        finally
        {
            WebContents.ContextIdHoldForTests = null;
            debugger_.Detach();
            if (other is not null)
            {
                var otherGone = new TaskCompletionSource();
                other.WebContents.Destroyed += (_, _) => otherGone.TrySetResult();
                other.Close();
                await otherGone.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        // A page whose context id is still pending when a handler is set must not grant after the reset the handler caused.
        var guardChecks = new ConcurrentQueue<string>();
        // The test seam holds the new page's context id back until the handler is set, an order a real reply cannot be raced into.
        var held = new TaskCompletionSource<Func<Task>>();
        var firstHeld = 0;
        WebContents.ContextIdHoldForTests = release =>
        {
            if (Interlocked.Exchange(ref firstHeld, 1) == 0) held.TrySetResult(release);
            else _ = release();
        };
        var pending = new BrowserWindow(new BrowserWindowOptions { Show = false, WebPreferences = new WebPreferences { Preload = Path.Combine(web, "preload.js") } });
        try
        {
            await pending.LoadUrl("app://localhost/nav?step=lna-pending");
            var heldInTime = await Task.WhenAny(held.Task, Task.Delay(TimeSpan.FromSeconds(10))) == held.Task;
            var release = heldInTime ? held.Task.Result : () => Task.CompletedTask;
            // The hold is still pending when the handler is set: the check fails rather than passes if the id never arrived held.
            var holdPending = heldInTime;
            session.SetPermissionCheckHandler((_, permission, origin, _) =>
            {
                if (permission != "loopback-network") return true;
                guardChecks.Enqueue(origin);
                return false;
            });
            // The handler's reset reached the context once the first page's loopback fetch is asked of the handler.
            for (var i = 0; i < 100 && guardChecks.IsEmpty; i++)
            {
                await window.WebContents.ExecuteJavaScriptAsync($"fetch('http://127.0.0.1:{port}/guard-probe').then(r => r.text(), e => 'error: ' + e.message)");
                if (guardChecks.IsEmpty) await Task.Delay(50);
            }
            var resetSeen = !guardChecks.IsEmpty;
            await release().WaitAsync(TimeSpan.FromSeconds(10));
            var guarded = await pending.WebContents.ExecuteJavaScriptAsync(
                $"fetch('http://127.0.0.1:{port}/guard-main').then(r => r.text(), e => 'error: ' + e.message)");
            var srcdoc = await SrcdocOutcome(pending, "guard-srcdoc");
            results.Enqueue(("a check handler set while a new page's context id is pending refuses its loopback fetches and is asked",
                holdPending && resetSeen && guarded?.GetValue<string>() is { } refused && refused.StartsWith("error", StringComparison.Ordinal) && srcdoc == "refused"
                    && !hits.Contains("/guard-main") && !hits.Contains("/guard-srcdoc") && guardChecks.Contains("app://localhost/"),
                $"holdPending={holdPending} resetSeen={resetSeen} main={guarded} srcdoc={srcdoc} asked=[{string.Join("; ", guardChecks)}]"));
        }
        finally
        {
            WebContents.ContextIdHoldForTests = null;
            session.SetPermissionCheckHandler(null);
            var pendingGone = new TaskCompletionSource();
            pending.WebContents.Destroyed += (_, _) => pendingGone.TrySetResult();
            pending.Close();
            await pendingGone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

    }
    finally
    {
        // Every connection task ends before the token source and listener are disposed.
        stop.Cancel();
        listener.Stop();
        try { await serving; } catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or System.Net.Sockets.SocketException) { }
        await Task.WhenAll(connections);
    }
}

app.Ready += (_, _) =>
{
    window = new BrowserWindow(new BrowserWindowOptions
    {
        Title = "Riftway protocol test",
        WebPreferences = new WebPreferences { Preload = Path.Combine(web, "preload.js") },
    });
    // Right after construction, before any navigation.
    window.WebContents.SetUserAgent("RiftwayTest/0.9");
    // Queued until the preload is registered: the options must survive the wait.
    window.LoadUrl("app://test/index.html", new LoadUrlOptions { ExtraHeaders = "X-Initial: queued" });

    _ = Task.Delay(testTimeout).ContinueWith(_ =>
    {
        if (failures < 0)
        {
            Console.WriteLine("FAIL  no report from the page in time");
            window.Close();
        }
    }, TaskScheduler.Default);
};

app.Run();
Console.WriteLine(failures < 0 ? "RESULT: no report" : $"RESULT: {failures} failure(s)");
return failures;

static async Task<Exception?> Assert(Func<Task> act)
{
    try { await act(); return null; }
    catch (Exception e) { return e; }
}
