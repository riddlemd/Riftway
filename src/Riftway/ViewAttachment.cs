using System.Text.Json;
using System.Text.Json.Nodes;
using Riftway.Cef;

namespace Riftway;

/// <summary>A <see cref="WebContentsView"/> following an element of its window's page, from
/// <see cref="BrowserWindow.AttachViewToElement"/>: the view takes the bounds, visibility and clipping of the page's
/// <c>[riftway-view="name"]</c> element. Dispose to stop following it.</summary>
/// <remarks>The view is a native view, drawn above the page: anything of the page's that must draw over it (a menu, a
/// popover) needs <see cref="FreezeAsync"/> or the element's <c>riftway-view-freeze-when</c> selector. Bounds follow one
/// frame or more behind the page, and a partly clipped element sizes the view to its visible part (drift V20). Events are
/// raised on the UI thread.</remarks>
public sealed class ViewAttachment : IDisposable
{
    // The views with a live attachment, so a second one cannot fight over a view. UI thread.
    private static readonly ViewClaims s_claims = new();

    // UI thread only, as everything below; IsFrozen of _freeze is also read from any thread.
    private readonly AnchorTracker _tracker = new();
    private readonly WebContents _host;
    private readonly UndoSteps _undo = new();
    private AnchorReport? _report;
    private readonly FreezeOwnership _freeze = new();
    private bool _disposed;
    // Bumped by each freeze and unfreeze, so a capture that finishes late does not hide a view thawed meanwhile.
    private int _freezeGeneration;
    private FreezeSequence? _freezing;

    // UI thread.
    internal ViewAttachment(BrowserWindow window, WebContentsView view, string name)
    {
        Window = window;
        View = view;
        Name = name;
        _host = window.WebContents;
        s_claims.Claim(view);
        _undo.Add(() => s_claims.Release(view));
        try
        {
            if (view.Parent != window.ContentView)
            {
                window.ContentView.AddChildView(view);
                _undo.Add(() =>
                {
                    if (View.Parent == Window.ContentView) Window.ContentView.RemoveChildView(View);
                });
            }
            view.SetVisible(false);
            _host.ViewAnchorsReported += OnReported;
            _undo.Add(() => _host.ViewAnchorsReported -= OnReported);
            _host.ViewAnchorsLost += OnHostLost;
            _undo.Add(() => _host.ViewAnchorsLost -= OnHostLost);
            // Before the call: it counts the name first, and may throw after.
            _undo.Add(() => _host.DisableViewAnchors(name));
            _host.EnableViewAnchors(name);
            // A host destroyed without Dispose must not keep the view claimed.
            var destroyed = _host.DestroyedToken.Register(() => CefThread.RunOnUi(Release));
            _undo.Add(destroyed.Dispose);
        }
        catch
        {
            _undo.Run();
            throw;
        }
    }

    // UI thread: the attachment ends, by Dispose or by its host going.
    private void Release()
    {
        if (_disposed) return;
        _disposed = true;
        _undo.Run();
    }

    /// <summary>The window whose page holds the element.</summary>
    public BrowserWindow Window { get; }

    /// <summary>The view following the element.</summary>
    public WebContentsView View { get; }

    /// <summary>The element's <c>riftway-view</c> value.</summary>
    public string Name { get; }

    /// <summary>The element appeared in the page (first seen, or back after <see cref="ElementRemoved"/>).</summary>
    public event EventHandler? ElementAttached;

    /// <summary>The element left the page (removed, or the page navigated away); the view is hidden, and stays attached
    /// for an element of the same name to come back. Close the view here if it is no longer wanted.</summary>
    public event EventHandler? ElementRemoved;

    /// <summary>Whether the view shows a still picture instead of the live page.</summary>
    public bool IsFrozen => _freeze.IsFrozen;

    /// <summary>Draws a picture of the view's page over the element (the part of it that was on screen) and hides the view,
    /// so the host page can draw over that area. Completes once the view is hidden.</summary>
    /// <remarks>The picture is a canvas in a closed shadow root of the element, out of reach of the host page's scripts, so
    /// the element must not have a shadow root of its own, and a custom element (hyphenated tag) or one with an
    /// <c>is</c> attribute gets none. If the page cannot be captured or the picture cannot be drawn, the
    /// view is hidden without one. Always completes, also when the host page closes or crashes meanwhile.
    /// If the element is not visible when this is called, the view is hidden with no picture, and the area stays empty when the
    /// element reappears until <see cref="Unfreeze"/>. Called while the element's <c>riftway-view-freeze-when</c> freeze is
    /// active, it makes the freeze the app's: the selector no longer matching does not thaw it.</remarks>
    public Task FreezeAsync() => Freeze(automatic: false);

