namespace TinyEcs.Bevy.Render;

/// <summary>What a material does with alpha. The last two are of 3D alone.</summary>
internal enum AlphaKind : byte { Opaque, Mask, Blend, Premultiplied, Add }

/// <summary>What the renderer has to know of a material.</summary>
internal struct MaterialTraits
{
	public AlphaKind Alpha;
	/// <summary>Of a mask.</summary>
	public float Threshold;
	public CullMode Cull;
	/// <summary>Higher is nearer to the camera.</summary>
	public float DepthBias;
	/// <summary>Whether something of it is left out on a mesh without tangents.</summary>
	public bool NeedsTangents;
	/// <summary>Whether it draws the edges of the triangles alone.</summary>
	public bool Lines;
	/// <summary>What of its kind it uses, a bit for each: what is not used is in no shader.</summary>
	public uint Features;
	/// <summary>Whether it shows, bent, the picture of what is behind it.</summary>
	public bool Refracts;

	/// <summary>In 3D: whether it is drawn after all that is solid, each thing by itself, from back to front.</summary>
	public readonly bool IsSorted => Refracts || Alpha is not (AlphaKind.Opaque or AlphaKind.Mask);

	public readonly List<PhaseItem> PhaseOf(ViewPhases phases) => Alpha switch
	{
		AlphaKind.Opaque => phases.Opaque,
		AlphaKind.Mask => phases.AlphaMask,
		_ => phases.Transparent,
	};
}

/// <summary>What 2D and 3D materials do each in their own way.</summary>
internal interface IMaterialKind<T>
{
	static abstract MaterialTraits Traits(in T material);
	static abstract void Bind(in T material, ref BindGroupBuilder builder);
	/// <summary>What <see cref="MaterialTraits.Features"/> define in the shaders. None: they are those of a material without any.</summary>
	static virtual string[] DefinesOf(uint features) => [];
}

/// <summary>What the materials of a type have in common that use the same <see cref="MaterialTraits.Features"/>.</summary>
/// <param name="number">From 0, in the order in which they were made. 0 is of those without any.</param>
/// <param name="names">What they define.</param>
internal sealed class MaterialVariant(int number, string[] names)
{
	public int Number => number;
	public string[] Names => names;
	/// <summary>Of <c>@group(2)</c>.</summary>
	public readonly BindGroupShape Shape = new("material");
	/// <summary>For <see cref="PipelineKey.Defines"/>, by <see cref="AlphaKind"/>.</summary>
	public required int[] Defines { get; init; }
	/// <summary>For <see cref="PipelineKey.VertexLayout"/>; known once a material is ready.</summary>
	public int Layout { get; internal set; } = -1;
	/// <summary>The same without the bind groups after the material's.</summary>
	public int DepthLayout { get; internal set; } = -1;
}

/// <summary>What bends a mesh, as shaders read it: the matrices of joints, a <see cref="MeshInstance"/> each; the <see cref="MorphDifference"/>s; and the lists of the morph targets that are on.</summary>
internal readonly record struct JointBuffers(BufferId Matrices, BufferId Differences, BufferId Lists)
{
	public bool AreThere => Matrices.IsNotNull && Differences.IsNotNull && Lists.IsNotNull;
}

/// <summary>Holds, binds and reports the materials of one type, for what draws with them.</summary>
internal sealed class GpuMaterials<T, TKind> : IDisposable where T : struct where TKind : IMaterialKind<T>
{
	public sealed class Material
	{
		internal uint Generation;
		internal T Value;
		internal bool Changed;
		public MaterialTraits Traits;
		public MaterialVariant Variant = null!;
		/// <summary>Only for a mask.</summary>
		internal BoundGroup Threshold = new();
		internal JointGroup Joints = new();
		internal BoundGroup Bindings = new();

		internal void Dispose()
		{
			Joints.Release();
			Threshold.Dispose();
			Bindings.Dispose();
		}
	}

