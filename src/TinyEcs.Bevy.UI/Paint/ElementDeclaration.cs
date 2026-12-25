using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.UI.Paint;

/// <summary>
/// Complete declaration of a UI element with all configuration options.
/// Used when opening a new element in the layout.
/// </summary>
public struct ElementDeclaration
{
    /// <summary>
    /// Unique identifier for this element. Required.
    /// </summary>
    public ElementId Id;

    /// <summary>
    /// Layout configuration (sizing, padding, direction, etc.).
    /// </summary>
    public LayoutConfig? Layout;

    /// <summary>
    /// Background color of the element.
    /// </summary>
    public Color? BackgroundColor;

    /// <summary>
    /// Corner radius for rounded corners.
    /// </summary>
    public CornerRadius? CornerRadius;

    /// <summary>Over the background colour, the first on top.</summary>
    public Gradient[]? Gradients;

    /// <summary>Over the <see cref="Border"/>, the first on top.</summary>
    public Gradient[]? BorderGradients;

    /// <summary>
    /// Image configuration (if this is an image element).
    /// </summary>
    public ImageConfig? Image;

    /// <summary>
    /// Floating configuration (for overlay/popup elements).
    /// </summary>
    public FloatingConfig? Floating;

    /// <summary>A sticky element's least distance from its scroll container's left and top edge (NaN: free).</summary>
    public System.Numerics.Vector2? Sticky;

    /// <summary>
    /// Custom element configuration.
    /// </summary>
    public CustomConfig? Custom;

    /// <summary>
    /// Scroll container configuration.
    /// </summary>
    public ScrollConfig? Scroll;

    /// <summary>
    /// Border configuration.
    /// </summary>
    public BorderConfig? Border;

    /// <summary>
    /// A line around the element, outside of its box.
    /// </summary>
    public OutlineConfig? Outline;

    /// <summary>What moves the element and its children after the layout, in units of the layout.</summary>
    public UiTransform? Transform;

    /// <summary>
    /// Shadow configuration.
    /// </summary>
    public ShadowConfig? Shadow;

    /// <summary>Shadows behind that one, each behind those before it, in px, and how many units of the layout one is.</summary>
    public BoxShadow[]? MoreShadows;
    public float ShadowScale;

    /// <summary>Whether it and its text are not painted. Its children say it for themselves.</summary>
    public bool IsHidden;

    /// <summary>Where it is cut when it clips, in units of the layout.</summary>
    public OverflowClipMargin ClipMargin;

    /// <summary>
    /// Standard deviation of the blur of what is behind the element (0: none).
    /// </summary>
    public float BackdropBlur;

    /// <summary>
    /// User-defined data (passed through to render commands).
    /// </summary>
    public nint? UserData;

    /// <summary>
    /// Creates a basic container element.
    /// </summary>
    public static ElementDeclaration Container(LayoutConfig layout)
        => new() { Layout = layout };

    /// <summary>
    /// Creates a container with a background color.
    /// </summary>
    public static ElementDeclaration Box(LayoutConfig layout, Color backgroundColor)
        => new() { Layout = layout, BackgroundColor = backgroundColor };

    /// <summary>
    /// Creates a container with a background color and rounded corners.
    /// </summary>
    public static ElementDeclaration RoundedBox(LayoutConfig layout, Color backgroundColor, float cornerRadius)
        => new()
        {
            Layout = layout,
            BackgroundColor = backgroundColor,
            CornerRadius = global::TinyEcs.Bevy.UI.Paint.CornerRadius.All(cornerRadius)
        };
}

/// <summary>
/// Shared configuration data that applies to multiple element types.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct SharedElementConfig
{
    public Color BackgroundColor;
    public CornerRadius CornerRadius;
    public nint UserData;

    public readonly bool HasBackgroundColor => BackgroundColor.IsVisible;
    public readonly bool HasCornerRadius => CornerRadius.HasRadius;
}
