# `<webview>` parity: element-anchored views (Phase A)

Against Electron **v44.5.1** (`docs/api/webview-tag.md`). Electron's `<webview>` is a guest page composited inside the
host page's own rendering. Riftway has no `<webview>` tag yet (M7, needs a CEF patch for in-page compositing). Phase A,
with stock CEF: a `WebContentsView` (a native view, own process, optional own partition) placed over a host page element
and kept on it.

## API

Host page (any web UI): mark the element.

```html
<div riftway-view="preview" riftway-view-freeze-when=".menu.open" style="flex: 1"></div>
```

Blazor: `<RiftwayWebView Name="preview" FreezeWhen=".menu.open" class="pane" />` (Riftway.Blazor) renders that div.

Main process:

```csharp
var guest = new WebContentsView(new() { WebPreferences = new() { Partition = "persist:preview" } }); // no Preload: no bridge
using var anchor = window.AttachViewToElement(guest, "preview");  // joins window.ContentView, hidden until the element is seen
anchor.ElementRemoved += (_, _) => { /* the element left the page: close the view, or wait for it to come back */ };
await guest.WebContents.LoadUrl("https://example.com");
await anchor.FreezeAsync();  // picture into the element, view hidden: the host page can draw over it
anchor.Unfreeze();
```

| Member | Behaviour |
|---|---|
| `BrowserWindow.AttachViewToElement(view, name)` | Returns a `ViewAttachment`. Adds the view to `ContentView` if it is elsewhere; hidden until the element is reported. |
| `ViewAttachment.ElementAttached` / `ElementRemoved` | The element appeared / left the page (a navigation of the host page counts as leaving). The view stays attached; it is hidden while the element is gone. UI thread. |
| `ViewAttachment.FreezeAsync()` / `Unfreeze()` / `IsFrozen` | `CapturePageAsync` of the view's page, drawn in a closed shadow root of the element over the part that was on screen, then the view hides; `Unfreeze` shows the view, then removes the picture. Always completes: also when the host closes, its renderer dies or the capture fails (the view is hidden without a picture). |
| `riftway-view-freeze-when="<selector>"` | Frozen while any element matches the selector (checked on every DOM change), live again when none does; an explicit `FreezeAsync` during that freeze makes it the app's, so it ends only with `Unfreeze`. |
| `ViewAttachment.Dispose()` | Stops following, removes the picture, removes the view from `ContentView` if attaching put it there. With the last attachment of a page gone, the page's script disconnects its observers and listeners and stops its timer. |
| A view already attached | `AttachViewToElement` throws `InvalidOperationException` for a view that has a live attachment (to this window or another); disposing the attachment frees the view. |
| Host navigation or crash | A new document in the host page clears a freeze and hides the view until the new document reports the element (`ElementRemoved`, then `ElementAttached`). A dead host renderer hides the view the same way. |
| A throwing `ElementAttached` / `ElementRemoved` handler | Logged to stderr; bounds, visibility and freezing are applied before the events, and the other attachments of the page get the report. |

## How it follows the element

The host page's preload world (`src/Riftway/Ipc/view-anchor.js`, idle until a view is attached) watches every
`[riftway-view]` element whose name an attachment follows (the main process sends the names with each attach and dispose)
with `ResizeObserver`, `IntersectionObserver`, a `MutationObserver` on the document, captured
`scroll` listeners, `resize`, `visibilitychange` and transition/animation ends, and measures once per animation frame
(100 ms timer fallback when the page runs no frames). It reports, only when something changed, each element's **border
box**, the clip of each ancestor whose `overflow` (or `contain: paint`) clips it, and of each `clip-path: inset()` (nearest first, at most 32; the
main process ignores more, and treats an anchor with a non-finite number or one beyond 1e7 as not visible), the viewport size, whether it is
shown (`checkVisibility()` with `visibility`), and whether its freeze selector matches. The main process
(`AnchorGeometry`, `AnchorTracker`) intersects the box with the clips and viewport, multiplies by the page's zoom factor
to DIPs (each edge rounded), and calls `SetBounds` / `SetVisible` on the UI thread only when they change. View and page
coordinates are both relative to the content area, so the title bar needs no offset (checked by screen pixels on macOS).

## Differences from `<webview>` (DRIFT V20)

