using System.Drawing;
using System.Text.Json;

namespace Riftway.Tests;

/// <summary>The main-process half of a view anchored to a host page element: reading the preload's report, clipping the
/// element's rect, converting it to DIPs, and deciding what changed.</summary>
public sealed class ViewAnchorTests
{
    private static AnchorReport Report(float x, float y, float w, float h, RectangleF[]? clips = null, bool shown = true, bool freeze = false,
        float viewportWidth = 800, float viewportHeight = 600)
        => new(new RectangleF(x, y, w, h), clips ?? [], new SizeF(viewportWidth, viewportHeight), shown, freeze);

    [Fact]
    public void Given_NoClippingAncestor_When_TheElementIsInsideTheViewport_Then_TheVisibleRectIsTheElementRect()
    {
        // Given
        var report = Report(10, 20, 300, 200);

        // When
        var visible = AnchorGeometry.VisibleRect(report);

        // Then
        Assert.Equal(new RectangleF(10, 20, 300, 200), visible);
    }

    [Fact]
    public void Given_AClippingContainer_When_TheElementOverflowsIt_Then_TheVisibleRectIsTheirIntersection()
    {
        // Given
        var report = Report(10, -50, 300, 200, [new RectangleF(0, 0, 200, 100)]);

        // When
        var visible = AnchorGeometry.VisibleRect(report);

        // Then
        Assert.Equal(new RectangleF(10, 0, 190, 100), visible);
    }

    [Fact]
    public void Given_NestedClippingContainers_When_Measured_Then_EveryClipApplies()
    {
        // Given
        var report = Report(0, 0, 400, 400, [new RectangleF(50, 0, 400, 400), new RectangleF(0, 30, 400, 100)]);

        // When
        var visible = AnchorGeometry.VisibleRect(report);

        // Then
        Assert.Equal(new RectangleF(50, 30, 350, 100), visible);
    }

    [Fact]
    public void Given_AnElementPastTheViewportsEdge_When_Measured_Then_TheViewportCutsIt()
    {
        // Given
        var report = Report(700, 500, 300, 300, viewportWidth: 800, viewportHeight: 600);

        // When
        var visible = AnchorGeometry.VisibleRect(report);

        // Then
        Assert.Equal(new RectangleF(700, 500, 100, 100), visible);
    }

    [Fact]
    public void Given_AnElementScrolledOutOfItsContainer_When_Measured_Then_NothingIsVisible()
    {
        // Given
        var report = Report(0, 150, 100, 100, [new RectangleF(0, 0, 100, 100)]);

        // When
        var visible = AnchorGeometry.VisibleRect(report);

        // Then
        Assert.True(visible.Width <= 0 || visible.Height <= 0, visible.ToString());
    }

    [Theory]
    [InlineData(10, 20, 300, 200, 1, 10, 20, 300, 200)]
    [InlineData(10, 20, 300, 200, 1.5, 15, 30, 450, 300)]
    [InlineData(10.4, 0, 10.4, 5, 1, 10, 0, 11, 5)]
    [InlineData(0.6, 0.6, 9.8, 9.8, 1, 1, 1, 9, 9)]
    public void Given_ACssRect_When_ConvertedAtAZoomFactor_Then_EachEdgeIsScaledAndRounded(
        float x, float y, float w, float h, double zoom, int dipX, int dipY, int dipW, int dipH)
    {
        // Given
        var css = new RectangleF(x, y, w, h);

        // When
        var dips = AnchorGeometry.ToDips(css, zoom);

        // Then
        Assert.Equal(new Rectangle(dipX, dipY, dipW, dipH), dips);
    }

    [Fact]
    public void Given_AShownAnchorWithClips_When_Parsed_Then_RectClipsViewportAndFlagsAreRead()
    {
        // Given
        using var json = JsonDocument.Parse("""{"preview":{"r":[1.5,2,30,40],"c":[[0,0,20,20],[5,5,10,10]],"vp":[800,600],"v":true,"f":false}}""");

        // When
        var anchors = AnchorGeometry.Parse(json.RootElement);

        // Then
        var preview = Assert.Single(anchors).Value;
        Assert.Equal("preview", anchors.Keys.Single());
        Assert.Equal(new RectangleF(1.5f, 2, 30, 40), preview.Rect);
        Assert.Equal([new RectangleF(0, 0, 20, 20), new RectangleF(5, 5, 10, 10)], preview.Clips);
        Assert.Equal(new SizeF(800, 600), preview.Viewport);
        Assert.True(preview.Shown);
        Assert.False(preview.FreezeRequested);
    }

