namespace TinyEcs.Bevy.Render;

/// <summary>
/// A GPU: what all drawing is made with. A class that derives from it draws with one graphics library.
/// <para>What it promises: nothing throws for a mistake in what is drawn. That is added to <see cref="Errors"/> under the label of the object,
/// before the call returns; a lost device sets <see cref="RenderErrors.Lost"/>. A view keeps its texture alive, and a bind group
/// everything it was made with. What is released while the GPU still uses it is freed when the GPU is done. What was written stays written
/// when the frame is dropped. After it is warm, a frame allocates nothing.</para>
/// <para>What it wants: calls from the thread that updates the app, and no write to what a command recorded in the same frame uses.</para>
/// </summary>
public abstract class RenderDevice : IDisposable
{
	/// <summary>For tests: whether the GPU is to refuse the buffer, texture, view, sampler or bind group with this label.</summary>
	internal Func<string, bool>? Refuses;

	/// <summary>The most bytes of one write: a span has no more. Less for tests.</summary>
	internal int MaxWrite = int.MaxValue;

	/// <summary>What is reported when <see cref="CanWrite"/> says no.</summary>
	internal const string TooLarge = "its data is larger than 2 GB";

	/// <summary>What went wrong; the game is told after each frame.</summary>
	public RenderErrors Errors { get; } = new();

	/// <summary>The graphics API in use, such as "Vulkan" or "DX12"; "unknown" when it cannot be told.</summary>
	public abstract string GraphicsApi { get; }

	/// <summary>The largest width or height of a texture.</summary>
	public abstract int MaxTextureSize { get; }

	/// <summary>Makes a buffer. None when it was refused, as for all that is made here: that was reported under its label.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="usage">All that it is for.</param>
	/// <param name="size">In bytes.</param>
	public BufferId CreateBuffer(string label, BufferUsage usage, ulong size) => IsRefused(label) ? default : MakeBuffer(label, usage, size);

	/// <summary>A buffer for <paramref name="count"/> items, or for <paramref name="needed"/> when the GPU refuses that: only a refusal of those is reported.</summary>
	/// <param name="count">Gets how many there is room for.</param>
	internal BufferId CreateBuffer(string label, BufferUsage usage, int stride, int needed, ref int count)
	{
		var began = Errors.Count;
		var buffer = CreateBuffer(label, usage, (ulong)count * (ulong)stride);
		if (buffer.IsNotNull || count == needed)
			return buffer;
		Errors.Forget(began, label);
		count = needed;
		return CreateBuffer(label, usage, (ulong)count * (ulong)stride);
	}

	/// <summary>Makes a 2D texture.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="texture">What to make.</param>
	public TextureId CreateTexture(string label, in TextureDescriptor texture)
	{
		if (IsRefused(label))
			return default;
		if (texture.Format != TextureFormat.None)
			return MakeTexture(label, texture);
		Errors.Add(label, "it has no format");
		return default;
	}

	/// <summary>Makes a view of a texture; none, without an error, of none.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="texture">What it shows.</param>
	/// <param name="view">How it shows it.</param>
	public TextureViewId CreateView(string label, TextureId texture, in ViewDescriptor view)
		=> texture.IsNull || IsRefused(label) ? default : MakeView(label, texture, view);

	/// <summary>Makes a sampler.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="sampler">What to make.</param>
	public SamplerId CreateSampler(string label, in SamplerDescriptor sampler) => IsRefused(label) ? default : MakeSampler(label, sampler);

	/// <summary>Makes the layout of bind groups.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="bindings">What they have.</param>
	public BindGroupLayoutId CreateLayout(string label, ReadOnlySpan<BindingLayout> bindings)
	{
		foreach (ref readonly var binding in bindings)
		{
			if (binding.Size < 0)
			{
				Errors.Add(label, $"its binding {binding.Slot} has the size {binding.Size}");
				return default;
			}
		}
		return MakeLayout(label, bindings);
	}

