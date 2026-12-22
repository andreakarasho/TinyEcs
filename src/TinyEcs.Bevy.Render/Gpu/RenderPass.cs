using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// A pass over a camera's texture. Its pipelines have <see cref="Format"/>, <see cref="Samples"/> and a
/// Depth32Float buffer in which nearer is greater (1 at the near plane, cleared to 0), and write colours with
/// premultiplied alpha. <c>@group(0)</c>
/// is bound to the camera's view (<c>#import tinyecs::view</c>) and must stay so.
/// </summary>
public readonly ref struct RenderPass
{
	/// <summary>Records the draws. Read it in each <see cref="IDrawer.Draw"/>, and set all that you draw with: other drawers use it too.</summary>
	// Whoever gets it may set anything with it.
	public WGPURenderPassEncoder Encoder => State.Forget();
	/// <summary>Format of the colour target.</summary>
	public WGPUTextureFormat Format { get; }
	/// <summary>Samples per pixel.</summary>
	public int Samples { get; }

	/// <summary>Records draws without setting what is set already.</summary>
	internal PassState State { get; }

	internal RenderPass(PassState state, WGPUTextureFormat format, int samples)
	{
		State = state;
		Format = format;
		Samples = samples;
	}
}

/// <summary>
/// What is set in a pass: setting it again does nothing. By handle, so nothing that was set may be released before
/// the pass ends.
/// </summary>
internal sealed unsafe class PassState
{
	private readonly (WGPUBindGroup Group, uint? Offset)[] _groups = new (WGPUBindGroup, uint?)[4];
	private readonly (WGPUBuffer Buffer, ulong Offset, ulong Size)[] _vertices = new (WGPUBuffer, ulong, ulong)[8];
	private (WGPUBuffer Buffer, ulong Offset, ulong Size) _indices;
	private WGPURenderPipeline _pipeline;
	private WGPURenderPassEncoder _encoder;

	/// <summary>How often something was set in this pass.</summary>
	public int Sets { get; private set; }

	/// <summary>Starts with nothing set.</summary>
	public void Begin(WGPURenderPassEncoder encoder)
	{
		_encoder = encoder;
		Sets = 0;
		Forget();
	}

	/// <summary>The encoder, for what may set anything with it.</summary>
	public WGPURenderPassEncoder Forget()
	{
		Array.Clear(_groups);
		Array.Clear(_vertices);
		_indices = default;
		_pipeline = default;
		return _encoder;
	}

	public void SetPipeline(WGPURenderPipeline pipeline)
	{
		if (IsNew(ref _pipeline, pipeline))
			wgpuRenderPassEncoderSetPipeline(_encoder, pipeline);
	}

	/// <param name="offset">Of the uniform with a dynamic offset, when the group has one.</param>
	public void SetBindGroup(uint index, WGPUBindGroup group, uint? offset = null)
	{
		if (!IsNew(ref _groups[index], (group, offset)))
			return;
		var value = offset.GetValueOrDefault();
		wgpuRenderPassEncoderSetBindGroup(_encoder, index, group, offset.HasValue ? 1u : 0, offset.HasValue ? &value : null);
	}

	public void SetVertexBuffer(uint slot, WGPUBuffer buffer, ulong offset = 0, ulong size = WGPU_WHOLE_SIZE)
	{
		if (IsNew(ref _vertices[slot], (buffer, offset, size)))
			wgpuRenderPassEncoderSetVertexBuffer(_encoder, slot, buffer, offset, size);
	}

	/// <summary>Sets indices of 32 bits.</summary>
	public void SetIndexBuffer(WGPUBuffer buffer, ulong offset = 0, ulong size = WGPU_WHOLE_SIZE)
	{
		if (IsNew(ref _indices, (buffer, offset, size)))
			wgpuRenderPassEncoderSetIndexBuffer(_encoder, buffer, WGPUIndexFormat.Uint32, offset, size);
	}

	public void Draw(int vertices, int instances, int firstInstance)
		=> wgpuRenderPassEncoderDraw(_encoder, (uint)vertices, (uint)instances, 0, (uint)firstInstance);

	public void DrawIndexed(int indices, int instances, int firstInstance)
		=> wgpuRenderPassEncoderDrawIndexed(_encoder, (uint)indices, (uint)instances, 0, 0, (uint)firstInstance);

	private bool IsNew<T>(ref T set, T value) where T : struct, IEquatable<T>
	{
		if (set.Equals(value))
			return false;
		set = value;
		Sets++;
		return true;
	}
}