    [Fact]
    public void Given_AHiddenAnchorWithoutClipsWhoseFreezeSelectorMatches_When_Parsed_Then_ItIsNotShownHasNoClipsAndAsksToFreeze()
    {
        // Given
        using var json = JsonDocument.Parse("""{"a":{"r":[0,0,0,0],"vp":[800,600],"v":false,"f":true}}""");

        // When
        var anchor = AnchorGeometry.Parse(json.RootElement)["a"];

        // Then
        Assert.False(anchor.Shown);
        Assert.True(anchor.FreezeRequested);
        Assert.Empty(anchor.Clips);
    }

    [Fact]
    public void Given_AnEmptyState_When_Parsed_Then_ThereAreNoAnchors()
    {
        // Given
        using var json = JsonDocument.Parse("{}");

        // When
        var anchors = AnchorGeometry.Parse(json.RootElement);

        // Then
        Assert.Empty(anchors);
    }

    [Fact]
    public void Given_NoAnchorYet_When_TheFirstReportArrives_Then_ItIsAttachedPlacedAndShown()
    {
        // Given
        var tracker = new AnchorTracker();

        // When
        var change = tracker.Update(Report(10, 20, 300, 200), 1);

        // Then
        Assert.Equal(AnchorChange.Attached | AnchorChange.Bounds | AnchorChange.Visibility, change);
        Assert.Equal(new Rectangle(10, 20, 300, 200), tracker.Bounds);
        Assert.True(tracker.Visible);
    }

