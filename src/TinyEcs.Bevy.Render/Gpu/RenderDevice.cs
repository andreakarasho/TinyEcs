using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// A GPU: what all drawing is made with. A class that derives from it draws with one graphics library. The public methods look at what they
/// are given and call the protected ones, which get no object that is none, no pass or copy outside of a frame, and one pass at a time.
/// <para>What an implementation promises:</para>
/// <list type="number">
/// <item>Nothing throws, or ends the process, for a mistake in what is drawn. It is added to <see cref="Errors"/> under the label of the object
/// or pass, and the call returns none or false. A write has no label: what is wrong with it is not reported under that of an object. A lost
/// device sets <see cref="RenderErrors.Lost"/> with its reason, at the latest in the next <see cref="BeginFrame"/>, <see cref="SubmitFrame"/> or
/// <see cref="DropFrame"/>, and in <see cref="CheckFrame"/> while nothing was wrong in its frame.</item>
/// <item>An object that is refused is reported before the call that makes it returns: callers take a smaller buffer then, or learn which material is wrong.
/// To find mistakes in draws is best effort: a library that cannot tell says true in <see cref="CheckFrame"/> and <see cref="SubmitFrame"/>.</item>
/// <item>A view keeps its texture alive, and a bind group everything it was made with, however long it lives. Anything else may be released once the pass
/// that used it has ended, also before the frame is submitted: the implementation keeps it until the GPU is done.</item>
/// <item>With a library that records, a dropped frame changes nothing in the targets. One that draws at once may leave a part of it there: the next frame clears
/// or draws over it, except in an image that nothing draws to any more.</item>
/// <item>What was written stays written when the frame is dropped: assets are sent once. What never was is zero.</item>
/// <item>Depth is 1 near and 0 far. Clip space is that of WebGPU: y up, z from 0 to 1. Texture coordinates, viewports and scissors start at the top left.</item>
/// <item>Depth that a pass keeps (<see cref="PassDescriptor.KeepDepth"/>) can be read by the later passes of the frame, and the same layer be drawn and read again after that. With
/// <see cref="CanPrepass"/> a later pass also goes on with it (<see cref="PassDescriptor.LoadDepth"/>), before or after it is read.</item>
/// <item>What a dispatch wrote is read by the later ones of the frame, also in the same pass, and by its later passes. With <see cref="CanDrawIndirect"/> that goes for buffers too:
/// a later pass reads them as the numbers of its indirect draws and as vertex buffers, and what the CPU wrote before is there for the dispatch. A library that does not keep track of who writes
/// has to put its barriers there itself.</item>
/// <item>After it is warm, a frame allocates nothing.</item>
/// </list>
/// <para>What callers promise:</para>
/// <list type="number">
/// <item>No call with an object that is none, but for a release or a write, which do nothing then, <see cref="CreateView"/>, which gives none, and
/// <see cref="ReadTexture"/>, which gives null. Others are reported.</item>
/// <item>Nothing that was set in a pass is released before the pass ends.</item>
/// <item>No pass is given a texture that it draws into, but for another level or layer of it.</item>
/// <item>No dispatch reads a texture that it writes, also not another level of it, or writes one level of it through two bindings. A buffer that it writes is at one binding of it only, also when
/// the parts are different ones.</item>
/// <item>The numbers of an indirect draw, and the vertex buffers that it reads, were last written by the CPU, or by an earlier dispatch of the same frame: a frame before it may have been dropped.</item>
/// <item>Depth is loaded, or read as a <see cref="BindingKind.DepthTexture"/> or <see cref="BindingKind.MultisampledDepthTexture"/>, only after a pass of the same frame kept it.</item>
/// <item>A buffer or texture is not written after a command that uses it was recorded in the same frame: some libraries draw at once.</item>
/// <item>All calls come from the thread that updates the app, but for <see cref="RenderErrors.Add(string, string)"/> of <see cref="Errors"/>, which may come from any.</item>
/// </list>
/// </summary>
public abstract class RenderDevice : IDisposable
{
	/// <summary>For tests: whether the GPU is to refuse the buffer, texture, view, sampler or bind group with this label.</summary>
	internal Func<string, bool>? Refuses;

	/// <summary>The most bytes of one write: a span has no more. Less for tests.</summary>
	internal int MaxWrite = int.MaxValue;

