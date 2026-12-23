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
/// <param name="Resolve">Gets the picture of a target with several samples, which is lost itself then.</param>
/// <param name="Depth">A depth buffer. It begins with 0, the farthest, and is lost when the pass ends.</param>
/// <param name="KeepDepth">Whether it is kept instead, for later passes of the frame: shaders read it, or <paramref name="LoadDepth"/> goes on with it. With a target only when <see cref="RenderDevice.CanPrepass"/>.</param>
/// <param name="LoadDepth">Whether it begins with what an earlier pass of the frame kept instead. Only when <see cref="RenderDevice.CanPrepass"/>.</param>
/// <param name="Second">A second target, of the size and samples of the first, for <see cref="PipelineDescriptor.SecondFormat"/>. It is cleared to 0 and kept, also with several samples. Only when <see cref="RenderDevice.CanPrepass"/>.</param>
public readonly record struct PassDescriptor(TextureViewId Target, LoadOp Load, Vector4 Clear = default, TextureViewId Resolve = default, TextureViewId Depth = default, bool KeepDepth = false,
	bool LoadDepth = false, TextureViewId Second = default);

/// <summary>
/// Records the draws of one pass of a <see cref="RenderDevice"/>. It begins with nothing set, and with a viewport and a scissor of the whole target.
/// Bind groups and buffers may be set before any pipeline, and stay set when the pipeline changes: only a draw needs all of them.
/// <para>A mistake, such as an object that is none, is reported once under the label of the pass. Nothing more is recorded in that pass then, and the frame is dropped.</para>
/// <para>The device may give the same object for each pass: do not keep it after <see cref="End"/>.</para>
/// </summary>
public abstract class PassEncoder
{
	private RenderDevice? _device;
	private string _label = "";
	private bool _records, _isOpen, _isReported;

	/// <summary>Sets the pipeline of the draws that follow.</summary>
	public void SetPipeline(PipelineId pipeline)
	{
		if (_records && pipeline.IsNotNull)
			RecordPipeline(pipeline);
		else
			Refuse("it was given a pipeline that is none");
	}

	/// <summary>Sets a bind group.</summary>
	/// <param name="index">Its <c>@group</c>.</param>
	/// <param name="group">The bind group.</param>
	/// <param name="offset">Where its buffer with <see cref="BindingLayout.HasOffset"/> begins, in bytes, a multiple of 256: given when its layout has such a buffer, and null when it has none.</param>
	public void SetBindGroup(int index, BindGroupId group, uint? offset = null)
	{
		if (_records && group.IsNotNull)
			RecordBindGroup(index, group, offset);
		else
			Refuse("it was given a bind group that is none");
	}

	/// <summary>Sets a vertex buffer.</summary>
	/// <param name="slot">Which one of the pipeline.</param>
	/// <param name="buffer">The buffer.</param>
	/// <param name="offset">Where its part begins, in bytes.</param>
	/// <param name="size">The bytes of that part, not 0; the rest of the buffer when null.</param>
	public void SetVertexBuffer(int slot, BufferId buffer, ulong offset = 0, ulong? size = null)
	{
		if (_records && buffer.IsNotNull && size != 0)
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
		if (_records && buffer.IsNotNull && size != 0)
			RecordIndexBuffer(buffer, offset, size);
		else
			Refuse("it was given an index buffer that is none or empty");
	}

	/// <summary>Sets the part of the target that clip space is stretched over, in pixels from the top left. It may stick out.</summary>
	public void SetViewport(float x, float y, float width, float height)
	{
		if (_records)
			RecordViewport(x, y, width, height);
		else
			Refuse("");
	}

	/// <summary>Sets the only part of the target that is drawn to, in pixels from the top left. It lies inside the target.</summary>
	public void SetScissor(int x, int y, int width, int height)
	{
		if (_records && (x | y | width | height) >= 0)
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
		if (_records && (vertices | instances | firstInstance) >= 0)
			RecordDraw(vertices, instances, firstInstance);
		else
			Refuse("it was given a draw with a negative number");
	}

	/// <summary>Draws triangles from the vertices that the first <paramref name="indices"/> of the index buffer name.</summary>
	/// <param name="indices">How many.</param>
	/// <param name="instances">How often.</param>
	/// <param name="firstInstance">From where <c>@builtin(instance_index)</c> and the buffers of instances count.</param>
	public void DrawIndexed(int indices, int instances = 1, int firstInstance = 0)
	{
		if (_records && (indices | instances | firstInstance) >= 0)
			RecordDrawIndexed(indices, instances, firstInstance);
		else
			Refuse("it was given a draw with a negative number");
	}

	/// <summary>Ends the pass. Whoever began it does.</summary>
	public void End()
	{
		if (_isOpen)
			Close();
		else
			Refuse("");
	}

	/// <summary>Does what <see cref="SetPipeline"/> says. The pass is open and the pipeline never none; the same for all of these.</summary>
	protected abstract void RecordPipeline(PipelineId pipeline);

	/// <summary>Does what <see cref="SetBindGroup"/> says.</summary>
	protected abstract void RecordBindGroup(int index, BindGroupId group, uint? offset);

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
	protected abstract void RecordDrawIndexed(int indices, int instances, int firstInstance);

	/// <summary>Ends the pass: once for each that began, also when something was wrong in it or the frame is dropped.</summary>
	protected abstract void RecordEnd();

	internal void Open(RenderDevice device, string label)
	{
		(_device, _label) = (device, label);
		(_records, _isOpen, _isReported) = (true, true, false);
	}

	internal void Close()
	{
		_records = _isOpen = false;
		RecordEnd();
		_device!.Closed(this);
	}

	/// <summary>Reports the first mistake of the pass, and records nothing more in it.</summary>
	internal void Refuse(string mistake)
	{
		if (_isReported || _device is null)
			return;
		_isReported = true;
		_records = false;
		_device.AddMistake(_label, _isOpen ? mistake : "it was used after it ended");
	}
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
	protected override void RecordDrawIndexed(int indices, int instances, int firstInstance) { }
	protected override void RecordEnd() { }
}