    [Fact]
    public void Given_AnAnchorAlreadyPlaced_When_TheSameReportArrivesAgain_Then_NothingChanges()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200), 1);

        // When
        var change = tracker.Update(Report(10, 20, 300, 200), 1);

        // Then
        Assert.Equal(AnchorChange.None, change);
    }

    [Fact]
    public void Given_AnAnchorAlreadyPlaced_When_ItMoves_Then_OnlyTheBoundsChange()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200), 1);

        // When
        var change = tracker.Update(Report(10, 60, 300, 200), 1);

        // Then
        Assert.Equal(AnchorChange.Bounds, change);
        Assert.Equal(new Rectangle(10, 60, 300, 200), tracker.Bounds);
    }

    [Fact]
    public void Given_AShownAnchor_When_ItIsHiddenKeepingItsBox_Then_OnlyVisibilityChangesAndTheBoundsAreKept()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200), 1);

        // When: visibility:hidden keeps the element's box
        var change = tracker.Update(Report(10, 20, 300, 200, shown: false), 1);

        // Then
        Assert.Equal(AnchorChange.Visibility, change);
        Assert.False(tracker.Visible);
        Assert.Equal(new Rectangle(10, 20, 300, 200), tracker.Bounds);
    }

    [Fact]
    public void Given_AShownAnchor_When_ItIsScrolledOutOfItsContainer_Then_ItIsHidden()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(0, 0, 100, 100, [new RectangleF(0, 0, 100, 100)]), 1);

        // When
        var change = tracker.Update(Report(0, 150, 100, 100, [new RectangleF(0, 0, 100, 100)]), 1);

        // Then
        Assert.Equal(AnchorChange.Visibility, change);
        Assert.False(tracker.Visible);
    }

    [Fact]
    public void Given_AShownAnchor_When_ItLeavesTheDocument_Then_ItIsRemovedAndHidden()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200), 1);

        // When
        var change = tracker.Update(null, 1);

        // Then
        Assert.Equal(AnchorChange.Removed | AnchorChange.Visibility, change);
        Assert.False(tracker.Present);
        Assert.False(tracker.Visible);
    }

    [Fact]
    public void Given_NoAnchor_When_AReportStillLacksIt_Then_NothingChanges()
    {
        // Given
        var tracker = new AnchorTracker();

        // When
        var change = tracker.Update(null, 1);

        // Then
        Assert.Equal(AnchorChange.None, change);
    }

    [Fact]
    public void Given_ARemovedAnchor_When_ItComesBack_Then_ItIsAttachedAgain()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200), 1);
        tracker.Update(null, 1);

        // When
        var change = tracker.Update(Report(10, 20, 300, 200), 1);

        // Then
        Assert.Equal(AnchorChange.Attached | AnchorChange.Visibility, change);
        Assert.True(tracker.Present);
    }

    [Fact]
    public void Given_AnAnchor_When_ItsFreezeSelectorStartsMatching_Then_OnlyTheFreezeRequestChanges()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200), 1);

        // When
        var change = tracker.Update(Report(10, 20, 300, 200, freeze: true), 1);

        // Then
        Assert.Equal(AnchorChange.Freeze, change);
        Assert.True(tracker.FreezeRequested);
    }

    [Fact]
    public void Given_APlacedAnchor_When_ThePageZoomChanges_Then_TheSameCssRectMovesInDips()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200), 1);

        // When
        var change = tracker.Update(Report(10, 20, 300, 200), 2);

        // Then
        Assert.Equal(AnchorChange.Bounds, change);
        Assert.Equal(new Rectangle(20, 40, 600, 400), tracker.Bounds);
    }

    [Fact]
    public void Given_MoreClipsThanTheLimit_When_Parsed_Then_OnlyTheNearestOnesAreKept()
    {
        // Given
        var clips = string.Join(",", Enumerable.Range(0, 40).Select(i => $"[{i},0,100,100]"));
        using var json = JsonDocument.Parse($$$"""{"a":{"r":[0,0,10,10],"c":[{{{clips}}}],"vp":[800,600],"v":true,"f":false}}""");

        // When
        var anchor = AnchorGeometry.Parse(json.RootElement)["a"];

        // Then
        Assert.Equal(AnchorGeometry.MaxClips, anchor.Clips.Count);
        Assert.Equal(new RectangleF(AnchorGeometry.MaxClips - 1, 0, 100, 100), anchor.Clips[^1]);
        Assert.True(anchor.Shown);
    }

    [Theory]
    [InlineData("""{"a":{"r":[0,0,1e8,10],"vp":[800,600],"v":true,"f":true}}""")]
    [InlineData("""{"a":{"r":[-1e8,0,10,10],"vp":[800,600],"v":true,"f":true}}""")]
    [InlineData("""{"a":{"r":[0,0,10,10],"c":[[0,0,1e40,10]],"vp":[800,600],"v":true,"f":true}}""")]
    [InlineData("""{"a":{"r":[0,0,10,10],"vp":[1e9,600],"v":true,"f":true}}""")]
    [InlineData("""{"a":{"r":[null,0,10,10],"vp":[800,600],"v":true,"f":true}}""")]
    [InlineData("""{"a":{"r":[0,0,10],"vp":[800,600],"v":true,"f":true}}""")]
    public void Given_AnAbsurdOrMalformedNumber_When_Parsed_Then_TheAnchorIsNotVisible(string state)
    {
        // Given
        using var json = JsonDocument.Parse(state);

        // When
        var anchor = AnchorGeometry.Parse(json.RootElement)["a"];

        // Then
        Assert.False(anchor.Shown);
        Assert.False(new AnchorTracker().Update(anchor, 1).HasFlag(AnchorChange.Visibility));
    }

    [Fact]
    public void Given_ABadAnchorBesideAGoodOne_When_Parsed_Then_TheGoodOneIsKept()
    {
        // Given
        using var json = JsonDocument.Parse("""{"bad":{"r":[0,0,1e9,10],"vp":[800,600],"v":true,"f":false},"good":{"r":[0,0,10,10],"vp":[800,600],"v":true,"f":false}}""");

        // When
        var anchors = AnchorGeometry.Parse(json.RootElement);

        // Then
        Assert.True(anchors["good"].Shown);
    }

    [Fact]
    public void Given_ThrowingHandlers_When_AChangeIsApplied_Then_BoundsVisibilityFreezeAndBothEventsStillRun()
    {
        // Given
        var steps = new List<string>();
        EventHandler attached = (_, _) => { steps.Add("attached"); throw new InvalidOperationException("handler"); };
        EventHandler removed = (_, _) => steps.Add("removed");
        var all = AnchorChange.Attached | AnchorChange.Removed | AnchorChange.Bounds | AnchorChange.Visibility | AnchorChange.Freeze;

        // When
        ViewAttachment.ApplyChange(this, all, () => steps.Add("bounds"), () => steps.Add("visibility"), () => steps.Add("freeze"), attached, removed);

        // Then
        Assert.Equal(["bounds", "visibility", "freeze", "attached", "removed"], steps);
    }

    [Fact]
    public void Given_APlacedAndFreezeRequestingAnchor_When_ItIsReset_Then_ItIsRemovedHiddenAndNoLongerAsksToFreeze()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200, freeze: true), 1);

        // When
        var change = tracker.Reset();

        // Then
        Assert.Equal(AnchorChange.Removed | AnchorChange.Visibility, change);
        Assert.False(tracker.Present);
        Assert.False(tracker.Visible);
        Assert.False(tracker.FreezeRequested);
    }

    [Fact]
    public void Given_AResetAnchor_When_TheNewDocumentReportsTheSameBox_Then_ItIsAttachedAndShownAgain()
    {
        // Given
        var tracker = new AnchorTracker();
        tracker.Update(Report(10, 20, 300, 200), 1);
        tracker.Reset();

        // When
        var change = tracker.Update(Report(10, 20, 300, 200), 1);

        // Then
        Assert.True(change.HasFlag(AnchorChange.Attached) && change.HasFlag(AnchorChange.Visibility));
        Assert.True(tracker.Visible);
    }

    [Fact]
    public void Given_AClaimedView_When_ClaimedAgainBeforeItIsReleased_Then_ItThrowsAndAReleaseFreesIt()
    {
        // Given
        var claims = new ViewClaims();
        var view = new object();
        claims.Claim(view);

        // When
        var second = Record.Exception(() => claims.Claim(view));
        claims.Release(view);
        var third = Record.Exception(() => claims.Claim(view));

        // Then
        Assert.IsType<InvalidOperationException>(second);
        Assert.Null(third);
    }

    [Fact]
    public void Given_ASetupThatFailsHalfWay_When_ItsStepsAreUndone_Then_TheyRunInReverseAndTheViewCanBeClaimedAgain()
    {
        // Given
        var claims = new ViewClaims();
        var view = new object();
        var undone = new List<string>();
        var undo = new UndoSteps();
        claims.Claim(view);
        undo.Add(() => { claims.Release(view); undone.Add("claim"); });
        undo.Add(() => undone.Add("subscribe"));

        // When
        undo.Run();
        var claimedAgain = Record.Exception(() => claims.Claim(view));

        // Then
        Assert.Equal(["subscribe", "claim"], undone);
        Assert.Null(claimedAgain);
    }

    [Fact]
    public void Given_AnUndoStepThatThrows_When_TheStepsRun_Then_TheOthersStillRunAndASecondRunDoesNothing()
    {
        // Given
        var runs = 0;
        var undo = new UndoSteps();
        undo.Add(() => runs++);
        undo.Add(() => throw new InvalidOperationException("step under test"));
        undo.Add(() => runs++);

        // When
        undo.Run();
        undo.Run();

        // Then
        Assert.Equal(2, runs);
    }

    [Fact]
    public void Given_TwoViews_When_BothAreClaimed_Then_NeitherBlocksTheOther()
    {
        // Given
        var claims = new ViewClaims();

        // When
        var error = Record.Exception(() => { claims.Claim(new object()); claims.Claim(new object()); });

        // Then
        Assert.Null(error);
    }

    [Fact]
    public void Given_ACallbackWaitingForAReply_When_ThePageGoes_Then_ItRunsOnceAndALateReplyDoesNotRunItAgain()
    {
        // Given
        var replies = new PendingReplies();
        var runs = 0;
        var reply = replies.Add(() => runs++);

        // When
        replies.CompleteAll();
        var afterPageGone = runs;
        reply();

        // Then
        Assert.Equal(1, afterPageGone);
        Assert.Equal(1, runs);
        Assert.Equal(0, replies.Count);
    }

    [Fact]
    public void Given_ACallbackWhoseReplyArrived_When_ThePageGoes_Then_ItIsNotRunAgain()
    {
        // Given
        var replies = new PendingReplies();
        var runs = 0;
        replies.Add(() => runs++)();

        // When
        replies.CompleteAll();

        // Then
        Assert.Equal(1, runs);
    }

    [Fact]
    public void Given_ACallbackThatThrows_When_ThePageGoes_Then_TheOthersStillRun()
    {
        // Given
        var replies = new PendingReplies();
        var runs = 0;
        replies.Add(() => throw new InvalidOperationException("callback"));
        replies.Add(() => runs++);

        // When
        replies.CompleteAll();

        // Then
        Assert.Equal(1, runs);
    }

    [Theory]
    [InlineData(7, 7, true)]
    [InlineData(8, 7, false)]
    [InlineData(7, null, false)]
    public void Given_ADestroyedExecutionContext_When_ComparedWithTheAnchorsContext_Then_OnlyThatContextIsLost(int destroyed, int? anchors, bool lost)
    {
        // Given
        // The ids above.

        // When
        var result = WebContents.IsViewAnchorContext(destroyed, anchors);

        // Then
        Assert.Equal(lost, result);
    }
}