	/// <summary>What is reported when <see cref="CanWrite"/> says no.</summary>
	internal const string TooLarge = "its data is larger than 2 GB";

	private const string TwoTargets = "it has a second target, which this GPU cannot draw into";
	private const string Computes = "it computes, which this GPU cannot";

	/// <summary>What is reported for an indirect draw when <see cref="DrawsIndirectly"/> says no.</summary>
	internal const string NoIndirect = "it draws indirectly, which this GPU cannot";

	private readonly RefusedPass _refused = new();
	private readonly RefusedComputePass _refusedCompute = new();
	private FrameEncoder? _open;
	private bool _isInFrame, _isWrong, _isChecked, _hasWindow, _isDisposed;

	/// <summary>What went wrong; the game is told after each frame.</summary>
	public RenderErrors Errors { get; } = new();

	/// <summary>The graphics API in use, such as "Vulkan" or "DX12"; "unknown" when it cannot be told.</summary>
	public abstract string GraphicsApi { get; }

	/// <summary>The largest width or height of a texture.</summary>
	public abstract int MaxTextureSize { get; }

	/// <summary>The largest buffer that it makes and that shaders read, in bytes. 128 MiB unless the implementation says otherwise, which is what WebGPU promises; it stays the same.</summary>
	public virtual ulong MaxBufferSize => 128 << 20;

	/// <summary>Whether it can make pipelines with <see cref="PipelineDescriptor.ClampsDepth"/>. False unless the implementation says otherwise; it stays the same.</summary>
	public virtual bool CanClampDepth => false;

	/// <summary>Whether shaders can read a <see cref="ViewKind.CubeArray"/>. False unless the implementation says otherwise; it stays the same. Without it point lights cast no shadows, and there are no reflection probes.</summary>
	public virtual bool CanReadCubeArrays => false;

	/// <summary>
	/// Whether it can do what a prepass needs: a second colour target of another format; depth that is kept in a pass with colours, that a later pass loads and shaders
	/// read; shaders that load single samples of a texture; and <see cref="TextureFormat.Rg16Float"/> and <see cref="TextureFormat.Rgb10a2Unorm"/> as targets, all of it with
	/// 4 samples too. False unless the implementation says otherwise; it stays the same. Without it the renderer asks none of this of it.
	/// Only <see cref="PassDescriptor.Second"/> and <see cref="PipelineDescriptor.SecondFormat"/> are refused then. All the rest reaches the device: ask this before you use it.
	/// </summary>
	public virtual bool CanPrepass => false;

	/// <summary>
	/// Whether it has compute shaders: with workgroups of 8 x 8, and up to four textures that one dispatch writes, in <see cref="TextureFormat.R32Float"/> or <see cref="TextureFormat.R32Uint"/>,
	/// which may be levels of one texture. False unless the implementation says otherwise; it stays the same. Without it none of this is asked of it. One that says so overrides
	/// <see cref="MakeComputePipeline"/>, <see cref="Free(ComputePipelineId)"/> and <see cref="StartComputePass"/>.
	/// </summary>
	public virtual bool CanCompute => false;

	/// <summary>
	/// Whether shaders can say what is drawn: compute shaders that write buffers (<see cref="BindingKind.StorageWrite"/>), with up to eight storage buffers in one shader, those that it only reads
	/// among them; and draws whose numbers are read from a buffer, many in one call, each with a first index, a base vertex and a first instance of its own, which <c>@builtin(vertex_index)</c> and
	/// <c>@builtin(instance_index)</c> have in them as in a direct draw. It needs <see cref="CanCompute"/>: without that it counts as false, so ask both. False unless the implementation says otherwise; it stays
	/// the same. Without it none of this is asked of it. One that says so overrides <see cref="PassEncoder.RecordDrawIndexedIndirect"/>.
	/// </summary>
	public virtual bool CanDrawIndirect => false;

	/// <summary>
	/// Whether fragment shaders can write buffers too (<see cref="BindingKind.StorageWrite"/>), with atomics, up to eight storage buffers in one shader, and what one pass wrote there for the next. False
	/// unless the implementation says otherwise; it stays the same. Without it nothing puts what is transparent in order.
	/// </summary>
	public virtual bool CanWriteInFragments => false;

