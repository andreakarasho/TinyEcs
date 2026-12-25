using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: a picture of all directions, which shows wherever nothing opaque is, and behind all that is transparent. It is infinitely far away:
/// turning the camera shows another part of it, and moving the camera changes nothing. The camera's <see cref="Tonemapping"/> changes it as it changes the scene. An orthographic camera looks the same way everywhere, so it shows one colour.
/// </summary>
public struct Skybox
{
	/// <summary>
	/// A cube, as <see cref="Render.Image.PanoramaToCube"/> and <see cref="Render.Image.HemisphericalGradient"/> make it. While it is missing the clear colour shows, and for an image that
	/// is no cube too, which is reported.
	/// </summary>
	public Handle<Image> Image;
	/// <summary>How bright white is, in the unit of the lights: 1000, which with the default <see cref="Exposure"/> shows the picture as it is. Below 0, or not finite, there is no sky.</summary>
	public float Brightness;
	/// <summary>Turns the sky; none by default. One that is not finite, or of length 0, is none.</summary>
	public Quaternion Rotation;

	/// <summary>A sky without an image yet.</summary>
	public Skybox() => (Brightness, Rotation) = (1000, Quaternion.Identity);

	/// <summary>The inverse of a rotation, x to w: it takes a direction in the world to where the cube is looked up. That of no rotation for one that is not finite or of length 0.</summary>
	internal static Vector4 RotationOf(Quaternion rotation)
		=> (float.IsNormal(rotation.LengthSquared()) ? Quaternion.Conjugate(Quaternion.Normalize(rotation)) : Quaternion.Identity).AsVector4();
}

/// <summary>Resource of the render app: draws the sky of each 3D camera that has one, as the first of what is transparent.</summary>
internal sealed unsafe class SkyboxDrawer : IDrawer, IDisposable
{
	public const string ShaderSource = """
		#import tinyecs::tonemapping
		struct Sky {
			// Where the corners of the triangle look to in the world, less the rotation of the sky.
			corners: array<vec4f, 3>,
			// Times the exposure.
			brightness: f32,
			// As view.tonemapping.
			curve: u32,
		}
		@group(1) @binding(0) var<uniform> sky: Sky;
		@group(1) @binding(1) var picture: texture_cube<f32>;
		@group(1) @binding(2) var picture_sampler: sampler;
		@group(1) @binding(3) var tone_table: texture_2d<f32>;
		@group(1) @binding(4) var tone_sampler: sampler;

		struct Varyings { @builtin(position) position: vec4f, @location(0) direction: vec3f }

		// One triangle, twice as wide and high as the picture, as far away as anything can be.
		@vertex fn vertex(@builtin(vertex_index) i: u32) -> Varyings {
			let corner = vec2f(f32((i << 1u) & 2u), f32(i & 2u)) * 2 - 1;
			return Varyings(vec4f(corner, 0, 1), sky.corners[i].xyz);
		}

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			// The space of a cube is left-handed.
			let light = textureSample(picture, picture_sampler, in.direction * vec3f(1, 1, -1)).rgb * sky.brightness;
			return tinyecs_tone_mapping(sky.curve, vec4f(tinyecs_limited(light, sky.curve), 1), tone_table, tone_sampler);
		}
		""";

	// Sky in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Uniform
	{
		public Vector4 Corner0, Corner1, Corner2;
		public float Brightness;
		public uint Curve;
	}

	// Of Sky in the shader: a struct there ends at a multiple of 16.
	private const int SkySize = 64;

	/// <summary>Of <see cref="RenderSteps.Queue"/>: finds the cameras with a sky.</summary>
	public static readonly SystemSet Queued = new("queue:skies");

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly ToneTable _table;
	private readonly Handle<Shader> _shader;
	private readonly int _drawer, _pipelineLayout;
	private readonly GpuBuffer<Uniform> _uniforms = new("skies", BufferUsage.Uniform);
	private readonly List<(ulong Camera, Skybox Sky)> _skies = [];
	// Of the frame: the views with a sky, each with its cube, and what they bind.
	private readonly List<(int View, GpuImage Cube)> _shown = [];
	private readonly List<BindGroupId> _groups = [];
	private BindGroupLayoutId _layout;

