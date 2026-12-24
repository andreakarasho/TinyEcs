using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>The pass of a <see cref="WgpuDevice"/>: one object for all of them, as one is open at a time.</summary>
internal sealed unsafe class WgpuPass : PassEncoder
{
	/// <summary>Null when no pass is open.</summary>
	public WGPURenderPassEncoder Encoder { get; private set; }

	public void Start(WGPURenderPassEncoder encoder) => Encoder = encoder;

	protected override void RecordPipeline(PipelineId pipeline) => wgpuRenderPassEncoderSetPipeline(Encoder, WgpuDevice.Native(pipeline));

	protected override void RecordBindGroup(int index, BindGroupId group, uint? offset)
	{
		var value = offset.GetValueOrDefault();
		wgpuRenderPassEncoderSetBindGroup(Encoder, (uint)index, WgpuDevice.Native(group), offset.HasValue ? 1u : 0, offset.HasValue ? &value : null);
	}

	protected override void RecordVertexBuffer(int slot, BufferId buffer, ulong offset, ulong? size)
		=> wgpuRenderPassEncoderSetVertexBuffer(Encoder, (uint)slot, WgpuDevice.Native(buffer), offset, size ?? WGPU_WHOLE_SIZE);

	protected override void RecordIndexBuffer(BufferId buffer, ulong offset, ulong? size)
		=> wgpuRenderPassEncoderSetIndexBuffer(Encoder, WgpuDevice.Native(buffer), WGPUIndexFormat.Uint32, offset, size ?? WGPU_WHOLE_SIZE);

	protected override void RecordViewport(float x, float y, float width, float height) => wgpuRenderPassEncoderSetViewport(Encoder, x, y, width, height, 0, 1);

	protected override void RecordScissor(int x, int y, int width, int height) => wgpuRenderPassEncoderSetScissorRect(Encoder, (uint)x, (uint)y, (uint)width, (uint)height);

	protected override void RecordDraw(int vertices, int instances, int firstInstance)
		=> wgpuRenderPassEncoderDraw(Encoder, (uint)vertices, (uint)instances, 0, (uint)firstInstance);

	protected override void RecordDrawIndexed(int indices, int instances, int firstInstance, int firstIndex, int baseVertex)
		=> wgpuRenderPassEncoderDrawIndexed(Encoder, (uint)indices, (uint)instances, (uint)firstIndex, baseVertex, (uint)firstInstance);

	protected override void RecordDrawIndexedIndirect(BufferId draws, ulong offset, int count)
		=> wgpuRenderPassEncoderMultiDrawIndexedIndirect(Encoder, WgpuDevice.Native(draws), offset, (uint)count);

	protected override void RecordEnd()
	{
		wgpuRenderPassEncoderEnd(Encoder);
		wgpuRenderPassEncoderRelease(Encoder);
		Encoder = default;
	}
}