	/// <summary>The bind group that has the <see cref="JointBuffers"/> beside a threshold.</summary>
	internal sealed class JointGroup
	{
		internal BindGroupId Group;
		/// <summary>Whether the GPU was asked for it, which may have refused.</summary>
		internal bool IsAsked;
		internal RenderDevice? Device;

		internal void Release()
		{
			Device?.Release(Group);
			(Group, IsAsked) = (default, false);
		}
	}

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly BindGroups _bindGroups;
	private readonly GpuImages _images;
	private readonly BindGroupLayoutId _viewLayout;
	private readonly BindGroupLayoutId[] _more;
	private readonly VertexBuffer[] _buffers;
	private readonly BindGroupShape _thresholdShape = new("alpha threshold");
	// Of all that is no mask, so that a pass sets it once.
	private readonly BoundGroup _noThreshold = new();
	private readonly JointGroup _jointsWithoutThreshold = new();
	private BindGroupLayoutId _jointLayout;
	private (JointBuffers Buffers, int Version) _joints;
	private readonly Dictionary<uint, Material> _materials = [];
	private readonly Dictionary<uint, MaterialVariant> _variants = [];

	/// <param name="render">The render app.</param>
	/// <param name="fragment">What the plugin was given; that there is none is reported.</param>
	/// <param name="more">The layouts of the bind groups after the material's, which whoever draws sets.</param>
	/// <param name="buffers">The vertex buffers it is drawn with.</param>
	public GpuMaterials(App render, Handle<Shader> fragment, BindGroupLayoutId[] more, params VertexBuffer[] buffers)
	{
		_device = render.GetResource<RenderDevice>();
		_pipelines = render.GetResource<PipelineCache>();
		_bindGroups = render.GetResource<BindGroups>();
		_images = render.GetResource<GpuImages>();
		_viewLayout = render.GetResource<ViewUniforms>().Layout;
		_more = more;
		_buffers = buffers;
		if (fragment == default)
			_device.Errors.Add(typeof(T).Name, "The plugin of this material has no FragmentShader: nothing with it is drawn.");
	}

	/// <summary>Of <c>@group(0)</c>, where that is not the view of a camera.</summary>
	public BindGroupLayoutId ViewLayout { init => _viewLayout = value; }

	/// <summary>For <see cref="PipelineKey.Defines"/>, by <see cref="AlphaKind"/>: what the shaders of a material get, and <paramref name="more"/>.</summary>
	public int[] AddDefines(params string[] more) =>
	[
		_pipelines.AddDefines([MeshShader.Opaque, .. more]), _pipelines.AddDefines([MeshShader.Mask, .. more]), more.Length == 0 ? 0 : _pipelines.AddDefines(more),
		_pipelines.AddDefines(["PREMULTIPLIED", .. more]), _pipelines.AddDefines(["ADD", .. more]),
	];

	/// <summary>One more, with other bind groups after the material's and other vertex buffers, once a material is ready.</summary>
	/// <param name="variant">Of that material.</param>
	/// <param name="more">The bind groups.</param>
	/// <param name="buffers">The vertex buffers.</param>
	/// <param name="first">Of <c>@group(1)</c>, when that has more than the threshold.</param>
	public int AddLayout(MaterialVariant variant, BindGroupLayoutId[] more, VertexBuffer[] buffers, BindGroupLayoutId first = default)
		=> _pipelines.AddLayout([_viewLayout, first.IsNull ? _thresholdShape.Layout : first, variant.Shape.Layout, .. more], buffers);

	/// <summary>Of <c>@group(1)</c> with the <see cref="JointBuffers"/>, once <see cref="TryBindJoints"/> said yes.</summary>
	public BindGroupLayoutId JointLayout => _jointLayout;

	/// <summary>Goes on when a material appeared, was removed, or has another <see cref="MaterialTraits.Alpha"/>, <see cref="MaterialTraits.Refracts"/> or <see cref="MaterialTraits.NeedsTangents"/>, or a
	/// <see cref="MaterialTraits.DepthBias"/> above 0 where it was not.</summary>
	public uint ListVersion { get; private set; }

	/// <summary>By the index of its handle, for one that is there.</summary>
	public Material this[uint index] => _materials[index];