	/// <summary>Makes a bind group. None as well, with an error, without a layout or with nothing at a binding.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="layout">Its layout.</param>
	/// <param name="bindings">What is in it, all that the layout has.</param>
	public BindGroupId CreateBindGroup(string label, BindGroupLayoutId layout, ReadOnlySpan<Binding> bindings)
	{
		if (IsRefused(label))
			return default;
		if (layout.IsNull)
		{
			Errors.Add(label, "its bind group has no layout");
			return default;
		}
		foreach (ref readonly var binding in bindings)
		{
			if (binding.Buffer.IsNull && binding.View.IsNull && binding.Sampler.IsNull || binding.Size == 0)
			{
				Errors.Add(label, $"its bind group has nothing at binding {binding.Slot}");
				return default;
			}
		}
		return MakeBindGroup(label, layout, bindings);
	}

	/// <summary>Makes a pipeline. None as well, with an error, when a layout is none. A shader that does not compile is reported under the label of its stage.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="pipeline">What to make.</param>
	public PipelineId CreatePipeline(string label, in PipelineDescriptor pipeline)
	{
		if (WhatIsWrongWith(pipeline) is not { } wrong)
			return MakePipeline(label, pipeline);
		Errors.Add(label, wrong);
		return default;
	}

	/// <summary>Lets go of a buffer; of none it does nothing.</summary>
	public void Release(BufferId buffer)
	{
		if (buffer.IsNotNull)
			Free(buffer);
	}

	/// <summary>Lets go of a texture; of none it does nothing.</summary>
	public void Release(TextureId texture)
	{
		if (texture.IsNotNull)
			Free(texture);
	}

	/// <summary>Lets go of a view; of none it does nothing.</summary>
	public void Release(TextureViewId view)
	{
		if (view.IsNotNull)
			Free(view);
	}

	/// <summary>Lets go of a sampler; of none it does nothing.</summary>
	public void Release(SamplerId sampler)
	{
		if (sampler.IsNotNull)
			Free(sampler);
	}

	/// <summary>Lets go of a layout; of none it does nothing.</summary>
	public void Release(BindGroupLayoutId layout)
	{
		if (layout.IsNotNull)
			Free(layout);
	}

	/// <summary>Lets go of a bind group; of none it does nothing.</summary>
	public void Release(BindGroupId group)
	{
		if (group.IsNotNull)
			Free(group);
	}

	/// <summary>Lets go of a pipeline; of none it does nothing.</summary>
	public void Release(PipelineId pipeline)
	{
		if (pipeline.IsNotNull)
			Free(pipeline);
	}

	/// <summary>Writes into a buffer; into none it does nothing.</summary>
	/// <param name="buffer">The buffer.</param>
	/// <param name="offset">Where, in bytes: a multiple of 4.</param>
	/// <param name="data">What. Its length is a multiple of 4.</param>
	public void WriteBuffer(BufferId buffer, ulong offset, ReadOnlySpan<byte> data)
	{
		if (buffer.IsNotNull)
			Write(buffer, offset, data);
	}

	/// <summary>Writes a rectangle of the first level of a texture; into none, or an empty one, it does nothing.</summary>
	/// <param name="texture">The texture.</param>
	/// <param name="x">Left edge.</param>
	/// <param name="y">Upper edge.</param>
	/// <param name="width">Width.</param>
	/// <param name="height">Height.</param>
	/// <param name="data">The rows, from the top; the last one may end with its last pixel.</param>
	/// <param name="bytesPerRow">Bytes from one row to the next.</param>
	public void WriteTexture(TextureId texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int bytesPerRow)
	{
		if (texture.IsNull || width == 0 || height == 0)
			return;
		if (bytesPerRow == 0)
			Errors.Add("texture", "it was written with 0 bytes per row");
		else
			Write(texture, x, y, width, height, data, bytesPerRow);
	}

