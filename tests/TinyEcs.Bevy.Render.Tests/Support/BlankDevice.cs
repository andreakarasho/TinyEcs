using System.Runtime.CompilerServices;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A device that needs no GPU and draws nothing. Its objects are numbers.</summary>
public sealed class BlankDevice : RenderDevice
{
	private readonly Pass _pass = new();
	private nint _last;

	/// <summary>What was made and not released, with its label.</summary>
	public readonly Dictionary<nint, string> Live = [];

	/// <summary>For each time it was disposed, how many objects were live.</summary>
	public readonly List<int> Disposals = [];

	/// <summary>What was asked of it after it was disposed.</summary>
	public readonly List<string> LateCalls = [];

	public override string GraphicsApi => "unknown";
	public override int MaxTextureSize => Called(8192);

	public override void Dispose()
	{
		DropFrame();
		ReleaseWindow();
		Disposals.Add(Live.Count);
	}

	private T Called<T>(T result, [CallerMemberName] string call = "")
	{
		if (Disposals.Count > 0)
			LateCalls.Add(call);
		return result;
	}

	private nint Make(string label)
	{
		Called(label);
		Live.Add(++_last, label);
		return _last;
	}

	private void Free(nint id) => Assert.True(Live.Remove(Called(id)));

	protected override BufferId MakeBuffer(string label, BufferUsage usage, ulong size) => new(Make(label));
	protected override TextureId MakeTexture(string label, in TextureDescriptor texture) => new(Make(label));
	protected override TextureViewId MakeView(string label, TextureId texture, in ViewDescriptor view) => new(Make(label));
	protected override SamplerId MakeSampler(string label, in SamplerDescriptor sampler) => new(Make(label));
	protected override BindGroupLayoutId MakeLayout(string label, ReadOnlySpan<BindingLayout> bindings) => new(Make(label));
	protected override BindGroupId MakeBindGroup(string label, BindGroupLayoutId layout, ReadOnlySpan<Binding> bindings) => new(Make(label));
	protected override PipelineId MakePipeline(string label, in PipelineDescriptor pipeline) => new(Make(label));

	protected override void Free(BufferId buffer) => Free(buffer.Value);
	protected override void Free(TextureId texture) => Free(texture.Value);
	protected override void Free(TextureViewId view) => Free(view.Value);
	protected override void Free(SamplerId sampler) => Free(sampler.Value);
	protected override void Free(BindGroupLayoutId layout) => Free(layout.Value);
	protected override void Free(BindGroupId group) => Free(group.Value);
	protected override void Free(PipelineId pipeline) => Free(pipeline.Value);

	protected override void Write(BufferId buffer, ulong offset, ReadOnlySpan<byte> data) => Called(0);
	protected override void Write(TextureId texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int bytesPerRow) => Called(0);
	protected override byte[]? Read(TextureId texture, int width, int height) => Called(new byte[width * height * 4]);

	protected override void StartFrame() => Called(0);
	protected override PassEncoder StartPass(string label, in PassDescriptor pass) => Called(_pass);
	protected override void Copy(TextureId from, int x, int y, TextureId to, int width, int height) => Called(0);
	protected override bool Check() => Called(true);
	protected override bool Submit() => Called(true);
	protected override void Drop() => Called(0);

	protected override bool Configure(WindowHandle window, int width, int height, PresentMode mode, out TextureFormat format)
	{
		format = TextureFormat.None;
		return Called(false);
	}

	protected override bool Acquire(out TextureViewId view)
	{
		view = default;
		return Called(false);
	}

	protected override void Present() => Called(0);
	protected override void FreeWindow() => Called(0);

	private sealed class Pass : PassEncoder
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
}