	/// <summary>Whether it can make pipelines with <see cref="PipelineDescriptor.Lines"/>. False unless the implementation says otherwise; it stays the same. Without it there are no wireframes.</summary>
	public virtual bool CanDrawLines => false;

	/// <summary>
	/// Whether it holds on to several windows, and draws to one after the other, each in a frame of its own. Then <see cref="ConfigureWindow"/> with another window leaves the ones before as they are, until
	/// <see cref="ReleaseWindow(WindowHandle)"/>. False unless the implementation says otherwise; it stays the same. Without it the renderer draws to the primary window alone. One that says so overrides
	/// <see cref="FreeWindow(WindowHandle)"/>.
	/// </summary>
	public virtual bool CanDrawToWindows => false;

	/// <summary>What <see cref="CanDrawIndirect"/> counts as.</summary>
	internal bool DrawsIndirectly => CanCompute && CanDrawIndirect;

	/// <summary>Makes a buffer. None when it was refused, as for all that is made here: that was reported under its label.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="usage">All that it is for.</param>
	/// <param name="size">In bytes.</param>
	public BufferId CreateBuffer(string label, BufferUsage usage, ulong size)
	{
		ThrowIfDisposed();
		return IsRefused(label) ? default : MakeBuffer(label, usage, size);
	}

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
		ThrowIfDisposed();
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
	{
		ThrowIfDisposed();
		if (texture.IsNull || IsRefused(label))
			return default;
		if (view.Layer < 0)
			Errors.Add(label, $"it is of the layer {view.Layer}");
		else if (view.Kind == ViewKind.CubeArray && !CanReadCubeArrays)
			Errors.Add(label, "it shows cubes, which this GPU cannot read");
		else
			return MakeView(label, texture, view);
		return default;
	}

	/// <summary>Makes a sampler.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="sampler">What to make.</param>
	public SamplerId CreateSampler(string label, in SamplerDescriptor sampler)
	{
		ThrowIfDisposed();
		return IsRefused(label) ? default : MakeSampler(label, sampler);
	}

	/// <summary>Makes the layout of bind groups. Layouts with the same bindings are interchangeable: a group made with one fits a pipeline made with another.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="bindings">What they have.</param>
	public BindGroupLayoutId CreateLayout(string label, ReadOnlySpan<BindingLayout> bindings)
	{
		ThrowIfDisposed();
		foreach (ref readonly var binding in bindings)
		{
			var mistake = binding.Size < 0 ? $"has the size {binding.Size}"
				: binding.Kind is BindingKind.DepthCubeArray or BindingKind.CubeTextureArray && !CanReadCubeArrays ? "is of cubes, which this GPU cannot read"
				: binding.Kind == BindingKind.StorageTexture && binding.Format == TextureFormat.None ? "is a storage texture without a format"
				: null;
			if (mistake is null)
				continue;
			Errors.Add(label, $"its binding {binding.Slot} {mistake}");
			return default;
		}
		return MakeLayout(label, bindings);
	}

	/// <summary>Makes a bind group. None as well, with an error, without a layout or with nothing at a binding.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="layout">Its layout.</param>
	/// <param name="bindings">What is in it, all that the layout has.</param>
	public BindGroupId CreateBindGroup(string label, BindGroupLayoutId layout, ReadOnlySpan<Binding> bindings)
	{
		ThrowIfDisposed();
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
		ThrowIfDisposed();
		if (WhatIsWrongWith(pipeline) is not { } wrong)
			return MakePipeline(label, pipeline);
		Errors.Add(label, wrong);
		return default;
	}

	/// <summary>Makes a pipeline with a compute shader. None as well, with an error, when a layout is none, and without <see cref="CanCompute"/>. A shader that does not compile is reported under its label.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="pipeline">What to make.</param>
	public ComputePipelineId CreateComputePipeline(string label, in ComputePipelineDescriptor pipeline)
	{
		ThrowIfDisposed();
		var wrong = !CanCompute ? Computes
			: pipeline.Shader.Source is null || pipeline.Shader.Label is null ? "it has no compute shader"
			: WhatIsWrongWith(pipeline.Groups);
		if (wrong is null)
			return MakeComputePipeline(label, pipeline);
		Errors.Add(label, wrong);
		return default;
	}