	/// <summary>False when the material was removed or was not added yet.</summary>
	public bool TryGetAny(Handle<T> handle, out Material material) => _materials.TryGetValue(handle.Index, out material!) && material.Generation == handle.Generation;

	/// <summary>False also while it cannot be drawn.</summary>
	public bool TryGet(Handle<T> handle, out Material material) => TryGetAny(handle, out material) && IsReady(material);

	/// <summary>As <see cref="PipelineCache.TryGet"/>, and names the material in what went wrong.</summary>
	/// <param name="consequence">What becomes of the material then.</param>
	public bool TryGetPipeline(in PipelineKey key, out PipelineId pipeline, string consequence = "Its pipeline could not be made: nothing with this material is drawn.")
	{
		var errors = _device.Errors.Count;
		if (_pipelines.TryGet(key, out pipeline))
			return true;
		NameErrorsSince(errors, consequence);
		return false;
	}

	/// <summary>Sets <c>@group(1)</c> and <c>@group(2)</c>.</summary>
	/// <param name="pass">The pass.</param>
	/// <param name="material">One that is ready.</param>
	/// <param name="withJoints">Whether the first has the <see cref="JointBuffers"/>.</param>
	/// <param name="first">The first, when it is another one.</param>
	public void Set(PassState pass, Material material, bool withJoints = false, BindGroupId first = default)
	{
		pass.SetBindGroup(1, first.IsNotNull ? first : withJoints ? JointsOf(material).Group : ThresholdOf(material).Group);
		pass.SetBindGroup(2, material.Bindings.Group);
	}

	/// <summary>In each frame before <see cref="TryBindJoints"/>: lets go of the bind groups with an older buffer.</summary>
	/// <param name="buffers">None where there is nothing.</param>
	/// <param name="version">Another one when a buffer is.</param>
	public void UseJoints(JointBuffers buffers, int version)
	{
		if (_joints.Version == version)
			return;
		_joints = (buffers, version);
		_jointsWithoutThreshold.Release();
		foreach (var material in _materials.Values)
			material.Joints.Release();
	}

	/// <summary>
	/// Whether a material that is ready can be drawn with the buffers of <see cref="UseJoints"/>. Makes the bind group when it is asked first: not on a thread. What the GPU refuses is
	/// reported, and asked for again with the next buffers.
	/// </summary>
	public bool TryBindJoints(Material material)
	{
		var joints = JointsOf(material);
		if (joints.IsAsked || !_joints.Buffers.AreThere)
			return joints.Group.IsNotNull;
		const string Label = "alpha threshold and joints";
		(joints.IsAsked, joints.Device) = (true, _device);
		var (errors, threshold) = (_device.Errors.Count, ThresholdOf(material));
		if (_jointLayout.IsNull)
		{
			_jointLayout = _device.CreateLayout(Label,
			[
				new(0, BindingKind.Uniform, ShaderStages.Vertex | ShaderStages.Fragment, threshold.UniformSize),
				new(1, BindingKind.Storage, ShaderStages.Vertex), new(2, BindingKind.Storage, ShaderStages.Vertex), new(3, BindingKind.Storage, ShaderStages.Vertex),
			]);
		}
		if (_jointLayout.IsNotNull)
		{
			joints.Group = _device.CreateBindGroup(Label, _jointLayout,
			[
				new(0, threshold.Page!.Buffer, (ulong)threshold.Offset, (ulong)threshold.UniformSize),
				new(1, _joints.Buffers.Matrices), new(2, _joints.Buffers.Differences), new(3, _joints.Buffers.Lists),
			]);
		}
		NameErrorsSince(errors, "The GPU refused the matrices of joints and the morph targets for it: what has it and is bent is not drawn.");
		return joints.Group.IsNotNull;
	}

