namespace TinyEcs.Bevy.UI.Paint;

/// <summary>
/// A command to be executed by the renderer.
/// </summary>
public struct RenderCommand
{
    /// <summary>
    /// The bounding box for this command (position and size).
    /// </summary>
    public BoundingBox BoundingBox;

    /// <summary>
    /// User-defined data.
    /// </summary>
    public nint UserData;

    /// <summary>
    /// Element ID this command belongs to.
    /// </summary>
    public uint Id;

    /// <summary>
    /// Z-order for drawing (higher values on top).
    /// </summary>
    public short ZIndex;

    /// <summary>
    /// The type of command to execute.
    /// </summary>
    public RenderCommandType CommandType;

    /// <summary>
    /// The laid-out top-left of the window (the viewport's child) the element is in. A renderer that moves every
    /// command of a window by what puts this on a whole pixel rounds its contents alike wherever the window is.
    /// </summary>
    public System.Numerics.Vector2 Window;

    /// <summary>
    /// Where a <see cref="UiTransform"/> of the element, or of one around it, puts what the box holds; null without one.
    /// </summary>
    public System.Numerics.Matrix3x2? Transform;

    /// <summary>The <see cref="UiTargetCamera"/> of its root, on whose surface it is to be painted; 0 for that of all others.</summary>
    public ulong Camera;

    // Type-specific render data (only one is valid based on CommandType)
    public RectangleRenderData Rectangle;
    public GradientRenderData Gradient;
    public TextRenderData Text;
    public ImageRenderData Image;
    public CustomRenderData Custom;
    public BorderRenderData Border;
    public ScrollRenderData Scroll;
    public ShadowRenderData Shadow;
    public BackdropRenderData Backdrop;
}