	/// <summary>Lets go of a buffer; of none it does nothing.</summary>
	public void Release(BufferId buffer)
	{
		if (buffer.IsNotNull && !_isDisposed)
			Free(buffer);
	}

	/// <summary>Lets go of a texture; of none it does nothing.</summary>
	public void Release(TextureId texture)
	{
		if (texture.IsNotNull && !_isDisposed)
			Free(texture);
	}

	/// <summary>Lets go of a view; of none it does nothing.</summary>
	public void Release(TextureViewId view)
	{
		if (view.IsNotNull && !_isDisposed)
			Free(view);
	}

	/// <summary>Lets go of a sampler; of none it does nothing.</summary>
	public void Release(SamplerId sampler)
	{
		if (sampler.IsNotNull && !_isDisposed)
			Free(sampler);
	}

	/// <summary>Lets go of a layout; of none it does nothing.</summary>
	public void Release(BindGroupLayoutId layout)
	{
		if (layout.IsNotNull && !_isDisposed)
			Free(layout);
	}

	/// <summary>Lets go of a bind group; of none it does nothing.</summary>
	public void Release(BindGroupId group)
	{
		if (group.IsNotNull && !_isDisposed)
			Free(group);
	}

	/// <summary>Lets go of a pipeline; of none it does nothing.</summary>
	public void Release(PipelineId pipeline)
	{
		if (pipeline.IsNotNull && !_isDisposed)
			Free(pipeline);
	}

	/// <summary>Lets go of a pipeline with a compute shader; of none it does nothing.</summary>
	public void Release(ComputePipelineId pipeline)
	{
		if (pipeline.IsNotNull && !_isDisposed)
			Free(pipeline);
	}

	/// <summary>Writes into a buffer; into none it does nothing.</summary>
	/// <param name="buffer">The buffer.</param>
	/// <param name="offset">Where, in bytes: a multiple of 4.</param>
	/// <param name="data">What. Its length is a multiple of 4.</param>
	public void WriteBuffer(BufferId buffer, ulong offset, ReadOnlySpan<byte> data)
	{
		if (buffer.IsNotNull && !_isDisposed)
			Write(buffer, offset, data);
	}

	/// <summary>Writes a rectangle of the first level of one layer of a texture; into none, or an empty one, it does nothing.</summary>
	/// <param name="texture">The texture.</param>
	/// <param name="x">Left edge.</param>
	/// <param name="y">Upper edge.</param>
	/// <param name="width">Width.</param>
	/// <param name="height">Height.</param>
	/// <param name="data">The rows, from the top; the last one may end with its last pixel.</param>
	/// <param name="bytesPerRow">Bytes from one row to the next.</param>
	/// <param name="layer">The layer.</param>
	public void WriteTexture(TextureId texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int bytesPerRow, int layer = 0)
	{
		if (texture.IsNull || width == 0 || height == 0 || _isDisposed)
			return;
		if (bytesPerRow == 0)
			Errors.Add("texture", "it was written with 0 bytes per row");
		else if (layer < 0)
			Errors.Add("texture", $"it was written to the layer {layer}");
		else
			Write(texture, x, y, width, height, data, bytesPerRow, layer);
	}

	/// <summary>The pixels of the first level of a texture with four bytes for each: rows from the top, without gaps. Waits for the GPU. Null when it gave none, was lost, or has no room for them.</summary>
	/// <param name="texture">One with <see cref="TextureUsage.CopySource"/>.</param>
	/// <param name="width">Its width.</param>
	/// <param name="height">Its height.</param>
	public byte[]? ReadTexture(TextureId texture, int width, int height)
		=> CanRead(texture, width, height) ? Read(texture, width, height) : null;

	/// <summary>As <see cref="ReadTexture"/>, without waiting for the GPU: ask what it gives in later frames. The pixels are those of now. Not within a frame.</summary>
	/// <returns>Never null: one that has ended without pixels when it could not begin.</returns>
	public TextureRead BeginReadTexture(TextureId texture, int width, int height)
		=> CanRead(texture, width, height) ? BeginRead(texture, width, height) : new EndedRead(null);

	private bool CanRead(TextureId texture, int width, int height)
		=> texture.IsNotNull && width > 0 && height > 0 && !_isDisposed && Errors.Lost is null && (long)width * height * 4 <= Array.MaxLength;

