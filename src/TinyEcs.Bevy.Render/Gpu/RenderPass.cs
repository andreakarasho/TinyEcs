namespace TinyEcs.Bevy.Render;

/// <summary>
/// A pass over a camera's texture, or for the renderer's own drawers over a shadow map. Its pipelines have <see cref="Format"/>, <see cref="Samples"/> and a
/// Depth32Float buffer in which nearer is greater (1 at the near plane, cleared to 0, or with the depth of the prepass in it when the camera has one), and write colours with
/// premultiplied alpha. <c>@group(0)</c>
/// is bound to the camera's view (<c>#import tinyecs::view</c>), and is so again after each draw: see <see cref="BindView"/>.
/// </summary>
public readonly ref struct RenderPass
{
	/// <summary>Records the draws. Read it in each <see cref="IDrawer.Draw"/>, and set all that you draw with: other drawers use it too.</summary>
	// Whoever gets it may set anything with it.
	public PassEncoder Encoder => State.Forget();
	/// <summary>Binds <c>@group(0)</c> to the camera's view again. What set a group of its own there does this before its <see cref="IDrawer.Draw"/> ends.</summary>
	public void BindView() => State.BindView();

	/// <summary>Format of the colour target.</summary>
	public TextureFormat Format { get; }
	/// <summary>Samples per pixel.</summary>
	public int Samples { get; }

	/// <summary>Records draws without setting what is set already.</summary>
	internal PassState State { get; }

	/// <summary>Whether it has no colour target: its pipelines are <see cref="BlendMode.DepthOnly"/>.</summary>
	internal bool IsDepthOnly => Format == TextureFormat.None;
	/// <summary>For <see cref="PipelineKey.ClampsDepth"/>.</summary>
	internal bool ClampsDepth { get; }
	/// <summary>Whether it is the prepass of a camera, which has a second colour target. Only an <see cref="IPrepassDrawer"/> gets it.</summary>
	internal bool IsPrepass { get; }

	internal RenderPass(PassState state, TextureFormat format, int samples, bool clampsDepth = false, bool isPrepass = false)
	{
		State = state;
		Format = format;
		Samples = samples;
		ClampsDepth = clampsDepth;
		IsPrepass = isPrepass;
	}
}

/// <summary>
/// Resource of the render app: what is set in the camera's pass that is being recorded. Setting it again does nothing.
/// By id, so nothing that was set may be released before the pass ends.
/// </summary>
internal sealed class PassState
{
	private readonly (BindGroupId Group, uint? Offset)[] _groups = new (BindGroupId, uint?)[4];
	private readonly (BufferId Buffer, ulong Offset, ulong? Size)[] _vertices = new (BufferId, ulong, ulong?)[8];
	private (BufferId Buffer, ulong Offset, ulong? Size) _indices;
	private PipelineId _pipeline;
	private PassEncoder _encoder = null!;
	private (BindGroupId Group, uint? Offset) _view;

	/// <summary>How often something was set in this pass.</summary>
	public int Sets { get; private set; }

	/// <summary>Starts with nothing set.</summary>
	public void Begin(PassEncoder encoder)
	{
		_encoder = encoder;
		Sets = 0;
		Forget();
	}

	/// <summary>The encoder, for what may set anything with it.</summary>
	public PassEncoder Forget()
	{
		Array.Clear(_groups);
		Array.Clear(_vertices);
		_indices = default;
		_pipeline = default;
		return _encoder;
	}

	public void SetPipeline(PipelineId pipeline)
	{
		if (IsNew(ref _pipeline, pipeline))
			_encoder.SetPipeline(pipeline);
	}

	/// <param name="offset">Of the uniform with a dynamic offset, when the group has one.</param>
	public void SetBindGroup(int index, BindGroupId group, uint? offset = null)
	{
		if (IsNew(ref _groups[index], (group, offset)))
			_encoder.SetBindGroup(index, group, offset);
	}

	public void SetView(BindGroupId group, uint offset)
	{
		_view = (group, offset);
		BindView();
	}

	public void BindView() => SetBindGroup(0, _view.Group, _view.Offset);

	public void SetVertexBuffer(int slot, BufferId buffer, ulong offset = 0, ulong? size = null)
	{
		if (IsNew(ref _vertices[slot], (buffer, offset, size)))
			_encoder.SetVertexBuffer(slot, buffer, offset, size);
	}

	/// <summary>Sets indices of 32 bits.</summary>
	public void SetIndexBuffer(BufferId buffer, ulong offset = 0, ulong? size = null)
	{
		if (IsNew(ref _indices, (buffer, offset, size)))
			_encoder.SetIndexBuffer(buffer, offset, size);
	}

	public void Draw(int vertices, int instances, int firstInstance) => _encoder.Draw(vertices, instances, firstInstance);

	public void DrawIndexed(int indices, int instances, int firstInstance, int firstIndex, int baseVertex) => _encoder.DrawIndexed(indices, instances, firstInstance, firstIndex, baseVertex);

	public void DrawIndexedIndirect(BufferId draws, ulong offset, int count) => _encoder.DrawIndexedIndirect(draws, offset, count);

	private bool IsNew<T>(ref T set, T value) where T : struct, IEquatable<T>
	{
		if (set.Equals(value))
			return false;
		set = value;
		Sets++;
		return true;
	}
}