| `<webview>` | Phase A |
|---|---|
| Composited in the host page: scrolls, clips and transforms in the same frame | A native view moved after the page reports: one frame or more behind during fast scroll/resize (6–20 ms measured on macOS) |
| Host content can draw over it | The view draws above the host page: overlays need `FreezeAsync` or `riftway-view-freeze-when` |
| A partly clipped guest is cropped | The guest is resized to its visible part (it re-lays out while partly scrolled out) |
| `border-radius`, `clip-path`, `transform`, `opacity` on the host element apply | `clip-path: inset()` clips (see below); `border-radius`, other `clip-path` shapes, masks, `opacity` and the rotation or scale of `transform` are ignored: the view is an axis-aligned rectangle |
| Any frame can host one | Only the host page's top frame's elements |
| `ipcRenderer.sendToHost`, `ipc-message`, `<webview>` attributes and DOM events | None: use the view's `WebContents` (events, `ExecuteJavaScriptAsync`, `SendInputEvent`, `SetWindowOpenHandler`) |
| Frozen picture n/a | The picture is a PNG of the captured page; its colours can shift slightly (captured in the display's colour space) |

## Clipping: what is and is not followed

Followed:
- `overflow` and `contain: paint|strict|content` ancestors clip to their client box; `display: contents` ancestors are
  skipped (they have no box).
- An absolute or fixed anchor is not clipped by the overflow of ancestors outside its containing block. An ancestor is
  a containing block for both when it has a non-`none` `transform`, `translate`, `rotate`, `scale`, `perspective`,
  `filter` or `backdrop-filter`, `contain: layout|paint|strict|content`, `content-visibility: auto`, or a `will-change`
  naming transform, translate, rotate, scale, perspective or filter; an absolute anchor's
  also includes the nearest positioned ancestor. `content-visibility: auto` also clips to its padding box like an
  overflow ancestor (paint containment). `container-type` is not one in Chromium (no layout containment), so it
  does not stop the skipping.
- `clip-path: inset(...)` on the anchor or any ancestor (also one outside the containing block, which clip-path still
  clips) clips to the inset rectangle of that element's border box: one to four offsets in px or %, as `getComputedStyle`
  returns them; a `round` radius is ignored.

Not supported (the anchor's rect is then not cut by it):
- `clip-path` shapes other than `inset()` (`circle`, `ellipse`, `polygon`, `path`, `url`, `xywh`, `rect`), an `inset()` with
  a `calc()` offset, an `inset()` followed by a reference box other than `border-box` (`padding-box`, `content-box`,
  `margin-box`), and rounded `inset()` corners; `border-radius`; `mask` and `mask-image`; `opacity`.
- Rotated or scaled ancestors or anchors, where the box is no longer an axis-aligned rectangle: the anchor's rect is
  `getBoundingClientRect()`, the axis-aligned bounding box of the transformed box, so the view covers that box. An
  overflow ancestor's clip is its untransformed client size placed at its bounding box's origin, which is only right
  for a translation; an `inset()` resolves against the bounding box.
- Clips of ancestors in a parent frame (top-frame elements only).

## Isolation

A view created without `Preload` gets no app preload; the page's main world has no `riftway`, `__riftwayIpc` or other
Riftway globals (WindowTest checks it). Riftway's own runtime still runs in the page's isolated world, as in every
Riftway page, unreachable from the page; the raw channel and `ipcRenderer` are not there either (checked). A `persist:`
partition gives the guest its own session (cookies, storage) and a renderer process apart from the host's.

**Session preload scripts still run in the guest.** Scripts registered with `Session.RegisterPreloadScript` apply to every
page of a session, so a guest that should have no bridge needs a partition of its own: not the host's session, and no
preload registered on it.

**What the host page's script can and cannot do.** The host page is the app's own UI, but a third-party guest must not
leak into it. Host-page script can move, resize, hide, remove and freeze the anchor element (by
`riftway-view-freeze-when` or by adding the attribute), but cannot read the guest's pixels or reach its DOM: the freeze
picture is a `<canvas>` in a **closed shadow root** that only the preload's own closure holds, so nothing of it is in the
element's attributes, inline style, computed style, `innerHTML` or `outerHTML`, no data URL is in the DOM, and
`element.shadowRoot` is `null` (WindowTest checks each). The guest's page runs in another process and origin.

- Anchors that are custom elements (a hyphen in the tag name) or use `is=` get **no freeze picture**: Blink gives a
  custom element's shadow root, from any world, to its `ElementInternals`. The view is hidden on freeze all the same.
- An anchor with a shadow root of its own gets no picture either (`attachShadow` fails); the view is hidden.
- The closed shadow root stays on the anchor element after its first freeze, so the element cannot get a shadow root
  of its own afterwards.
- While frozen the root sets `:host{position:relative}` on a non-positioned anchor, which can shift absolutely
  positioned children of that anchor.
- `FreezeAsync` while the element is off screen freezes with no picture.

## Verification

`samples/Riftway.WindowTest --only view-anchor` (macOS bundle): clipped bounds, scroll, resize, `display:none`,
`visibility:hidden`, scrolled out, page zoom 1.5, removal and return, `display: contents` and absolute clipping, an
anchor named `constructor`, a throwing handler on the first of several attachments, guest globals (main and isolated
world), partition cookies and process, CSS `:hover` via `SendInputEvent`, screen pixels of the live view, of the frozen
picture and of the host after `Unfreeze` (`screencapture -l`; skipped off macOS), what host script can read after a
freeze, an anchor with its own shadow root, freeze and freeze-when, host reload and renderer crash, a view attached
twice or to two windows, `Dispose` and the idle page script, and `FreezeAsync` while the host closes, an anchor with an `is` attribute, containing-block ancestors (each property, absolute and fixed) and `clip-path` (`inset()` on the anchor, percentages and a radius on an ancestor, `circle()`). Unit tests: `ViewAnchorTests`, `FreezeSequenceTests` (the freeze sequence against fakes: host closing, disposal, a faulting capture or delivery, unfreezing mid-capture), `RiftwayWebViewTests`. The destroyed-context decision is unit-tested; no DevTools trigger destroys the host's isolated context without a navigation or crash, which the reload and crash checks already cover. Input in these checks is
synthetic (DevTools), not a real mouse. Run on macOS only so far, at the display's scale factor of that machine.
