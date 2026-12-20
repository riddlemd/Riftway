namespace Riftway;

/// <summary>The steps of one <see cref="ViewAttachment.FreezeAsync"/>, free of the browser so a test can drive them: capture
/// the guest's page, deliver the picture to the host page, then hide the view. <see cref="Completion"/> always completes.</summary>
internal sealed class FreezeSequence
{
    private readonly string _name;
    private readonly Func<Task<string?>> _capture;
    private readonly Func<string, Task> _deliver;
    private readonly Action _hide;
    private readonly Func<bool> _isCurrent;
    private readonly Action<Action> _runOnUi;
    private readonly CancellationToken _hostDestroyed;
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="name">The attachment's name, for the log.</param>
    /// <param name="capture">The picture as a data URL, or null if the page cannot be captured.</param>
    /// <param name="deliver">Draws the picture in the host page; completes once it is drawn.</param>
    /// <param name="hide">Hides the view; runs on the UI thread, and only while <paramref name="isCurrent"/> holds.</param>
    /// <param name="isCurrent">Whether this freeze is still wanted: not thawed, replaced or disposed. UI thread.</param>
    /// <param name="runOnUi">Runs an action on the UI thread.</param>
    /// <param name="hostDestroyed">Cancelled when the host page is gone, which no reply can come from.</param>
    internal FreezeSequence(string name, Func<Task<string?>> capture, Func<string, Task> deliver, Action hide, Func<bool> isCurrent,
        Action<Action> runOnUi, CancellationToken hostDestroyed)
    {
        _name = name;
        _capture = capture;
        _deliver = deliver;
        _hide = hide;
        _isCurrent = isCurrent;
        _runOnUi = runOnUi;
        _hostDestroyed = hostDestroyed;
    }

    /// <summary>Completes when the view is hidden, or the freeze no longer matters.</summary>
    internal Task Completion => _done.Task;

    /// <summary>Starts the sequence; call on the UI thread.</summary>
    internal void Start()
    {
        // The host closing while the picture is on its way must not leave the caller waiting.
        var closed = _hostDestroyed.Register(() => Post(HideIfCurrent));
        _ = _done.Task.ContinueWith(_ => closed.Dispose(), TaskScheduler.Default);
        Task<string?> capture;
        try { capture = _capture(); }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Riftway] Capturing view '{_name}' failed: {e.Message}");
            Proceed(null);
            return;
        }
        capture.ContinueWith(task =>
        {
            var url = task.IsCompletedSuccessfully ? task.Result : null;
            // Observed, so a failed capture is not an unobserved task exception.
            _ = task.Exception;
            Post(() => Proceed(url));
        }, TaskScheduler.Default);
    }

    /// <summary>Completes the freeze without touching the view: the caller thawed, replaced or disposed it.</summary>
    internal void Abandon() => _done.TrySetResult();

    // The UI thread, with the capture's result.
    private void Proceed(string? url)
    {
        try
        {
            if (!_isCurrent())
            {
                Abandon();
                return;
            }
            if (url is null)
            {
                HideIfCurrent();
                return;
            }
            // The picture first, then the view hides over it, so the area never shows empty.
            _deliver(url).ContinueWith(task =>
            {
                _ = task.Exception;
                Post(HideIfCurrent);
            }, TaskScheduler.Default);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Riftway] Freezing view '{_name}' failed: {e}");
            HideIfCurrent();
        }
    }

    // The UI thread: a late continuation of a freeze that was thawed meanwhile must not hide the view again.
    private void HideIfCurrent()
    {
        try { if (_isCurrent()) _hide(); }
        catch (Exception e) { Console.Error.WriteLine($"[Riftway] Hiding view '{_name}' failed: {e}"); }
        finally { _done.TrySetResult(); }
    }

    private void Post(Action action)
    {
        try { _runOnUi(action); }
        catch (Exception) { _done.TrySetResult(); }
    }
}
