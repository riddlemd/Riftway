using Riftway.Cef;

namespace Riftway;

public sealed partial class BrowserWindow
{
    /// <summary>Makes <paramref name="view"/> follow the page's <c>[riftway-view="<paramref name="name"/>"]</c> element: its
    /// bounds, visibility and clipping, as Electron's <c>&lt;webview&gt;</c> sits in its host page (here a native view
    /// placed over the element, drift V20). The view joins <see cref="BaseWindow.ContentView"/> if it is not there yet, and
    /// stays hidden until the element is seen. Riftway's own; Electron has no such API.</summary>
    /// <param name="view">The view to place; give it its own partition and no preload to isolate its page from the app.</param>
    /// <param name="name">The element's <c>riftway-view</c> value.</param>
    /// <returns>The attachment; dispose it to stop following the element.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">The window has closed, or <paramref name="view"/> already has a live
    /// attachment (to this window or another): dispose that one first.</exception>
    public ViewAttachment AttachViewToElement(WebContentsView view, string name)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentException.ThrowIfNullOrEmpty(name);
        return CefThread.InvokeOnUi(() =>
        {
            if (IsDestroyed) throw new InvalidOperationException("The window has closed.");
            return new ViewAttachment(this, view, name);
        });
    }
}