	/// <summary>Begins a frame: what is recorded goes to the GPU with <see cref="SubmitFrame"/>. A device that was lost says so here.</summary>
	public void BeginFrame()
	{
		ThrowIfDisposed();
		if (_isInFrame)
			Errors.Add("frame", "it began before the last one was submitted or dropped");
		DropFrame();
		PresentWindow(); // of an earlier frame: one that is held in a frame is then always its own
		(_isInFrame, _isWrong) = (true, false);
		StartFrame();
	}

	/// <summary>Begins a pass over one colour target or two, or over a depth buffer alone. The caller ends it before the next one begins.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <param name="pass">What it draws into.</param>
	/// <returns>Never null: one that records nothing when it could not begin, which was reported.</returns>
	public PassEncoder BeginPass(string label, in PassDescriptor pass)
	{
		var mistake = WhyNoPassBegins()
			?? ((pass.KeepDepth || pass.LoadDepth) && pass.Depth.IsNull ? "its depth buffer is none"
			: pass.Target.IsNull && !pass.KeepDepth ? "its target is none"
			: pass.Target.IsNull && pass.Resolve.IsNotNull ? "it resolves, but its target is none"
			: pass.Target.IsNull && pass.Second.IsNotNull ? "it has a second target, but its first is none"
			: pass.Second.IsNotNull && !CanPrepass ? TwoTargets
			: null);
		var encoder = mistake is null ? StartPass(label, pass) : _refused;
		Open(encoder, label, mistake);
		return encoder;
	}

	/// <summary>Begins a pass that draws nothing and runs compute shaders. The caller ends it before the next one of either kind begins.</summary>
	/// <param name="label">Names it in errors.</param>
	/// <returns>Never null: one that records nothing when it could not begin, as without <see cref="CanCompute"/>, which was reported.</returns>
	public ComputeEncoder BeginComputePass(string label)
	{
		var mistake = WhyNoPassBegins() ?? (CanCompute ? null : Computes);
		var encoder = mistake is null ? StartComputePass(label) : _refusedCompute;
		Open(encoder, label, mistake);
		return encoder;
	}

	private string? WhyNoPassBegins() => !_isInFrame ? "it began outside of a frame" : _open is not null ? "it began before the last one ended" : null;

	private void Open(FrameEncoder encoder, string label, string? mistake)
	{
		encoder.Open(this, label);
		if (mistake is null)
			_open = encoder;
		else
			encoder.Refuse(mistake);
	}

	/// <summary>Records a copy to the top left of another texture, between two passes. An empty one does nothing.</summary>
	/// <param name="from">One with <see cref="TextureUsage.CopySource"/>.</param>
	/// <param name="x">Left edge in it.</param>
	/// <param name="y">Upper edge in it.</param>
	/// <param name="to">One with <see cref="TextureUsage.CopyTarget"/> and the same format; <see cref="TextureFormat.Rgba8Unorm"/> and <see cref="TextureFormat.Rgba8UnormSrgb"/> count as the same, and the bytes stay as they are. Another one than <paramref name="from"/>.</param>
	/// <param name="width">Width.</param>
	/// <param name="height">Height.</param>
	public void CopyTexture(TextureId from, int x, int y, TextureId to, int width, int height)
	{
		if (!_isInFrame || _open is not null)
			AddMistake("texture", "it was copied in a pass or outside of a frame");
		else if (from.IsNull || to.IsNull)
			AddMistake("texture", "it was copied from or to one that is none");
		else if (width > 0 && height > 0)
			Copy(from, x, y, to, width, height);
	}

	/// <summary>Whether all that was recorded so far is good and the device is there; else the frame is dropped. More may be recorded after it.</summary>
	public bool CheckFrame()
	{
		if (!_isInFrame)
			return false;
		EndOpenPass();
		_isWrong = _isWrong || !Check();
		return _isChecked = !_isWrong;
	}

	/// <summary>Sends the frame to the GPU, all at once. False when something in it was wrong, which was reported: then it is dropped.</summary>
	public bool SubmitFrame()
	{
		if (!_isInFrame)
			return false;
		EndOpenPass();
		if (_isWrong)
		{
			DropFrame();
			return false;
		}
		_isInFrame = _isChecked = false;
		return Submit();
	}