    private Task Freeze(bool automatic) => CefThread.InvokeOnUi(() =>
    {
        if (_disposed) return Task.CompletedTask;
        if (!_freeze.Begin(automatic)) return _freezing?.Completion ?? Task.CompletedTask;
        var generation = ++_freezeGeneration;
        if (!_tracker.Visible || _report is not { } report)
        {
            ApplyVisibility();
            return Task.CompletedTask;
        }
        var visible = AnchorGeometry.VisibleRect(report);
        var sequence = _freezing = new FreezeSequence(Name, CapturePicture,
            url =>
            {
                var drawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _host.DeliverViewAnchors(new JsonObject
                {
                    ["t"] = "freeze", ["name"] = Name, ["url"] = url,
                    ["x"] = visible.X - report.Rect.X, ["y"] = visible.Y - report.Rect.Y, ["w"] = visible.Width, ["h"] = visible.Height,
                }, () => drawn.TrySetResult());
                return drawn.Task;
            },
            ApplyVisibility, () => generation == _freezeGeneration && !_disposed, CefThread.RunOnUi, _host.DestroyedToken);
        sequence.Start();
        return sequence.Completion;
    });

    private async Task<string?> CapturePicture()
    {
        try { return (await View.WebContents.CapturePageAsync().WaitAsync(View.WebContents.DestroyedToken)).ToDataUrl(); }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Riftway] Capturing view '{Name}' failed: {e.Message}");
            return null;
        }
    }

    /// <summary>Shows the live view again and clears the picture.</summary>
    public void Unfreeze() => CefThread.InvokeOnUi(() =>
    {
        Thaw();
        return true;
    });

    // UI thread. The view shows before the picture goes: it draws above it.
    private void Thaw()
    {
        if (!_freeze.End()) return;
        _freezeGeneration++;
        _freezing?.Abandon();
        _freezing = null;
        ApplyVisibility();
        _host.DeliverViewAnchors(new JsonObject { ["t"] = "thaw", ["name"] = Name }, null);
    }

    /// <summary>Stops following the element, clears any picture, and takes the view out of the window if attaching put it
    /// there.</summary>
    public void Dispose() => CefThread.InvokeOnUi(() =>
    {
        if (_disposed) return true;
        Thaw();
        Release();
        return true;
    });

    // UI thread.
    private void OnReported(IReadOnlyDictionary<string, AnchorReport> anchors)
    {
        if (_disposed) return;
        _report = anchors.GetValueOrDefault(Name);
        Apply(_tracker.Update(_report, _host.GetZoomFactor()));
    }

    // UI thread: the host's document was replaced or its renderer died. Its picture and element are gone; the view stays
    // hidden until the new document reports the element.
    private void OnHostLost()
    {
        if (_disposed) return;
        _report = null;
        if (_freeze.End())
        {
            _freezeGeneration++;
            _freezing?.Abandon();
            _freezing = null;
        }
        Apply(_tracker.Reset());
    }

    // UI thread.
    private void Apply(AnchorChange change) => ApplyChange(this, change,
        () => View.SetBounds(_tracker.Bounds), ApplyVisibility, OnFreezeChanged, ElementAttached, ElementRemoved);

    /// <summary>Applies a report's changes: placement and freezing first, then the events, each in its own try/catch, so a
    /// throwing handler cannot skip the rest of the report.</summary>
    internal static void ApplyChange(object sender, AnchorChange change, Action bounds, Action visibility, Action freeze,
        EventHandler? attached, EventHandler? removed)
    {
        if (change.HasFlag(AnchorChange.Bounds)) bounds();
        if (change.HasFlag(AnchorChange.Visibility)) visibility();
        if (change.HasFlag(AnchorChange.Freeze)) freeze();
        if (change.HasFlag(AnchorChange.Attached)) Raise(attached, sender, "element-attached");
        if (change.HasFlag(AnchorChange.Removed)) Raise(removed, sender, "element-removed");
    }

    private static void Raise(EventHandler? handler, object sender, string name)
    {
        try { handler?.Invoke(sender, EventArgs.Empty); }
        catch (Exception e) { Console.Error.WriteLine($"[Riftway] An {name} handler failed: {e}"); }
    }

    // UI thread.
    private void OnFreezeChanged()
    {
        switch (_freeze.OnSelector(_tracker.FreezeRequested))
        {
            case FreezeStep.Freeze: _ = Freeze(automatic: true); break;
            case FreezeStep.Thaw: Thaw(); break;
        }
    }

    // UI thread.
    private void ApplyVisibility() => View.SetVisible(_tracker.Visible && !IsFrozen);
}
