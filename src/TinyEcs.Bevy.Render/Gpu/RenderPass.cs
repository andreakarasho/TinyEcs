using WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// A pass over a camera's texture. Its pipelines have <see cref="Format"/>, <see cref="Samples"/> and a
/// Depth32Float buffer in which nearer is less, and write colours with premultiplied alpha. <c>@group(0)</c>
/// is bound to the camera's view (<c>#import tinyecs::view</c>) and must stay so.
/// </summary>
public readonly ref struct RenderPass
{
	/// <summary>Records the draws.</summary>
	public WGPURenderPassEncoder Encoder { get; }
	/// <summary>Format of the colour target.</summary>
	public WGPUTextureFormat Format { get; }
	/// <summary>Samples per pixel.</summary>
	public int Samples { get; }

	internal RenderPass(WGPURenderPassEncoder encoder, WGPUTextureFormat format, int samples)
	{
		Encoder = encoder;
		Format = format;
		Samples = samples;
	}
}
