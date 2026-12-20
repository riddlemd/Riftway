using System.Text.Json;
using System.Text.Json.Nodes;

namespace Riftway.Tests;

public sealed class DebuggerReplyTests
{
    private static readonly JsonElement s_empty = JsonDocument.Parse("{}").RootElement;

    [Fact]
    public async Task Given_AHookThatThrows_When_ACommandSucceeds_Then_TheAppsTaskStillCompletes()
    {
        // Given
        var debugger = new Debugger(new DevToolsChannel(), () => true) { CommandSucceeded = (_, _) => throw new InvalidOperationException("hook") };
        var done = new TaskCompletionSource<JsonNode?>();

        // When
        debugger.CompleteCommand(done, "Browser.setPermission", "{}", sessionId: null, s_empty, error: null);

        // Then
        Assert.NotNull(await done.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Given_ACommandThatSucceeded_When_ItCompletes_Then_TheHookRunsAfterTheTaskIsCompleted()
    {
        // Given
        var done = new TaskCompletionSource<JsonNode?>();
        var completedInHook = false;
        var debugger = new Debugger(new DevToolsChannel(), () => true) { CommandSucceeded = (_, _) => completedInHook = done.Task.IsCompleted };

        // When
        debugger.CompleteCommand(done, "Browser.setPermission", "{}", sessionId: null, s_empty, error: null);

        // Then
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(completedInHook);
    }

    [Fact]
    public async Task Given_ACommandOfAChildSession_When_ItSucceeds_Then_TheHookIsNotCalled()
    {
        // Given
        var hooked = false;
        var debugger = new Debugger(new DevToolsChannel(), () => true) { CommandSucceeded = (_, _) => hooked = true };
        var done = new TaskCompletionSource<JsonNode?>();

        // When
        debugger.CompleteCommand(done, "Browser.setPermission", "{}", sessionId: "child", s_empty, error: null);

        // Then
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(hooked);
    }
}
