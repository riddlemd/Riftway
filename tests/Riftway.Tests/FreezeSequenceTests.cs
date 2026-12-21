namespace Riftway.Tests;

/// <summary>The freeze orchestration of a view attachment (capture, deliver, hide) with fakes: it must complete however the
/// host page, the capture or the delivery ends, and must not touch a view that was thawed or disposed meanwhile.</summary>
public sealed class FreezeSequenceTests
{
    private sealed class Fakes
    {
        internal readonly TaskCompletionSource<string?> Capture = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Delivery = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly CancellationTokenSource HostDestroyed = new();
        internal readonly List<string> Delivered = [];
        internal int Hides;
        internal bool Current = true;
        // One release per action the sequence posted to the UI thread, after it ran: a deterministic "the continuation is done".
        private readonly SemaphoreSlim _posted = new(0);

        internal FreezeSequence Sequence(Func<Task<string?>>? capture = null) => new("test", capture ?? (() => Capture.Task),
            url =>
            {
                Delivered.Add(url);
                return Delivery.Task;
            }, () => Hides++, () => Current, action =>
            {
                action();
                _posted.Release();
            }, HostDestroyed.Token);

        internal async Task NextPostAsync()
        {
            if (!await _posted.WaitAsync(TimeSpan.FromSeconds(5))) throw new TimeoutException("The sequence posted nothing to the UI thread within 5 s.");
        }
    }

    private static async Task<bool> CompletesAsync(Task task) => await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(2))) == task;

    [Fact]
    public async Task Given_ADeliveryThatNeverReplies_When_TheHostIsDestroyed_Then_TheFreezeCompletesAndTheViewIsHidden()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence();
        sequence.Start();
        fakes.Capture.SetResult("data:image/png;base64,AA==");

        // When
        fakes.HostDestroyed.Cancel();

        // Then
        Assert.True(await CompletesAsync(sequence.Completion));
        Assert.Equal(1, fakes.Hides);
    }

    [Fact]
    public async Task Given_ACaptureThatNeverFinishes_When_TheHostIsDestroyed_Then_TheFreezeCompletesAndTheViewIsHidden()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence();
        sequence.Start();

        // When
        fakes.HostDestroyed.Cancel();

        // Then
        Assert.True(await CompletesAsync(sequence.Completion));
        Assert.Equal(1, fakes.Hides);
    }

    [Fact]
    public async Task Given_ACaptureThatNeverFinishes_When_TheAttachmentIsDisposed_Then_TheFreezeCompletes()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence();
        sequence.Start();
        fakes.Current = false;

        // When
        sequence.Abandon();

        // Then
        Assert.True(await CompletesAsync(sequence.Completion));
    }

    [Fact]
    public async Task Given_ADisposedAttachment_When_TheCaptureFinishesLate_Then_TheViewIsNotHiddenOrShownAgainAndNothingIsDelivered()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence();
        sequence.Start();
        fakes.Current = false;
        sequence.Abandon();

        // When
        fakes.Capture.SetResult("data:image/png;base64,AA==");
        await fakes.NextPostAsync();

        // Then
        Assert.Equal(0, fakes.Hides);
        Assert.Empty(fakes.Delivered);
    }

    [Fact]
    public async Task Given_ADisposedAttachment_When_TheDeliveryRepliesLate_Then_TheViewIsNotHiddenAgain()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence();
        sequence.Start();
        fakes.Capture.SetResult("data:image/png;base64,AA==");
        await fakes.NextPostAsync();
        Assert.Single(fakes.Delivered);
        fakes.Current = false;
        sequence.Abandon();

        // When
        fakes.Delivery.SetResult();
        await fakes.NextPostAsync();

        // Then
        Assert.Equal(0, fakes.Hides);
    }

    [Fact]
    public async Task Given_ACaptureThatFaults_When_Frozen_Then_TheFreezeCompletesWithoutAPictureAndTheViewIsHidden()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence(() => Task.FromException<string?>(new InvalidOperationException("no capture")));

        // When
        sequence.Start();

        // Then
        Assert.True(await CompletesAsync(sequence.Completion));
        Assert.Equal(1, fakes.Hides);
        Assert.Empty(fakes.Delivered);
    }

    [Fact]
    public async Task Given_ACaptureThatFaultsAfterwards_When_TheTaskIsCollected_Then_NoUnobservedExceptionIsRaised()
    {
        // Given
        var unobserved = new List<Exception>();
        // The event is process-wide: other tests' dropped tasks raise it too, so only this test's fault counts.
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.Flatten().InnerExceptions.Any(inner => inner.Message == "no capture")) lock (unobserved) unobserved.Add(e.Exception);
        }
        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            var fakes = new Fakes();
            var failing = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sequence = fakes.Sequence(() => failing.Task);
            sequence.Start();
            failing.SetException(new InvalidOperationException("no capture"));
            Assert.True(await CompletesAsync(sequence.Completion));
            failing = null!;

            // When
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(20);
            }

            // Then
            Assert.Empty(unobserved);
        }
        finally { TaskScheduler.UnobservedTaskException -= OnUnobserved; }
    }

    [Fact]
    public async Task Given_ACaptureInFlight_When_TheViewIsUnfrozen_Then_TheLatePictureIsNotDelivered()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence();
        sequence.Start();
        fakes.Current = false;

        // When
        fakes.Capture.SetResult("data:image/png;base64,AA==");

        // Then
        Assert.True(await CompletesAsync(sequence.Completion));
        Assert.Empty(fakes.Delivered);
        Assert.Equal(0, fakes.Hides);
    }

    [Fact]
    public async Task Given_ACaptureAndADelivery_When_BothComplete_Then_ThePictureIsDeliveredBeforeTheViewHides()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence();
        sequence.Start();

        // When
        fakes.Capture.SetResult("data:image/png;base64,AA==");
        await fakes.NextPostAsync();
        var hiddenBeforeReply = fakes.Hides;
        fakes.Delivery.SetResult();

        // Then
        Assert.True(await CompletesAsync(sequence.Completion));
        Assert.Equal(["data:image/png;base64,AA=="], fakes.Delivered);
        Assert.Equal(0, hiddenBeforeReply);
        Assert.Equal(1, fakes.Hides);
    }

    [Fact]
    public async Task Given_ADeliveryThatFaults_When_Frozen_Then_TheViewIsHiddenAndTheFreezeCompletes()
    {
        // Given
        var fakes = new Fakes();
        var sequence = fakes.Sequence();
        sequence.Start();
        fakes.Capture.SetResult("data:image/png;base64,AA==");

        // When
        fakes.Delivery.SetException(new InvalidOperationException("no page"));

        // Then
        Assert.True(await CompletesAsync(sequence.Completion));
        Assert.Equal(1, fakes.Hides);
    }
}