	/// <summary>Drops what was recorded in the frame. After <see cref="SubmitFrame"/> it does nothing.</summary>
	public void DropFrame()
	{
		if (!_isInFrame)
			return;
		_open?.Close();
		_isInFrame = _isChecked = false;
		Drop();
	}

	/// <summary>Makes ready to draw to a window of that size; the same one again costs nothing. False when it cannot be drawn to, and unless
	/// <see cref="CheckFrame"/> was true in this frame.</summary>
	/// <param name="window">The window, which exists. Another one than before lets go of that, unless the device <see cref="CanDrawToWindows"/>. What follows is about this one.</param>
	/// <param name="width">In pixels.</param>
	/// <param name="height">In pixels.</param>
	/// <param name="mode">Whether it waits for the screen.</param>
	/// <param name="format">Gets the format of the views that <see cref="AcquireWindow"/> gives.</param>
	public bool ConfigureWindow(WindowHandle window, int width, int height, PresentMode mode, out TextureFormat format)
	{
		PresentWindow();
		format = TextureFormat.None;
		if (!_isChecked || window.System == WindowSystem.None || width <= 0 || height <= 0)
			return false;
		if (Math.Max(width, height) <= MaxTextureSize)
			return Configure(window, width, height, mode, out format);
		Errors.Add("window", $"it is larger than the {MaxTextureSize} pixels on a side that this GPU can draw to");
		return false;
	}

	/// <summary>Gives the view that the window shows next. False without an error when there is none in this frame, as while
	/// it is being resized, and as for <see cref="ConfigureWindow"/>, which comes first.</summary>
	/// <param name="view">Gets the view, as large as the window. It is the device's, until <see cref="PresentWindow"/>. Until then, this, <see cref="ConfigureWindow"/> and
	/// <see cref="ReleaseWindow()"/> give it back as that does, which in the same frame is a mistake.</param>
	public bool AcquireWindow(out TextureViewId view)
	{
		PresentWindow();
		view = default;
		return _hasWindow = _isChecked && Acquire(out view);
	}

	/// <summary>Shows what was drawn to the view of <see cref="AcquireWindow"/>. It comes after <see cref="SubmitFrame"/> or <see cref="DropFrame"/>, for each view, also when
	/// the frame was not sent: then the window shows an older picture. Before them it is a mistake, for which the frame is dropped.</summary>
	public void PresentWindow()
	{
		if (!_hasWindow)
			return;
		if (_isInFrame)
		{
			const string mistake = "the view of the window was given back before the frame was submitted or dropped";
			if (_open is not null)
				_open.Refuse(mistake);
			else
				AddMistake("window", mistake);
			DropFrame();
		}
		_hasWindow = false;
		Present();
	}

	/// <summary>Lets go of the window, before it is closed, and of all of them when there are several. It can be configured again.</summary>
	public void ReleaseWindow()
	{
		PresentWindow();
		if (!_isDisposed)
			FreeWindow();
	}

	/// <summary>Lets go of one window, before it is closed, and keeps the others. Without <see cref="CanDrawToWindows"/> it is the same as <see cref="ReleaseWindow()"/>.</summary>
	/// <param name="window">What <see cref="ConfigureWindow"/> got. One that it never got does nothing.</param>
	public void ReleaseWindow(WindowHandle window)
	{
		PresentWindow();
		if (_isDisposed)
			return;
		if (CanDrawToWindows)
			FreeWindow(window);
		else
			FreeWindow();
	}

	/// <summary>Drops the frame, lets go of the window and closes the device; a second time it does nothing. What was made with it is released before. Afterwards
	/// the <c>Create</c> methods and <see cref="BeginFrame"/> throw an <see cref="ObjectDisposedException"/>, and the rest does nothing, as outside of a frame. <see cref="GraphicsApi"/> and <see cref="MaxTextureSize"/> stay as they were.</summary>
	public void Dispose()
	{
		if (_isDisposed)
			return;
		DropFrame();
		ReleaseWindow();
		_isDisposed = true;
		Close();
	}

	/// <summary>Makes what <see cref="CreateBuffer(string, BufferUsage, ulong)"/> gives. None when it is refused, after adding that to <see cref="Errors"/>; the same for all of these.</summary>
	protected abstract BufferId MakeBuffer(string label, BufferUsage usage, ulong size);

