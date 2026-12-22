namespace TinyEcs.Bevy.Render;

/// <summary>A WGSL shader asset, with <c>#import name</c> and <c>#ifdef</c> / <c>#else</c> / <c>#endif</c>.</summary>
public sealed class Shader
{
	/// <summary>The source text.</summary>
	public string Source = "";
	/// <summary>The name other shaders import it by.</summary>
	public string? ImportName;
}