	/// <summary>Closes the device. What was made with it goes first.</summary>
	public abstract void Dispose();

	/// <summary>Makes what <see cref="CreateBuffer(string, BufferUsage, ulong)"/> gives. None when it is refused, after adding that to <see cref="Errors"/>; the same for all of these.</summary>
	protected abstract BufferId MakeBuffer(string label, BufferUsage usage, ulong size);

	/// <summary>Makes what <see cref="CreateTexture"/> gives. It has a format.</summary>
	protected abstract TextureId MakeTexture(string label, in TextureDescriptor texture);

	/// <summary>Makes what <see cref="CreateView"/> gives. The texture is never none.</summary>
	protected abstract TextureViewId MakeView(string label, TextureId texture, in ViewDescriptor view);

	/// <summary>Makes what <see cref="CreateSampler"/> gives.</summary>
	protected abstract SamplerId MakeSampler(string label, in SamplerDescriptor sampler);

	/// <summary>Makes what <see cref="CreateLayout"/> gives.</summary>
	protected abstract BindGroupLayoutId MakeLayout(string label, ReadOnlySpan<BindingLayout> bindings);

	/// <summary>Makes what <see cref="CreateBindGroup"/> gives. There is a layout, and something at each binding.</summary>
	protected abstract BindGroupId MakeBindGroup(string label, BindGroupLayoutId layout, ReadOnlySpan<Binding> bindings);

	/// <summary>Makes what <see cref="CreatePipeline"/> gives. Nothing of it is null, and no layout is none.</summary>
	protected abstract PipelineId MakePipeline(string label, in PipelineDescriptor pipeline);

	/// <summary>Lets go of a buffer, never none; the same for all of these.</summary>
	protected abstract void Free(BufferId buffer);

	/// <summary>Lets go of a texture.</summary>
	protected abstract void Free(TextureId texture);

	/// <summary>Lets go of a view.</summary>
	protected abstract void Free(TextureViewId view);

	/// <summary>Lets go of a sampler.</summary>
	protected abstract void Free(SamplerId sampler);

	/// <summary>Lets go of a layout.</summary>
	protected abstract void Free(BindGroupLayoutId layout);

	/// <summary>Lets go of a bind group.</summary>
	protected abstract void Free(BindGroupId group);

	/// <summary>Lets go of a pipeline.</summary>
	protected abstract void Free(PipelineId pipeline);

	/// <summary>Does what <see cref="WriteBuffer"/> says. The buffer is never none.</summary>
	protected abstract void Write(BufferId buffer, ulong offset, ReadOnlySpan<byte> data);

	/// <summary>Does what <see cref="WriteTexture"/> says. The texture is never none, and the rectangle never empty.</summary>
	protected abstract void Write(TextureId texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int bytesPerRow);

	/// <summary>Whether <paramref name="count"/> items can be written at once.</summary>
	internal bool CanWrite(int count, int stride) => (long)count * stride <= MaxWrite;

	private static string? WhatIsWrongWith(in PipelineDescriptor pipeline)
	{
		if (pipeline.Vertex.Source is null || pipeline.Vertex.Label is null)
			return "it has no vertex shader";
		if (pipeline.Fragment.Source is null || pipeline.Fragment.Label is null)
			return "it has no fragment shader";
		if (pipeline.Groups is null)
			return "its Groups are null";
		var none = Array.IndexOf(pipeline.Groups, default);
		if (none >= 0)
			return $"its bind group {none} has no layout";
		if (pipeline.Buffers is null)
			return "its Buffers are null";
		foreach (ref readonly var buffer in pipeline.Buffers.AsSpan())
		{
			if (buffer.Attributes is null)
				return "a vertex buffer of it has no Attributes";
		}
		return null;
	}

	private bool IsRefused(string label)
	{
		if (Refuses is null || !Refuses(label))
			return false;
		Errors.Add(label, "refused by a test");
		return true;
	}
}
