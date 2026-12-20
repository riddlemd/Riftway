using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Riftway.Blazor;

/// <summary>Marks where a native view goes in the page: renders <c>&lt;div riftway-view="Name"&gt;</c>, which a view attached
/// with <see cref="BrowserWindow.AttachViewToElement"/> under the same name follows (bounds, visibility, clipping).</summary>
/// <remarks>Native views draw above the page: give the element its own space, and set <see cref="FreezeWhen"/> (or call
/// <see cref="ViewAttachment.FreezeAsync"/>) for menus and popovers that must draw over it.</remarks>
public sealed class RiftwayWebView : ComponentBase
{
    /// <summary>The name the main process attaches its view to.</summary>
    [Parameter, EditorRequired]
    public string Name { get; set; } = "";

    /// <summary>A CSS selector: while any element matches it, the view shows a still picture instead of the live page.</summary>
    [Parameter]
    public string? FreezeWhen { get; set; }

    /// <summary>Other attributes for the div, such as <c>class</c> and <c>style</c>.</summary>
    [Parameter(CaptureUnmatchedValues = true)]
    public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    /// <inheritdoc/>
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.AddMultipleAttributes(1, AdditionalAttributes);
        // After the splat, so a splatted riftway-view cannot rename the anchor.
        builder.AddAttribute(2, "riftway-view", Name);
        if (FreezeWhen is not null) builder.AddAttribute(3, "riftway-view-freeze-when", FreezeWhen);
        builder.CloseElement();
    }
}
