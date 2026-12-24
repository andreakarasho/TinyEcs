namespace TinyEcs.Bevy.Render;

/// <summary>
/// Records the dispatches of one compute pass of a <see cref="RenderDevice"/>. It begins with nothing set. What a dispatch wrote, into a texture or a buffer, is there for those after it,
/// also in the same pass, and for the passes after this one.
/// Bind groups may be set before any pipeline, and stay set when the pipeline changes.
/// <para>A mistake, such as an object that is none, is reported once under the label of the pass. Nothing more is recorded in that pass then, and the frame is dropped.</para>
/// <para>The device may give the same object for each pass: do not keep it after <see cref="FrameEncoder.End"/>.</para>
/// </summary>
public abstract class ComputeEncoder : FrameEncoder
{
	/// <summary>Sets the pipeline of the dispatches that follow.</summary>
	public void SetPipeline(ComputePipelineId pipeline)
	{
		if (Records && pipeline.IsNotNull)
			RecordPipeline(pipeline);
		else
			Refuse("it was given a pipeline that is none");
	}

	/// <summary>Runs the shader for that many of its workgroups; for none it does nothing. More than the GPU takes at once are a mistake: every one takes 65535 along each axis.</summary>
	/// <param name="x">Workgroups along x.</param>
	/// <param name="y">Workgroups along y.</param>
	/// <param name="z">Workgroups along z.</param>
	public void Dispatch(int x, int y, int z = 1)
	{
		if (!Records || (x | y | z) < 0)
			Refuse("it was given a dispatch with a negative number");
		else if (x > 0 && y > 0 && z > 0)
			RecordDispatch(x, y, z);
	}

	/// <summary>Does what <see cref="SetPipeline"/> says. The pass is open and the pipeline never none.</summary>
	protected abstract void RecordPipeline(ComputePipelineId pipeline);

	/// <summary>Does what <see cref="Dispatch"/> says. The pass is open and no number less than 1.</summary>
	protected abstract void RecordDispatch(int x, int y, int z);
}

/// <summary>Stands for a compute pass that could not begin, which was reported.</summary>
internal sealed class RefusedComputePass : ComputeEncoder
{
	protected override void RecordPipeline(ComputePipelineId pipeline) { }
	protected override void RecordBindGroup(int index, BindGroupId group, uint? offset) { }
	protected override void RecordDispatch(int x, int y, int z) { }
	protected override void RecordEnd() { }
}
