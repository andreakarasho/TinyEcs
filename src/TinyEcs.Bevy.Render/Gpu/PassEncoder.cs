using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>What a pass begins with.</summary>
public enum LoadOp : byte
{
	/// <summary>One colour.</summary>
	Clear,
	/// <summary>What is in the target.</summary>
	Load,
}

/// <summary>A pass to begin.</summary>
/// <param name="Target">What it draws into; none for a pass that draws only depth, with <paramref name="KeepDepth"/>.</param>
/// <param name="Load">What the target has when it begins.</param>
/// <param name="Clear">The colour of <see cref="LoadOp.Clear"/>: linear, premultiplied.</param>
/// <param name="Resolve">Gets the picture of a target with several samples, which is lost itself then, without <paramref name="KeepSamples"/>.</param>
/// <param name="Depth">A depth buffer. It begins with 0, the farthest, and is lost when the pass ends.</param>
/// <param name="KeepDepth">Whether it is kept instead, for later passes of the frame: shaders read it, or <paramref name="LoadDepth"/> goes on with it. With a target not every device can: ask <see cref="RenderDevice.CanPrepass"/> first, as it is not refused without.</param>
/// <param name="LoadDepth">Whether it begins with what an earlier pass of the frame kept instead. Not every device can: ask <see cref="RenderDevice.CanPrepass"/> first, as it is not refused without.</param>
/// <param name="Second">A second target, of the size and samples of the first, for <see cref="PipelineDescriptor.SecondFormat"/>. With <see cref="LoadOp.Clear"/> it is cleared to 0, with <see cref="LoadOp.Load"/> it goes on with what is in it. It is kept, also with several samples. Only when <see cref="RenderDevice.CanPrepass"/>.</param>
/// <param name="KeepSamples">Whether the target is kept beside <paramref name="Resolve"/>, for a later pass of the frame that goes on with it. Only when <see cref="RenderDevice.CanPrepass"/>.</param>
public readonly record struct PassDescriptor(TextureViewId Target, LoadOp Load, Vector4 Clear = default, TextureViewId Resolve = default, TextureViewId Depth = default, bool KeepDepth = false,
	bool LoadDepth = false, TextureViewId Second = default, bool KeepSamples = false);

/// <summary>
/// Records the draws of one pass of a <see cref="RenderDevice"/>. It begins with nothing set, and with a viewport and a scissor of the whole target.
/// Bind groups and buffers may be set before any pipeline, and stay set when the pipeline changes: only a draw needs all of them.
/// <para>A mistake, such as an object that is none, is reported once under the label of the pass. Nothing more is recorded in that pass then, and the frame is dropped.</para>
/// <para>The device may give the same object for each pass: do not keep it after <see cref="FrameEncoder.End"/>.</para>
/// </summary>
public abstract class PassEncoder : FrameEncoder
{
	/// <summary>Sets the pipeline of the draws that follow.</summary>
	public void SetPipeline(PipelineId pipeline)
	{
		if (Records && pipeline.IsNotNull)
			RecordPipeline(pipeline);
		else
			Refuse("it was given a pipeline that is none");
	}

	/// <summary>Sets a vertex buffer.</summary>
	/// <param name="slot">Which one of the pipeline.</param>
	/// <param name="buffer">The buffer.</param>
	/// <param name="offset">Where its part begins, in bytes.</param>
	/// <param name="size">The bytes of that part, not 0; the rest of the buffer when null.</param>
	public void SetVertexBuffer(int slot, BufferId buffer, ulong offset = 0, ulong? size = null)
	{
		if (Records && buffer.IsNotNull && size != 0)
			RecordVertexBuffer(slot, buffer, offset, size);
		else
			Refuse("it was given a vertex buffer that is none or empty");
	}

	/// <summary>Sets the index buffer, of 32 bits each.</summary>
	/// <param name="buffer">The buffer.</param>
	/// <param name="offset">Where its part begins, in bytes.</param>
	/// <param name="size">The bytes of that part, not 0; the rest of the buffer when null.</param>
	public void SetIndexBuffer(BufferId buffer, ulong offset = 0, ulong? size = null)
	{
		if (Records && buffer.IsNotNull && size != 0)
			RecordIndexBuffer(buffer, offset, size);
		else
			Refuse("it was given an index buffer that is none or empty");
	}

	/// <summary>Sets the part of the target that clip space is stretched over, in pixels from the top left. It may stick out.</summary>
	public void SetViewport(float x, float y, float width, float height)
	{
		if (Records)
			RecordViewport(x, y, width, height);
		else
			Refuse("");
	}

	/// <summary>Sets the only part of the target that is drawn to, in pixels from the top left. It lies inside the target.</summary>
	public void SetScissor(int x, int y, int width, int height)
	{
		if (Records && (x | y | width | height) >= 0)
			RecordScissor(x, y, width, height);
		else
			Refuse("it was given a scissor with a negative number");
	}

