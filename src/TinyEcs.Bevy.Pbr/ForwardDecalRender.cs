using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Resource of the render app: while there is a <see cref="ForwardDecal"/>, keeps the depth of each camera where its main pass can read it.</summary>
internal sealed class SceneDepths : IDisposable
{
	public const string ShaderSource = """
		#ifdef MULTISAMPLED
		@group(0) @binding(0) var depths: texture_depth_multisampled_2d;
		#else
		@group(0) @binding(0) var depths: texture_depth_2d;
		#endif
		@fragment fn fragment(@builtin(position) position: vec4f) -> @location(0) vec4f {
			return vec4f(textureLoad(depths, vec2i(position.xy), 0), 0, 0, 1);
		}
		""";

	/// <summary><c>tinyecs::decal_depth</c>: what the shader of a <see cref="StandardMaterial"/> takes of it.</summary>
	public const string Import = """
		#ifdef SCENE_DEPTH
		@group(3) @binding(21) var tinyecs_scene_depth: texture_2d<f32>;

		// From a point of a decal to what is seen at its pixel, straight on from the camera.
		fn tinyecs_to_scene(world_position: vec3f, pixel: vec2f) -> vec3f {
			let clip = view.clip_from_world * vec4f(world_position, 1);
			let depth = textureLoad(tinyecs_scene_depth, vec2i(pixel), 0).r;
			// The step along the ray at which the depth, z over w, is what it is there. Along the ray w and z change evenly.
			let ray = -tinyecs_to_camera(world_position);
			let change = view.clip_from_world * vec4f(ray, 0);
			let slope = change.z - depth * change.w;
			return ray * clamp(select((depth * clip.w - clip.z) / slope, 1e9, slope == 0), -1e9, 1e9);
		}
		#endif
		""";

	private const TextureFormat Format = TextureFormat.R32Float;

	private readonly record struct Copy(int Width, int Height, TextureId Texture, TextureViewId View);

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly PipelineKey _pipeline, _pipelineMultisampled;
	private readonly List<Copy> _copies = [];
	private BindGroupLayoutId _layout, _layoutMultisampled;

	private SceneDepths(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		// Nothing is made with the device of a disposed one, and nothing drawn. Without CanPrepass no camera has a depth to copy.
		if (render.IsDisposed || !_device.CanPrepass)
			return;
		_layout = _device.CreateLayout("scene depth", [new(0, BindingKind.DepthTexture, ShaderStages.Fragment)]);
		_layoutMultisampled = _device.CreateLayout("scene depth", [new(0, BindingKind.MultisampledDepthTexture, ShaderStages.Fragment)]);
		var vertex = render.App.GetResource<Blitter>().Shader;
		_pipeline = new(vertex, shader, 0, _pipelines.AddLayout([_layout]), Format, 1, BlendMode.Replace);
		_pipelineMultisampled = new(vertex, shader, _pipelines.AddDefines("MULTISAMPLED"), _pipelines.AddLayout([_layoutMultisampled]), Format, 1, BlendMode.Replace);
	}

	/// <summary>Another one when what <see cref="Of"/> gave is no longer of use.</summary>
	public uint Version { get; private set; }

	/// <summary>Whether a camera has it in this frame. Settled before <see cref="LightUniforms.Upload"/>.</summary>
	public bool IsSeen { get; private set; }

	/// <summary>The depth of a view; none without a <see cref="ForwardDecal"/>.</summary>
	public TextureViewId Of(int view) => view < _copies.Count ? _copies[view].View : default;

	public static void AddTo(App app)
	{
		app.RequireComponent<ForwardDecal, Transform>(() => new Transform());
		app.RequireComponent<ForwardDecal, Visibility>();
		app.RequireComponent<ForwardDecal, NotShadowCaster>();
		var meshes = app.GetResource<Assets<Mesh>>();
		// One for all, and none in a game without any.
		Handle<Mesh> square = default;
		var world = app.GetWorld();
		app.AddObserver<OnAdd<ForwardDecal>>(added =>
		{
			// One from a saved world has a Mesh3d with none.
			var id = added.EntityId;
			if (world.Exists(id) && (!world.Has<Mesh3d>(id) || world.Get<Mesh3d>(id).Mesh == default))
				world.Set(id, new Mesh3d { Mesh = square == default ? square = meshes.Add(Mesh.Plane3d()) : square });
		});

		var render = RenderApp.Of(app);
		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::decal_depth", Source = Import });
		render.Own(new SceneDepths(render, shaders.Add(new() { ImportName = "tinyecs::scene_depth", Source = ShaderSource })));
		render.App.AddSystem((Res<SceneDepths> depths, Res<ExtractedViews> views, Res<Prepasses> prepasses) => depths.Value.Prepare(views.Value.Views, prepasses.Value))
			.InStage(RenderSteps.PrepareViews).After(ViewSets.Cameras).Before(ViewSets.Upload).Build();
		render.App.AddSystem((Res<SceneDepths> depths, Res<CurrentView> current, Res<Prepasses> prepasses) => depths.Value.Draw(current.Value.Index, prepasses.Value))
			.InStage(RenderSteps.Core3d).InSet(Core3dSets.Prepass).After(PrepassSets.Drawn).Build();
	}

	private void Prepare(List<ExtractedView> views, Prepasses prepasses)
	{
		IsSeen = false;
		while (_copies.Count > views.Count)
		{
			Release(_copies[^1]);
			_copies.RemoveAt(_copies.Count - 1);
		}
		for (var i = 0; i < views.Count; i++)
		{
			if (i == _copies.Count)
				_copies.Add(default);
			var isWanted = prepasses[i] is { Exists: true, HasDecals: true };
			var (width, height) = isWanted ? (views[i].Viewport.Width, views[i].Viewport.Height) : default;
			if ((_copies[i].Width, _copies[i].Height) != (width, height))
			{
				Release(_copies[i]);
				_copies[i] = default;
				if (isWanted)
				{
					var texture = _device.CreateTexture("scene depth", new(width, height, Format, TextureUsage.Target | TextureUsage.Sampled));
					_copies[i] = new(width, height, texture, _device.CreateView("scene depth view", texture, new(Format)));
				}
			}
			IsSeen |= _copies[i].View.IsNotNull;
		}
	}

	private void Draw(int view, Prepasses prepasses)
	{
		var target = Of(view);
		if (target.IsNull)
			return;
		ref readonly var prepass = ref prepasses[view];
		var isMultisampled = prepass.Samples > 1;
		// Made each time, as the camera has other textures when another comes or goes.
		var group = _device.CreateBindGroup("scene depth", isMultisampled ? _layoutMultisampled : _layout, [new(0, prepass.Depth)]);
		// Without a pipeline there is nothing far away, and no decal.
		var pass = _device.BeginPass("scene depth", new(target, LoadOp.Clear));
		if (group.IsNotNull && _pipelines.TryGet(isMultisampled ? _pipelineMultisampled : _pipeline, out var pipeline))
		{
			pass.SetPipeline(pipeline);
			pass.SetBindGroup(0, group);
			pass.Draw(3);
		}
		pass.End();
		_device.Release(group);
	}

	private void Release(in Copy copy)
	{
		if (copy == default)
			return;
		_device.Release(copy.View);
		_device.Release(copy.Texture);
		Version++;
	}

	public void Dispose()
	{
		foreach (var copy in _copies)
			Release(copy);
		_copies.Clear();
		_device.Release(_layout);
		_device.Release(_layoutMultisampled);
	}
}