	private SkyboxDrawer(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_images = render.App.GetResource<GpuImages>();
		_table = render.App.GetResource<ToneTable>();
		_shader = shader;
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed)
			return;
		_layout = _device.CreateLayout("skybox", [
			new(0, BindingKind.Uniform, ShaderStages.Vertex | ShaderStages.Fragment, SkySize),
			new(1, BindingKind.CubeTexture, ShaderStages.Fragment),
			new(2, BindingKind.Sampler, ShaderStages.Fragment),
			new(3, BindingKind.Texture, ShaderStages.Fragment),
			new(4, BindingKind.Sampler, ShaderStages.Fragment)]);
		_pipelineLayout = _pipelines.AddLayout([render.App.GetResource<ViewUniforms>().Layout, _layout]);
	}

	/// <summary>Brings the <see cref="Skybox"/> of the game's cameras to the renderer.</summary>
	public static void AddTo(App app)
	{
		var render = app.GetResource<RenderApp>();
		render.Own(new SkyboxDrawer(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::skybox", Source = ShaderSource })));
		app.AddSystem((Query<View<Skybox>> skies, RenderRes<SkyboxDrawer> drawer) => drawer.Value.Extract(skies)).InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<SkyboxDrawer> drawer, Res<ExtractedViews> views, Res<RenderPhases> phases) => drawer.Value.Queue(views.Value.Views, phases.Value))
			.InStage(RenderSteps.Queue).InSet(Queued).Build();
	}

	/// <summary>Whether a view has a sky, once they are <see cref="Queued"/>.</summary>
	public bool Shows(int view)
	{
		foreach (var shown in _shown)
		{
			if (shown.View == view)
				return true;
		}
		return false;
	}

	private void Extract(Query<View<Skybox>> skies)
	{
		_skies.Clear();
		foreach (var (camera, sky) in skies)
			_skies.Add((camera.Ref, sky.Ref));
	}

	private void Queue(List<ExtractedView> views, RenderPhases phases)
	{
		_uniforms.Clear();
		_shown.Clear();
		// Made anew each frame: it costs little, and nothing has to notice that an image or the table was replaced.
		ReleaseGroups();
		for (var i = 0; i < views.Count; i++)
		{
			ref readonly var view = ref CollectionsMarshal.AsSpan(views)[i];
			if (!view.Is3d)
				continue;
			foreach (ref readonly var entry in CollectionsMarshal.AsSpan(_skies))
			{
				if (entry.Camera != view.Camera)
					continue;
				var brightness = entry.Sky.Brightness * view.Exposure;
				if (brightness is >= 0 and < float.PositiveInfinity && _images.TryGetCube(entry.Sky.Image, out var cube))
				{
					_uniforms.Add(Of(view, entry.Sky.Rotation, brightness));
					_shown.Add((i, cube));
				}
				break;
			}
		}
		_uniforms.Upload(_device);
		if (_uniforms.Buffer.IsNull)
			return;

		for (var i = 0; i < _shown.Count; i++)
		{
			var (view, cube) = _shown[i];
			var group = _device.CreateBindGroup("skybox", _layout, [
				new(0, _uniforms.Buffer, (ulong)(i * sizeof(Uniform)), SkySize), new(1, cube.View), new(2, cube.Sampler), new(3, _table.View), new(4, _table.Sampler)]);
			if (group.IsNull)
				continue;
			phases[view].Transparent.Add(new() { Z = float.NegativeInfinity, Drawer = _drawer, Instance = _groups.Count });
			_groups.Add(group);
		}
	}

	/// <summary>Nothing: there is one sky in a view, and <see cref="Queue"/> made all for it.</summary>
	public void Prepare(int view, Span<PhaseItem> run) { }

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		if (!_pipelines.TryGet(new(_shader, _shader, 0, _pipelineLayout, pass.Format, pass.Samples, BlendMode.BlendWithDepth), out var pipeline))
			return;
		pass.State.SetPipeline(pipeline);
		pass.State.SetBindGroup(1, _groups[batch[0].Instance]);
		pass.State.Draw(3, 1, 0);
	}

	public void Dispose()
	{
		ReleaseGroups();
		_uniforms.Dispose();
		_device.Release(_layout);
		_layout = default;
	}

	private Uniform Of(in ExtractedView view, Quaternion rotation, float brightness)
	{
		var worldFromView = view.WorldFromView;
		var lens = view.ClipFromView;
		// How far a ray at the edge of the picture goes to the side, for one ahead: not at all in an orthographic view, which does not divide by the depth.
		var slope = lens.M34 == 0 ? Vector2.Zero : new Vector2(1 / lens.M11, 1 / lens.M22);
		var toCube = Skybox.RotationOf(rotation).AsQuaternion();
		return new()
		{
			Corner0 = Corner(-1, -1),
			Corner1 = Corner(3, -1),
			Corner2 = Corner(-1, 3),
			Brightness = brightness,
			Curve = view.IsHdr ? 0 : _table.CurveOf(view.Tonemapping),
		};

		// Not of length 1, so that what is between them is a straight line across the picture.
		Vector4 Corner(float x, float y)
			=> new(Vector3.Transform(Vector3.TransformNormal(new(x * slope.X, y * slope.Y, -1), worldFromView), toCube), 0);
	}

	private void ReleaseGroups()
	{
		foreach (var group in _groups)
			_device.Release(group);
		_groups.Clear();
	}
}
