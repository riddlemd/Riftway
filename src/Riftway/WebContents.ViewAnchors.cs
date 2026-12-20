using System.Text.Json;
using System.Text.Json.Nodes;

namespace Riftway;

// The host side of view anchors (ViewAttachment): the page's preload measures [riftway-view] elements and reports them here.
public sealed unsafe partial class WebContents
{
    private static readonly string s_viewAnchorScript = ReadResource("Riftway.Ipc.view-anchor.js");

    // The element names attachments follow in this page, with the number of attachments each; the preload measures only
    // these, and only while there are any. UI thread.
    private readonly Dictionary<string, int> _viewAnchorNames = new(StringComparer.Ordinal);

    // Deliveries whose reply is pending; completed when the page goes, so nothing waits on a reply that cannot come. UI thread.
    private readonly PendingReplies _viewAnchorDeliveries = new();

    /// <summary>UI thread: the page's preload reported its attached elements (the whole state, on any change), parsed once.</summary>
    internal event Action<IReadOnlyDictionary<string, AnchorReport>>? ViewAnchorsReported;

    /// <summary>UI thread: the page's document was replaced or its renderer died, so every reported element is gone.</summary>
    internal event Action? ViewAnchorsLost;

    /// <summary>Reports received from the page's preload; the checks count it to see the preload go idle.</summary>
    internal int ViewAnchorReportCount { get; private set; }

    /// <summary>UI thread: an attachment starts following <paramref name="name"/>; the preload reports its current state.</summary>
    internal void EnableViewAnchors(string name)
    {
        _viewAnchorNames[name] = _viewAnchorNames.GetValueOrDefault(name) + 1;
        SendViewAnchorNames();
    }

    /// <summary>UI thread: an attachment stopped following <paramref name="name"/>; the preload goes idle with the last one.</summary>
    internal void DisableViewAnchors(string name)
    {
        if (_viewAnchorNames.GetValueOrDefault(name) <= 1) _viewAnchorNames.Remove(name);
        else _viewAnchorNames[name]--;
        SendViewAnchorNames();
    }

    private void SendViewAnchorNames()
    {
        if (_isolatedContext is { } context) DeliverViewAnchors(context, ViewAnchorsMessage(), null);
    }

    private string ViewAnchorsMessage() => _viewAnchorNames.Count == 0
        ? """{"t":"off"}"""
        : new JsonObject { ["t"] = "on", ["names"] = new JsonArray([.. _viewAnchorNames.Keys.Select(n => (JsonNode?)JsonValue.Create(n))]) }.ToJsonString();

    // UI thread: a new document's preload starts idle.
    private void OnViewAnchorContext(int context)
    {
        if (_viewAnchorNames.Count > 0) DeliverViewAnchors(context, ViewAnchorsMessage(), null);
    }

    /// <summary>UI thread: sends <paramref name="message"/> to the main frame's view-anchor script; <paramref name="delivered"/>
    /// runs once it has run there (and what it returned has settled), or when the page goes or has no document.</summary>
    internal void DeliverViewAnchors(JsonObject message, Action? delivered)
    {
        if (_isolatedContext is { } context && _browser is not null) DeliverViewAnchors(context, message.ToJsonString(), delivered);
        else delivered?.Invoke();
    }

    private void DeliverViewAnchors(int context, string message, Action? delivered)
    {
        var reply = delivered is null ? null : _viewAnchorDeliveries.Add(delivered);
        _devTools.Send("Runtime.evaluate", w =>
        {
            w.WriteString("expression", $"__riftwayViewAnchors({message})");
            w.WriteNumber("contextId", context);
            w.WriteBoolean("awaitPromise", true);
        }, reply is null ? null : (_, _) => reply());
    }

    // UI thread: deliveries still waiting for a reply never get one.
    private void CompleteViewAnchorDeliveries() => _viewAnchorDeliveries.CompleteAll();

    // Only the context holding the anchors' script takes the anchors with it; any other context going (a frame's, a worker's) does not.
    internal static bool IsViewAnchorContext(int destroyedContext, int? anchorContext) => anchorContext == destroyedContext;

    // UI thread: the document or the renderer behind the page's anchors is gone.
    private void OnViewAnchorsLost()
    {
        CompleteViewAnchorDeliveries();
        foreach (var handler in (ViewAnchorsLost?.GetInvocationList() ?? []).Cast<Action>()) RunViewAnchorHandler(() => handler());
    }

    private void OnViewAnchorsReported(JsonElement state)
    {
        ViewAnchorReportCount++;
        Dictionary<string, AnchorReport> anchors;
        try { anchors = AnchorGeometry.Parse(state); }
        catch (InvalidOperationException) { return; }
        // One attachment's failure must not keep the others from their update.
        foreach (var handler in (ViewAnchorsReported?.GetInvocationList() ?? []).Cast<Action<IReadOnlyDictionary<string, AnchorReport>>>())
            RunViewAnchorHandler(() => handler(anchors));
    }

    private static void RunViewAnchorHandler(Action handler)
    {
        try { handler(); }
        catch (Exception e) { Console.Error.WriteLine($"[Riftway] A view anchor handler failed: {e}"); }
    }
}