	/// <summary>Makes what <see cref="CreateTexture"/> gives. It has a format.</summary>
	protected abstract TextureId MakeTexture(string label, in TextureDescriptor texture);

	/// <summary>Makes what <see cref="CreateView"/> gives. The texture is never none, the layer never negative, and the kind one that the GPU can read.</summary>
	protected abstract TextureViewId MakeView(string label, TextureId texture, in ViewDescriptor view);

	/// <summary>Makes what <see cref="CreateSampler"/> gives.</summary>
	protected abstract SamplerId MakeSampler(string label, in SamplerDescriptor sampler);

	/// <summary>Makes what <see cref="CreateLayout"/> gives. It has cubes only when the GPU can read them, and each storage texture has a format.</summary>
	protected abstract BindGroupLayoutId MakeLayout(string label, ReadOnlySpan<BindingLayout> bindings);

	/// <summary>Makes what <see cref="CreateBindGroup"/> gives. There is a layout, and something at each binding.</summary>
	protected abstract BindGroupId MakeBindGroup(string label, BindGroupLayoutId layout, ReadOnlySpan<Binding> bindings);

	/// <summary>Makes what <see cref="CreatePipeline"/> gives. Nothing of it is null, but for a fragment shader that is none, and no layout is none. It has a second format only with <see cref="CanPrepass"/>.</summary>
	protected abstract PipelineId MakePipeline(string label, in PipelineDescriptor pipeline);

	/// <summary>Makes what <see cref="CreateComputePipeline"/> gives. Only with <see cref="CanCompute"/>. Nothing of it is null, and no layout is none.</summary>
	protected virtual ComputePipelineId MakeComputePipeline(string label, in ComputePipelineDescriptor pipeline) => default;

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

	/// <summary>Lets go of a pipeline with a compute shader.</summary>
	protected virtual void Free(ComputePipelineId pipeline) { }

	/// <summary>Does what <see cref="WriteBuffer"/> says. The buffer is never none.</summary>
	protected abstract void Write(BufferId buffer, ulong offset, ReadOnlySpan<byte> data);

	/// <summary>Does what <see cref="WriteTexture"/> says. The texture is never none, the rectangle never empty, and the layer never negative.</summary>
	protected abstract void Write(TextureId texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int bytesPerRow, int layer);

	/// <summary>Does what <see cref="ReadTexture"/> says. The texture is never none, and the size never empty.</summary>
	protected abstract byte[]? Read(TextureId texture, int width, int height);

	/// <summary>Does what <see cref="BeginReadTexture"/> says, for the same textures as <see cref="Read"/>. Without an override it waits for the GPU after all.</summary>
	protected virtual TextureRead BeginRead(TextureId texture, int width, int height) => new EndedRead(Read(texture, width, height));

	/// <summary>Does what <see cref="BeginFrame"/> says. No frame has begun.</summary>
	protected abstract void StartFrame();

	/// <summary>Does what <see cref="BeginPass"/> says: in a frame, with no pass open, and with a target or a depth buffer that is kept. A second target comes only beside a first, and with <see cref="CanPrepass"/>. It may give the same object each time.</summary>
	protected abstract PassEncoder StartPass(string label, in PassDescriptor pass);

	/// <summary>Does what <see cref="BeginComputePass"/> says: in a frame, with no pass open, and with <see cref="CanCompute"/>. It may give the same object each time.</summary>
	protected virtual ComputeEncoder StartComputePass(string label) => _refusedCompute;

	/// <summary>Does what <see cref="CopyTexture"/> says: in a frame, with no pass open. No texture is none, and the rectangle never empty.</summary>
	protected abstract void Copy(TextureId from, int x, int y, TextureId to, int width, int height);

	/// <summary>Does what <see cref="CheckFrame"/> says: in a frame, with no pass open, in which nothing was wrong so far. It makes a lost device say so. After it was false only <see cref="Drop"/> ends the frame.</summary>
	protected abstract bool Check();

	/// <summary>Does what <see cref="SubmitFrame"/> says: in a frame, with no pass open, in which nothing was wrong so far. It ends the frame also when it is false: it lets go of all that was recorded,
	/// as <see cref="Drop"/> is not called then, and a lost device has said so.</summary>
	protected abstract bool Submit();

