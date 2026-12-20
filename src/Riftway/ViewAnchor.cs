using System.Drawing;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Riftway;

/// <summary>One <c>[riftway-view]</c> element as the host page's preload measured it, in CSS pixels of the page's
/// viewport: its border box, the client box of each ancestor that clips it, and the viewport's size.</summary>
internal sealed record AnchorReport(RectangleF Rect, IReadOnlyList<RectangleF> Clips, SizeF Viewport, bool Shown, bool FreezeRequested);

/// <summary>What one report changed for an anchored view.</summary>
[Flags]
internal enum AnchorChange
{
    None = 0,
    Attached = 1,
    Removed = 2,
    Bounds = 4,
    Visibility = 8,
    Freeze = 16,
}

/// <summary>Geometry of an anchored view: from the preload's report to the view's bounds in DIPs.</summary>
internal static class AnchorGeometry
{
    /// <summary>Clips kept per anchor, nearest ancestor first; the preload sends no more.</summary>
    internal const int MaxClips = 32;

    /// <summary>Largest coordinate or size taken as real; anything beyond is a broken or hostile page.</summary>
    internal const double MaxCoordinate = 1e7;

    private static readonly AnchorReport s_notVisible = new(RectangleF.Empty, [], SizeF.Empty, false, false);

    /// <summary>The preload's <c>anchors</c> message: <c>{ name: { r: [x, y, w, h], c: [[x, y, w, h]...], vp: [w, h], v, f } }</c>.
    /// Clips beyond <see cref="MaxClips"/> are ignored; an anchor with a missing, non-finite or absurd number is not visible.</summary>
    /// <exception cref="InvalidOperationException"><paramref name="state"/> is not an object.</exception>
    internal static Dictionary<string, AnchorReport> Parse(JsonElement state)
    {
        var anchors = new Dictionary<string, AnchorReport>(StringComparer.Ordinal);
        foreach (var anchor in state.EnumerateObject()) anchors[anchor.Name] = ParseAnchor(anchor.Value) ?? s_notVisible;
        return anchors;
    }

    private static AnchorReport? ParseAnchor(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        if (!value.TryGetProperty("r", out var r) || !TryRect(r, out var rect)) return null;
        if (!value.TryGetProperty("vp", out var vp) || !TryNumbers(vp, 2, out var size)) return null;
        List<RectangleF> clips = [];
        if (value.TryGetProperty("c", out var c))
        {
            if (c.ValueKind != JsonValueKind.Array) return null;
            foreach (var clip in c.EnumerateArray())
            {
                if (clips.Count == MaxClips) break;
                if (!TryRect(clip, out var clipRect)) return null;
                clips.Add(clipRect);
            }
        }
        if (!value.TryGetProperty("v", out var v) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
        var freeze = value.TryGetProperty("f", out var f) && f.ValueKind == JsonValueKind.True;
        return new AnchorReport(rect, clips, new SizeF((float)size[0], (float)size[1]), v.GetBoolean(), freeze);
    }

    private static bool TryRect(JsonElement box, out RectangleF rect)
    {
        rect = default;
        if (!TryNumbers(box, 4, out var n)) return false;
        rect = new RectangleF((float)n[0], (float)n[1], (float)n[2], (float)n[3]);
        return true;
    }

    private static bool TryNumbers(JsonElement array, int count, out double[] numbers)
    {
        numbers = new double[count];
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() != count) return false;
        var i = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetDouble(out var d) || !double.IsFinite(d) || Math.Abs(d) > MaxCoordinate) return false;
            numbers[i++] = d;
        }
        return true;
    }

    /// <summary>The part of the element neither a clipping ancestor nor the viewport cuts off; empty when none is left.</summary>
    internal static RectangleF VisibleRect(AnchorReport report)
    {
        var visible = RectangleF.Intersect(report.Rect, new RectangleF(PointF.Empty, report.Viewport));
        foreach (var clip in report.Clips) visible = RectangleF.Intersect(visible, clip);
        return visible;
    }

    /// <summary>CSS pixels of a page at <paramref name="zoomFactor"/> to DIPs of its view.</summary>
    internal static Rectangle ToDips(RectangleF css, double zoomFactor)
    {
        // Edges rounded on their own, so neighbouring elements share an edge instead of leaving a 1px gap.
        int Dip(float value) => (int)Math.Round(value * zoomFactor, MidpointRounding.AwayFromZero);
        var (left, top) = (Dip(css.Left), Dip(css.Top));
        return new Rectangle(left, top, Dip(css.Right) - left, Dip(css.Bottom) - top);
    }
}

