namespace Riftway;

/// <summary>What a change of the <c>riftway-view-freeze-when</c> selector asks of the view.</summary>
internal enum FreezeStep
{
    None,
    Freeze,
    Thaw,
}

/// <summary>Whether a view is frozen and whose freeze it is: the selector's thaws when the selector stops matching, the app's
/// never does. Written on the UI thread; <see cref="IsFrozen"/> may be read from any thread.</summary>
internal sealed class FreezeOwnership
{
    private volatile bool _frozen;
    private bool _automatic;

    internal bool IsFrozen => _frozen;

    /// <summary>Starts a freeze, or takes over the running one when the app asks (an explicit freeze is the app's from then on).
    /// Returns whether a new freeze started.</summary>
    internal bool Begin(bool automatic)
    {
        if (_frozen)
        {
            if (!automatic) _automatic = false;
            return false;
        }
        _frozen = true;
        _automatic = automatic;
        return true;
    }

    /// <summary>Ends the freeze, whoever owned it. Returns whether there was one.</summary>
    internal bool End()
    {
        var was = _frozen;
        _frozen = false;
        _automatic = false;
        return was;
    }

    /// <summary>The step the selector's new state calls for.</summary>
    internal FreezeStep OnSelector(bool requested)
    {
        if (requested) return _frozen ? FreezeStep.None : FreezeStep.Freeze;
        return _automatic ? FreezeStep.Thaw : FreezeStep.None;
    }
}