	/// <summary>Does what <see cref="DropFrame"/> says: in a frame, with no pass open, and never after <see cref="Submit"/>. The device may be lost, also without having said so: it has said so afterwards.</summary>
	protected abstract void Drop();

	/// <summary>Does what <see cref="ConfigureWindow"/> says. After a <see cref="Check"/> that was true, with a size that a texture can have, and with no view of a window held.</summary>
	protected abstract bool Configure(WindowHandle window, int width, int height, PresentMode mode, out TextureFormat format);

	/// <summary>Does what <see cref="AcquireWindow"/> says, after a <see cref="Check"/> that was true. It may be called without a <see cref="Configure"/> before.</summary>
	protected abstract bool Acquire(out TextureViewId view);

	/// <summary>Does what <see cref="PresentWindow"/> says, once after each <see cref="Acquire"/> that was true, and releases its view. Always outside of a frame, after a
	/// <see cref="Submit"/>, true or false, or a <see cref="Drop"/>, and maybe only before the next frame starts. The device may be lost, also without having said so: when that is why nothing was shown, it has said so afterwards.</summary>
	protected abstract void Present();

	/// <summary>Does what <see cref="ReleaseWindow()"/> says, also when there is none. In a frame or outside of one, with no view of the window held. The device may be lost.</summary>
	protected abstract void FreeWindow();

	/// <summary>Does what <see cref="ReleaseWindow(WindowHandle)"/> says, also for a window that it does not know: as the other one, and only with <see cref="CanDrawToWindows"/>.</summary>
	protected virtual void FreeWindow(WindowHandle window) { }

	/// <summary>Closes the device: the last call that it gets, once, with no frame, pass or window. It may be lost.
	/// <see cref="GraphicsApi"/> and <see cref="MaxTextureSize"/> are still read after it.</summary>
	protected abstract void Close();

	/// <summary>Reports a mistake in what is recorded, for which the frame is not sent.</summary>
	internal void AddMistake(string source, string mistake)
	{
		_isWrong = true;
		Errors.Add(source, mistake);
	}

	/// <summary>A pass has ended.</summary>
	internal void Closed(FrameEncoder pass)
	{
		if (_open == pass)
			_open = null;
	}

	private void EndOpenPass()
	{
		_open?.Refuse("it was not ended");
		_open?.Close();
	}

	/// <summary>Whether <paramref name="count"/> items can be written at once.</summary>
	internal bool CanWrite(int count, int stride) => (long)count * stride <= MaxWrite;

	private string? WhatIsWrongWith(in PipelineDescriptor pipeline)
	{
		if (pipeline.Vertex.Source is null || pipeline.Vertex.Label is null)
			return "it has no vertex shader";
		if ((pipeline.Fragment.Source is null || pipeline.Fragment.Label is null) && (pipeline.Blend != BlendMode.DepthOnly || pipeline.Fragment != default))
			return "it has no fragment shader";
		if (pipeline.Format == TextureFormat.None != (pipeline.Blend == BlendMode.DepthOnly))
			return $"it is for {pipeline.Format} with {pipeline.Blend}";
		if (pipeline.Custom is not null && pipeline.Blend == BlendMode.DepthOnly)
			return "it blends in its own way, but has no colour target";
		if (pipeline.ClampsDepth && !CanClampDepth)
			return "it clamps depth, which this GPU cannot";
		if (pipeline.Lines && !CanDrawLines)
			return "it draws lines, which this GPU cannot";
		if (pipeline.SecondFormat != TextureFormat.None && !CanPrepass)
			return TwoTargets;
		if (WhatIsWrongWith(pipeline.Groups) is { } wrong)
			return wrong;
		if (pipeline.Buffers is null)
			return "its Buffers are null";
		foreach (ref readonly var buffer in pipeline.Buffers.AsSpan())
		{
			if (buffer.Attributes is null)
				return "a vertex buffer of it has no Attributes";
		}
		return null;
	}

	private static string? WhatIsWrongWith(BindGroupLayoutId[]? groups)
	{
		if (groups is null)
			return "its Groups are null";
		var none = Array.IndexOf(groups, default);
		return none >= 0 ? $"its bind group {none} has no layout" : null;
	}

	private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_isDisposed, this);

	private bool IsRefused(string label)
	{
		if (Refuses is null || !Refuses(label))
			return false;
		Errors.Add(label, "refused by a test");
		return true;
	}
}
