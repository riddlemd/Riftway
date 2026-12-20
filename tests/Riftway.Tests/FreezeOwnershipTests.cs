namespace Riftway.Tests;

/// <summary>Who owns a freeze: the selector's automatic one thaws when the selector stops matching, the app's never does.</summary>
public sealed class FreezeOwnershipTests
{
    [Fact]
    public void Given_AnAutomaticFreeze_When_TheAppFreezesAndTheSelectorStopsMatching_Then_TheViewStaysFrozen()
    {
        // Given
        var freeze = new FreezeOwnership();
        Assert.Equal(FreezeStep.Freeze, freeze.OnSelector(requested: true));
        freeze.Begin(automatic: true);

        // When
        var started = freeze.Begin(automatic: false);
        var step = freeze.OnSelector(requested: false);

        // Then
        Assert.False(started);
        Assert.Equal(FreezeStep.None, step);
        Assert.True(freeze.IsFrozen);
    }

    [Fact]
    public void Given_AnAutomaticFreezeOnly_When_TheSelectorStopsMatching_Then_TheViewThaws()
    {
        // Given
        var freeze = new FreezeOwnership();
        freeze.OnSelector(requested: true);
        freeze.Begin(automatic: true);

        // When
        var step = freeze.OnSelector(requested: false);

        // Then
        Assert.Equal(FreezeStep.Thaw, step);
    }

    [Fact]
    public void Given_AnAppFreeze_When_TheSelectorStartsAndStopsMatching_Then_NothingChanges()
    {
        // Given
        var freeze = new FreezeOwnership();
        freeze.Begin(automatic: false);

        // When
        var started = freeze.OnSelector(requested: true);
        var stopped = freeze.OnSelector(requested: false);

        // Then
        Assert.Equal(FreezeStep.None, started);
        Assert.Equal(FreezeStep.None, stopped);
        Assert.True(freeze.IsFrozen);
    }

    [Fact]
    public void Given_ANewFreeze_When_Begun_Then_ItStartsAndOnlyThenIsFrozen()
    {
        // Given
        var freeze = new FreezeOwnership();

        // When
        var first = freeze.Begin(automatic: false);
        var second = freeze.Begin(automatic: false);

        // Then
        Assert.True(first);
        Assert.False(second);
    }

    [Fact]
    public void Given_AnAutomaticFreeze_When_ItIsEnded_Then_ItIsNotFrozenAndTheSelectorDoesNotThawAgain()
    {
        // Given
        var freeze = new FreezeOwnership();
        freeze.Begin(automatic: true);

        // When
        var ended = freeze.End();
        var step = freeze.OnSelector(requested: false);

        // Then
        Assert.True(ended);
        Assert.False(freeze.IsFrozen);
        Assert.Equal(FreezeStep.None, step);
    }

    [Fact]
    public void Given_NoFreeze_When_Ended_Then_NothingHappens()
    {
        // Given
        var freeze = new FreezeOwnership();

        // When
        var ended = freeze.End();

        // Then
        Assert.False(ended);
    }
}
