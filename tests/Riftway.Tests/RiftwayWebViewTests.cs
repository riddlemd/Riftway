using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Riftway.Blazor;

namespace Riftway.Tests;

/// <summary>The Blazor component that marks where a view attached with <c>BrowserWindow.AttachViewToElement</c> goes.</summary>
public sealed class RiftwayWebViewTests
{
    private static async Task<string> RenderAsync(Dictionary<string, object?> parameters)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<RiftwayWebView>(ParameterView.FromDictionary(parameters))).ToHtmlString());
    }

    [Fact]
    public async Task Given_AName_When_Rendered_Then_ItIsADivMarkedWithTheName()
    {
        // Given
        var parameters = new Dictionary<string, object?> { ["Name"] = "preview" };

        // When
        var html = await RenderAsync(parameters);

        // Then
        Assert.Equal("<div riftway-view=\"preview\"></div>", html);
    }

    [Fact]
    public async Task Given_ClassAndStyle_When_Rendered_Then_TheyPassThroughToTheDiv()
    {
        // Given
        var parameters = new Dictionary<string, object?> { ["Name"] = "preview", ["class"] = "pane", ["style"] = "flex: 1" };

        // When
        var html = await RenderAsync(parameters);

        // Then
        Assert.Equal("<div class=\"pane\" style=\"flex: 1\" riftway-view=\"preview\"></div>", html);
    }

    [Fact]
    public async Task Given_AFreezeSelector_When_Rendered_Then_TheDivCarriesIt()
    {
        // Given
        var parameters = new Dictionary<string, object?> { ["Name"] = "preview", ["FreezeWhen"] = ".menu.open" };

        // When
        var html = await RenderAsync(parameters);

        // Then
        Assert.Equal("<div riftway-view=\"preview\" riftway-view-freeze-when=\".menu.open\"></div>", html);
    }

    [Fact]
    public async Task Given_ASplattedRiftwayViewAttribute_When_Rendered_Then_NameStillWins()
    {
        // Given
        var parameters = new Dictionary<string, object?> { ["Name"] = "preview", ["riftway-view"] = "other" };

        // When
        var html = await RenderAsync(parameters);

        // Then
        Assert.Equal("<div riftway-view=\"preview\"></div>", html);
    }
}
