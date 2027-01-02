namespace Riftway.Tests;

public sealed class NormalBoundsTrackerTests
{
    private static readonly TimeSpan s_settle = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_hold = TimeSpan.FromSeconds(2);
    private static readonly Rectangle s_placed = new(120, 140, 1111, 777);
    private static readonly Rectangle s_midway = new(60, 80, 1300, 850);
    private static readonly Rectangle s_nearlyFull = new(3, 36, 1461, 919);

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    private static NormalBoundsTracker Tracker()
    {
        var tracker = new NormalBoundsTracker(s_settle, s_hold);
        tracker.Set(s_placed);
        return tracker;
    }

    [Fact]
    public void Given_ResizesThatEndInANonNormalState_When_TheStateIsSeen_Then_TheBoundsFromBeforeThemAreKept()
    {
        // Given
        var tracker = Tracker();
        tracker.Changed(s_midway, normal: true, Ms(10_000));
        tracker.Changed(s_nearlyFull, normal: true, Ms(10_150));

        // When
        tracker.Changed(new Rectangle(0, 34, 1470, 922), normal: false, Ms(10_200));

        // Then
        Assert.Equal(s_placed, tracker.Value);
    }

    [Fact]
    public void Given_ResizesThatEndInANonNormalState_When_TimePasses_Then_TheFramesOnTheWayNeverBecomeTheBounds()
    {
        // Given
        var tracker = Tracker();
        tracker.Changed(s_nearlyFull, normal: true, Ms(10_000));
        tracker.Changed(new Rectangle(0, 34, 1470, 922), normal: false, Ms(10_050));

        // When
        tracker.Tick(normal: false, Ms(20_000));

        // Then
        Assert.Equal(s_placed, tracker.Value);
    }

    [Fact]
    public void Given_ResizesThatEndedInANonNormalState_When_TheWindowIsNormalAgain_Then_TheFramesOnTheWayStayForgotten()
    {
        // Given
        var tracker = Tracker();
        tracker.Changed(s_nearlyFull, normal: true, Ms(10_000));
        tracker.Changed(new Rectangle(0, 34, 1470, 922), normal: false, Ms(10_050));

        // When
        tracker.Tick(normal: true, Ms(20_000));

        // Then
        Assert.Equal(s_placed, tracker.Value);
    }

    [Fact]
    public void Given_AResizeWhileNormal_When_ItHasSettled_Then_ItBecomesTheBounds()
    {
        // Given
        var tracker = Tracker();
        tracker.Changed(s_midway, normal: true, Ms(10_000));

        // When
        tracker.Tick(normal: true, Ms(10_500));

        // Then
        Assert.Equal(s_midway, tracker.Value);
    }

    [Fact]
    public void Given_AResizeWhileNormal_When_ItHasNotSettled_Then_TheBoundsAreStillTheEarlierOnes()
    {
        // Given
        var tracker = Tracker();
        tracker.Changed(s_midway, normal: true, Ms(10_000));

        // When
        tracker.Tick(normal: true, Ms(10_499));

        // Then
        Assert.Equal(s_placed, tracker.Value);
    }

    [Fact]
    public void Given_ASettledResize_When_TheNextResizeArrivesWithNoTickBetween_Then_TheSettledOneIsKept()
    {
        // Given
        var tracker = Tracker();
        tracker.Changed(s_midway, normal: true, Ms(10_000));

        // When
        tracker.Changed(s_nearlyFull, normal: true, Ms(11_000));
        tracker.Changed(new Rectangle(0, 34, 1470, 922), normal: false, Ms(11_050));

        // Then
        Assert.Equal(s_midway, tracker.Value);
    }

    [Fact]
    public void Given_ResizesCloserTogetherThanTheSettleTime_When_TheyGoOn_Then_NoneOfThemBecomesTheBounds()
    {
        // Given
        var tracker = Tracker();

        // When
        for (var at = 10_000; at < 12_000; at += 400) tracker.Changed(s_midway, normal: true, Ms(at));

        // Then
        Assert.Equal(s_placed, tracker.Value);
    }

    [Fact]
    public void Given_BoundsHeldBeforeAMaximize_When_FramesOnTheWayArriveFurtherApartThanTheSettleTime_Then_TheHeldBoundsStay()
    {
        // Given
        var tracker = Tracker();
        tracker.Hold(s_midway, Ms(10_000));

        // When
        tracker.Changed(s_nearlyFull, normal: true, Ms(10_100));
        tracker.Tick(normal: true, Ms(10_900));
        tracker.Changed(new Rectangle(0, 34, 1470, 922), normal: false, Ms(11_000));

        // Then
        Assert.Equal(s_midway, tracker.Value);
    }

    [Fact]
    public void Given_AHoldWhoseMaximizeNeverHappens_When_TheHoldRunsOut_Then_LaterResizesAreFollowedAgain()
    {
        // Given
        var tracker = Tracker();
        tracker.Hold(s_placed, Ms(10_000));

        // When
        tracker.Changed(s_midway, normal: true, Ms(12_000));
        tracker.Tick(normal: true, Ms(12_500));

        // Then
        Assert.Equal(s_midway, tracker.Value);
    }

    [Fact]
    public void Given_AHoldThatEndedInAMaximize_When_TheWindowIsNormalAgainAndResized_Then_TheResizeIsFollowed()
    {
        // Given
        var tracker = Tracker();
        tracker.Hold(s_placed, Ms(10_000));
        tracker.Changed(new Rectangle(0, 34, 1470, 922), normal: false, Ms(10_200));

        // When
        tracker.Changed(s_midway, normal: true, Ms(10_400));
        tracker.Tick(normal: true, Ms(10_900));

        // Then
        Assert.Equal(s_midway, tracker.Value);
    }

    [Fact]
    public void Given_ATrackerThatFollowsAtOnce_When_BoundsChangeWhileNormal_Then_TheyAreTheBounds()
    {
        // Given
        var tracker = new NormalBoundsTracker(TimeSpan.Zero, TimeSpan.Zero);
        tracker.Set(s_placed);

        // When
        tracker.Changed(s_midway, normal: true, Ms(10_000));

        // Then
        Assert.Equal(s_midway, tracker.Value);
    }
}
