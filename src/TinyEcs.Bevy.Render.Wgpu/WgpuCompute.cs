using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>The compute pass of a <see cref="WgpuDevice"/>: one object for all of them, as one is open at a time.</summary>
internal sealed unsafe class WgpuCompute : ComputeEncoder
{
	private WGPUComputePassEncoder _encoder;

	public void Start(WGPUComputePassEncoder encoder) => _encoder = encoder;

	protected override void RecordPipeline(ComputePipelineId pipeline) => wgpuComputePassEncoderSetPipeline(_encoder, WgpuDevice.Native(pipeline));

	protected override void RecordBindGroup(int index, BindGroupId group, uint? offset)
	{
		var value = offset.GetValueOrDefault();
		wgpuComputePassEncoderSetBindGroup(_encoder, (uint)index, WgpuDevice.Native(group), offset.HasValue ? 1u : 0, offset.HasValue ? &value : null);
	}

	protected override void RecordDispatch(int x, int y, int z) => wgpuComputePassEncoderDispatchWorkgroups(_encoder, (uint)x, (uint)y, (uint)z);

	protected override void RecordEnd()
	{
		wgpuComputePassEncoderEnd(_encoder);
		wgpuComputePassEncoderRelease(_encoder);
		_encoder = default;
	}
}
