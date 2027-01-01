namespace Riftway;

/// <summary>The bounds a window has while it is neither maximized, minimized nor full screen, kept for
/// <c>getNormalBounds()</c> where the platform has no record of its own.</summary>
/// <remarks>macOS animates into a zoom through frames that still count as normal, so a resize becomes the normal
/// bounds only once it has stood for the settle time, and the frames of a run that ends in another state never do.
/// Electron records the frame in <c>NativeWindowMac::Maximize</c> and from its window delegate instead.</remarks>
internal sealed class NormalBoundsTracker(TimeSpan settle, TimeSpan hold)
{
    private Rectangle _value;
    private Rectangle? _pending;
    private TimeSpan _pendingAt;
    private TimeSpan? _heldUntil;

    /// <summary>The normal bounds as last settled.</summary>
    internal Rectangle Value => _value;

    /// <summary>Takes the bounds as they are, dropping any resize still waiting to settle.</summary>
    internal void Set(Rectangle bounds)
    {
        _value = bounds;
        _pending = null;
    }

    /// <summary>Takes the bounds ahead of a state change the app asked for, and ignores the resizes on the way to it
    /// until the window leaves the normal state or the hold runs out.</summary>
    internal void Hold(Rectangle bounds, TimeSpan now)
    {
        Set(bounds);
        _heldUntil = now + hold;
    }

    /// <summary>The window's bounds changed.</summary>
    internal void Changed(Rectangle bounds, bool normal, TimeSpan now)
    {
        Tick(normal, now);
        if (!normal || _heldUntil is not null) return;
        if (settle <= TimeSpan.Zero)
        {
            _value = bounds;
            return;
        }
        _pending = bounds;
        _pendingAt = now;
    }

    /// <summary>Time passed: a resize that has stood long enough becomes the bounds, and one that led out of the
    /// normal state is dropped.</summary>
    internal void Tick(bool normal, TimeSpan now)
    {
        if (!normal)
        {
            _pending = null;
            _heldUntil = null;
            return;
        }
        if (_heldUntil is { } until && now >= until) _heldUntil = null;
        if (_pending is { } pending && now - _pendingAt >= settle)
        {
            _value = pending;
            _pending = null;
        }
    }
}