	public void Prepare(ExtractedAssets<T> extracted)
	{
		foreach (var handle in extracted.Removed)
		{
			if (!_materials.Remove(handle.Index, out var material))
				continue;
			material.Dispose();
			ListVersion++;
		}
		for (var i = 0; i < extracted.Changed.Count; i++)
		{
			var handle = extracted.Changed[i];
			if (!_materials.TryGetValue(handle.Index, out var material))
				_materials.Add(handle.Index, material = new());
			if (material.Generation != handle.Generation)
				ListVersion++;
			(material.Generation, material.Value, material.Changed) = (handle.Generation, extracted.Values[i], true);
		}

		// The others too: what is bound for an image keeps its old texture alive, and one that was missing may be there now.
		foreach (var material in _materials.Values)
		{
			if (material.Changed || !material.Bindings.IsCurrent(_images))
				Bind(material);
		}
	}

	public void Dispose()
	{
		foreach (var material in _materials.Values)
			material.Dispose();
		_materials.Clear();
		_jointsWithoutThreshold.Release();
		_device.Release(_jointLayout);
		_jointLayout = default;
		_noThreshold.Dispose();
		_thresholdShape.Dispose();
		foreach (var variant in _variants.Values)
			variant.Shape.Dispose();
	}

	private MaterialVariant VariantOf(uint features)
	{
		if (_variants.TryGetValue(features, out var variant))
			return variant;
		var names = features == 0 ? [] : TKind.DefinesOf(features);
		_variants.Add(features, variant = new(_variants.Count, names) { Defines = AddDefines(names) });
		return variant;
	}

	private BoundGroup ThresholdOf(Material material) => material.Traits.Alpha == AlphaKind.Mask ? material.Threshold : _noThreshold;

	private JointGroup JointsOf(Material material) => material.Traits.Alpha == AlphaKind.Mask ? material.Joints : _jointsWithoutThreshold;

	/// <summary>Whether it can be drawn: not while an image of it is missing.</summary>
	public bool IsReady(Material material) => ThresholdOf(material).Group.IsNotNull && material.Bindings.Group.IsNotNull;

	// Once a frame at most for each: a second write would change what the first one is used for too.
	private void Bind(Material material)
	{
		material.Changed = false;
		var (errors, misuses) = (_device.Errors.Count, _images.Misuses);
		try
		{
			var before = material.Traits;
			material.Traits = TKind.Traits(material.Value);
			if ((before.Alpha, before.Refracts, before.NeedsTangents, before.DepthBias > 0) != (material.Traits.Alpha, material.Traits.Refracts, material.Traits.NeedsTangents, material.Traits.DepthBias > 0))
				ListVersion++;
			var variant = VariantOf(material.Traits.Features);
			if (material.Variant != variant)
			{
				// What it has fits the bindings of the old one.
				material.Bindings.Dispose();
				material.Bindings = new();
				material.Variant = variant;
			}
			var threshold = ThresholdOf(material);
			if (threshold != _noThreshold || threshold.Group.IsNull)
			{
				var builder = _bindGroups.Begin();
				builder.Uniform(0, material.Traits.Threshold);
				_bindGroups.End(_thresholdShape, threshold);
			}

			var bindings = _bindGroups.Begin();
			TKind.Bind(material.Value, ref bindings);
			_bindGroups.End(variant.Shape, material.Bindings);
		}
		catch (Exception e)
		{
			_device.Errors.Add(typeof(T).Name, e);
			// A new one, with no images: it is not tried again before the material changes.
			material.Bindings.Dispose();
			material.Bindings = new();
			return;
		}
		// A cube as its texture is no refusal, and was reported with the name of the image.
		NameErrorsSince(errors + _images.Misuses - misuses, "The GPU refused what it binds: it is not drawn.");

		if (material.Variant.Layout >= 0 || !IsReady(material))
			return;
		material.Variant.DepthLayout = AddLayout(material.Variant, [], _buffers);
		material.Variant.Layout = AddLayout(material.Variant, _more, _buffers);
	}

	// What the GPU refuses is reported under the label of the object. This adds which material it was for.
	private void NameErrorsSince(int count, string message)
	{
		if (_device.Errors.Count != count)
			_device.Errors.Add(typeof(T).Name, message);
	}
}
