using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace VoidGuitar.UI.Components.Svg;

/// <summary>
/// Emits an SVG &lt;text&gt; element safely inside Razor control blocks without triggering RZ1023.
/// </summary>
public sealed class SvgText : ComponentBase
{
    [Parameter] public string X { get; set; } = "0";
    [Parameter] public string Y { get; set; } = "0";
    [Parameter] public string? TextAnchor { get; set; }
    [Parameter] public string? Class { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "text");
        builder.AddAttribute(1, "x", X);
        builder.AddAttribute(2, "y", Y);

        if (!string.IsNullOrWhiteSpace(TextAnchor))
        {
            builder.AddAttribute(3, "text-anchor", TextAnchor);
        }

        if (!string.IsNullOrWhiteSpace(Class))
        {
            builder.AddAttribute(4, "class", Class);
        }

        builder.AddContent(5, ChildContent);
        builder.CloseElement();
    }
}