/// <summary>An anchored view's last placement, and what each new report changes about it.</summary>
internal sealed class AnchorTracker
{
    /// <summary>Whether the element is in the document.</summary>
    internal bool Present { get; private set; }

    /// <summary>The view's bounds in DIPs, kept while the element is hidden.</summary>
    internal Rectangle Bounds { get; private set; }

    /// <summary>Whether any of the element is on screen.</summary>
    internal bool Visible { get; private set; }

    /// <summary>Whether the element's <c>riftway-view-freeze-when</c> selector matches.</summary>
    internal bool FreezeRequested { get; private set; }

    /// <summary>The host page's document went away or its renderer died: the element is gone until a report brings it back.</summary>
    internal AnchorChange Reset()
    {
        var change = AnchorChange.None;
        if (Present)
        {
            Present = false;
            change |= AnchorChange.Removed;
        }
        if (Visible)
        {
            Visible = false;
            change |= AnchorChange.Visibility;
        }
        FreezeRequested = false;
        return change;
    }

    /// <summary>Takes the element's new report (null: not in the document) at the page's zoom factor.</summary>
    internal AnchorChange Update(AnchorReport? report, double zoomFactor)
    {
        var change = AnchorChange.None;
        if (report is null)
        {
            if (!Present) return change;
            Present = false;
            change |= AnchorChange.Removed;
            if (Visible) change |= AnchorChange.Visibility;
            Visible = false;
            return change;
        }
        if (!Present) change |= AnchorChange.Attached;
        Present = true;
        var bounds = AnchorGeometry.ToDips(AnchorGeometry.VisibleRect(report), zoomFactor);
        var visible = report.Shown && bounds.Width > 0 && bounds.Height > 0;
        // A hidden element keeps the view where it was: there is no meaningful rect to move it to.
        if (visible && bounds != Bounds)
        {
            Bounds = bounds;
            change |= AnchorChange.Bounds;
        }
        if (visible != Visible)
        {
            Visible = visible;
            change |= AnchorChange.Visibility;
        }
        if (report.FreezeRequested != FreezeRequested)
        {
            FreezeRequested = report.FreezeRequested;
            change |= AnchorChange.Freeze;
        }
        return change;
    }
}

/// <summary>Undo steps of a setup that can fail half way, or of a later teardown: run in reverse, each once; a step that throws
/// does not keep the others from running.</summary>
internal sealed class UndoSteps
{
    private readonly Stack<Action> _steps = new();

    internal void Add(Action undo) => _steps.Push(undo);

    internal void Run()
    {
        while (_steps.TryPop(out var step))
        {
            try { step(); }
            catch (Exception e) { Console.Error.WriteLine($"[Riftway] A view attachment cleanup step failed: {e.Message}"); }
        }
    }
}

/// <summary>The views with a live <see cref="ViewAttachment"/>: a view follows one element at a time.</summary>
internal sealed class ViewClaims
{
    private readonly ConditionalWeakTable<object, object> _claimed = new();

    /// <exception cref="InvalidOperationException">The view already has a live attachment.</exception>
    internal void Claim(object view)
    {
        if (!_claimed.TryAdd(view, view)) throw new InvalidOperationException("The view already follows an element: dispose its ViewAttachment first.");
    }

    internal void Release(object view) => _claimed.Remove(view);
}

/// <summary>Callbacks waiting for a DevTools reply that may never come (the page closes or detaches first): each runs once,
/// on its reply or when the page goes.</summary>
internal sealed class PendingReplies
{
    private readonly List<Action> _pending = [];

    /// <summary>Tracks <paramref name="callback"/>; the returned action runs it once, and stops tracking it.</summary>
    internal Action Add(Action callback)
    {
        Action? once = null;
        var ran = false;
        once = () =>
        {
            if (ran) return;
            ran = true;
            _pending.Remove(once!);
            callback();
        };
        _pending.Add(once);
        return once;
    }

    /// <summary>Runs every callback still waiting; one that throws does not keep the others from running.</summary>
    internal void CompleteAll()
    {
        foreach (var pending in _pending.ToArray())
        {
            try { pending(); }
            catch (Exception e) { Console.Error.WriteLine($"[Riftway] A pending view anchor reply failed: {e}"); }
        }
    }

    internal int Count => _pending.Count;
}