	/// <summary>Draws triangles from the vertices 0 to <paramref name="vertices"/>.</summary>
	/// <param name="vertices">How many.</param>
	/// <param name="instances">How often.</param>
	/// <param name="firstInstance">From where <c>@builtin(instance_index)</c> and the buffers of instances count.</param>
	public void Draw(int vertices, int instances = 1, int firstInstance = 0)
	{
		if (Records && (vertices | instances | firstInstance) >= 0)
			RecordDraw(vertices, instances, firstInstance);
		else
			Refuse("it was given a draw with a negative number");
	}

	/// <summary>Draws triangles from the vertices that <paramref name="indices"/> of the index buffer name.</summary>
	/// <param name="indices">How many.</param>
	/// <param name="instances">How often.</param>
	/// <param name="firstInstance">From where <c>@builtin(instance_index)</c> and the buffers of instances count.</param>
	/// <param name="firstIndex">The first of them, counted from where the part of the index buffer begins.</param>
	/// <param name="baseVertex">Is added to each of them, so that meshes can share buffers. <c>@builtin(vertex_index)</c> has it in it.</param>
	public void DrawIndexed(int indices, int instances = 1, int firstInstance = 0, int firstIndex = 0, int baseVertex = 0)
	{
		if (Records && (indices | instances | firstInstance | firstIndex | baseVertex) >= 0)
			RecordDrawIndexed(indices, instances, firstInstance, firstIndex, baseVertex);
		else
			Refuse("it was given a draw with a negative number");
	}

	/// <summary>
	/// Makes draws as <see cref="DrawIndexed"/> does, with numbers that are in a buffer, as a compute shader may have written them. Each draw has five of 32 bits, one draw behind the other: indices, instances,
	/// first index, base vertex and first instance. One with no indices or no instances draws nothing. Only when <see cref="RenderDevice.CanDrawIndirect"/>.
	/// </summary>
	/// <param name="draws">One with <see cref="BufferUsage.Indirect"/>. Nobody looks at its numbers: what a draw shows whose indices or instances lie outside of their buffers is up to the GPU.</param>
	/// <param name="offset">Where the first draw begins, in bytes: a multiple of 4.</param>
	/// <param name="count">How many draws. For none it draws nothing, but still reports what is wrong with the rest.</param>
	public void DrawIndexedIndirect(BufferId draws, ulong offset, int count)
	{
		var mistake = !Records ? ""
			: !DrawsIndirectly ? RenderDevice.NoIndirect
			: draws.IsNull ? "it was given a buffer of draws that is none"
			: offset % 4 != 0 ? "it was given draws that do not begin at a multiple of 4"
			: count < 0 ? "it was given a draw with a negative number"
			: null;
		if (mistake is not null)
			Refuse(mistake);
		else if (count > 0)
			RecordDrawIndexedIndirect(draws, offset, count);
	}

	/// <summary>Does what <see cref="SetPipeline"/> says. The pass is open and the pipeline never none; the same for all of these.</summary>
	protected abstract void RecordPipeline(PipelineId pipeline);

	/// <summary>Does what <see cref="SetVertexBuffer"/> says. The size is never 0.</summary>
	protected abstract void RecordVertexBuffer(int slot, BufferId buffer, ulong offset, ulong? size);

	/// <summary>Does what <see cref="SetIndexBuffer"/> says. The size is never 0.</summary>
	protected abstract void RecordIndexBuffer(BufferId buffer, ulong offset, ulong? size);

	/// <summary>Does what <see cref="SetViewport"/> says.</summary>
	protected abstract void RecordViewport(float x, float y, float width, float height);

	/// <summary>Does what <see cref="SetScissor"/> says. No number is negative.</summary>
	protected abstract void RecordScissor(int x, int y, int width, int height);

	/// <summary>Does what <see cref="Draw"/> says. No number is negative.</summary>
	protected abstract void RecordDraw(int vertices, int instances, int firstInstance);

	/// <summary>Does what <see cref="DrawIndexed"/> says. No number is negative.</summary>
	protected abstract void RecordDrawIndexed(int indices, int instances, int firstInstance, int firstIndex, int baseVertex);

	/// <summary>Does what <see cref="DrawIndexedIndirect"/> says. Only with <see cref="RenderDevice.CanDrawIndirect"/>. The buffer is never none, the offset a multiple of 4, and there is one draw at least.</summary>
	protected virtual void RecordDrawIndexedIndirect(BufferId draws, ulong offset, int count) { }
}

/// <summary>Stands for a pass that could not begin, which was reported.</summary>
internal sealed class RefusedPass : PassEncoder
{
	protected override void RecordPipeline(PipelineId pipeline) { }
	protected override void RecordBindGroup(int index, BindGroupId group, uint? offset) { }
	protected override void RecordVertexBuffer(int slot, BufferId buffer, ulong offset, ulong? size) { }
	protected override void RecordIndexBuffer(BufferId buffer, ulong offset, ulong? size) { }
	protected override void RecordViewport(float x, float y, float width, float height) { }
	protected override void RecordScissor(int x, int y, int width, int height) { }
	protected override void RecordDraw(int vertices, int instances, int firstInstance) { }
	protected override void RecordDrawIndexed(int indices, int instances, int firstInstance, int firstIndex, int baseVertex) { }
	protected override void RecordEnd() { }
}
