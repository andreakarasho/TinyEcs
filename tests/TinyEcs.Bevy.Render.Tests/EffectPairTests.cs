using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Each two of the five effects with a prepass, beside a camera without any.</summary>
public sealed class EffectPairTests
{
	private const int Size = 64, Half = Size / 2, Frames = 5;

	private static readonly (string Pass, Action<EntityView> Add, Action<EntityView> Remove)[] s_effects =
	[
		("ssao", camera => camera.Set(new ScreenSpaceAmbientOcclusion()), camera => camera.Unset<ScreenSpaceAmbientOcclusion>()),
		("taa", camera => camera.Set(new TemporalAntiAliasing()), camera => camera.Unset<TemporalAntiAliasing>()),
		("motion blur", camera => camera.Set(new MotionBlur()), camera => camera.Unset<MotionBlur>()),
		("depth of field", camera => camera.Set(new DepthOfField { FocalDistance = 3, ApertureFStops = 1 / 16f }), camera => camera.Unset<DepthOfField>()),
		("volumetric fog", camera => camera.Set(new VolumetricFog()), camera => camera.Unset<VolumetricFog>()),
	];

	/// <summary>
	/// A cube and a mask that move over a floor, seen on the left by the camera with the effects and on the right by the one without. One more with the effects draws into an image as large as each of these, which the
	/// first sees on a wall.
	/// </summary>
	private sealed class Scene : IDisposable
	{
		public readonly RenderHarness H;
		private readonly Handle<Image> _screen;
		private readonly EntityView _cube, _mask;
		private EntityView[] _cameras = [];
		private bool _isWrong;
		// Each message is reported once.
		private int _dropped;

		private World World => H.App.GetWorld();

		/// <summary>With the effects.</summary>
		private IEnumerable<EntityView> Seen => _cameras.Take(2);

		public Scene(RenderDevice? device)
		{
			H = new(Size, Size, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
			_screen = H.Images.Add(Image.NewRenderTarget(Half, Size));
			EntityView Add(Mesh mesh, StandardMaterial material, Transform at) => World.Entity().Set(at).Set(new Mesh3d { Mesh = H.App.GetResource<Assets<Mesh>>().Add(mesh) })
				.Set(new MeshMaterial3d<StandardMaterial> { Material = H.App.GetResource<Assets<StandardMaterial>>().Add(material) });
			Add(Mesh.Plane3d(12, 12), Color.Srgb(0.8f, 0.7f, 0.6f), new());
			Add(Mesh.Rectangle(2, 4), new() { BaseColorTexture = _screen, Unlit = true }, Transform.FromXYZ(0, 2, -1.5f)).Set(RenderLayers.Layer(1));
			_cube = Add(Mesh.Cuboid(), Color.Red, new());
			var holes = H.Images.Add(Image.FromPixels(2, 2, [255, 255, 255, 255, 0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 255, 255]));
			_mask = Add(Mesh.Rectangle(1, 1), new() { BaseColorTexture = holes, AlphaMode = AlphaMode.Mask(0.5f) }, new());
			World.Entity().Set(Transform.FromXYZ(2, 4, 3).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { Illuminance = 3000 });
			World.Entity().Set(new Transform { Translation = new(0, 1, -1), Scale = new(1, 2, 1) }).Set(new FogVolume { DensityFactor = 0.3f });
			H.App.GetResource<GlobalAmbientLight>().Brightness = 800;
			H.Render.App.AddSystem((Res<RenderDevice> render) =>
			{
				if (_isWrong)
					render.Value.AddMistake("test", $"dropped {_dropped}");
			}).InStage(RenderSteps.Queue).Build();
		}

		/// <summary>In place of those there were, which is known a frame later.</summary>
		public void SpawnCameras(int[] pair, bool isHdr)
		{
			foreach (var camera in _cameras)
				World.Delete(camera.ID);
			_cameras = [];
			H.Frame();
			H.Frame();
			EntityView Add(int order, Viewport? viewport, Handle<Image> target)
			{
				var camera = World.Entity().Set(Transform.FromXYZ(0, 1.5f, 5).LookingAt(new(0, 0.7f, 0), Vector3.UnitY)).Set(new Camera3d()).Set(pair.Any(i => i < 2) ? Msaa.Off : Msaa.Sample4)
					.Set(new Camera { Order = order, Viewport = viewport, Target = new() { Image = target } });
				return isHdr ? camera.Set<Hdr>() : camera;
			}
			_cameras = [Add(0, new() { Width = Half, Height = Size }, H.Target).Set(new RenderLayers { Mask = 0b11 }), Add(-1, null, _screen), Add(1, new() { X = Half, Width = Half, Height = Size }, H.Target)];
			Switch(pair, isOn: true);
		}

		public void Switch(int[] pair, bool isOn)
		{
			foreach (var camera in Seen)
			{
				foreach (var i in pair)
				{
					if (isOn)
						s_effects[i].Add(camera);
					else
						s_effects[i].Remove(camera);
				}
			}
		}

		public void SwitchCameras(bool isOn)
		{
			foreach (var camera in Seen)
				camera.Get<Camera>().IsActive = isOn;
		}

		public void Resize(int width, int height)
		{
			var target = H.Images.GetMut(H.Target);
			(target.Width, target.Height) = (width, height);
			var screen = H.Images.GetMut(_screen);
			(screen.Width, screen.Height) = (width / 2, height);
		}

		public void DropFrame()
		{
			(_isWrong, _dropped) = (true, _dropped + 1);
			H.Frame();
			_isWrong = false;
			Assert.Equal("test", Assert.Single(H.Errors).Source);
			H.Errors.Clear();
		}

		public void Frame(int at)
		{
			_cube.Get<Transform>().Translation = new(-0.6f + at * 0.15f, 0.5f, 0);
			_mask.Get<Transform>().Translation = new(0.6f - at * 0.1f, 0.6f, 1);
			_cameras[0].Get<Transform>().Translation.X = at * 0.02f;
			H.Frame();
			Assert.Empty(H.Errors);
		}

		/// <summary>Of each frame, one after the other. All begins where <see cref="Rest"/> leaves it, as nothing has moved in a first frame.</summary>
		public List<byte[]> Play()
		{
			List<byte[]> pictures = [];
			for (var i = 0; i < Frames; i++)
			{
				Frame(i);
				pictures.Add(H.Render.ReadImage(H.Target));
			}
			return pictures;
		}

		public void Rest()
		{
			for (var i = Frames; i >= 0; i--)
				Frame(i);
		}

		public void Dispose() => H.Dispose();
	}

	private static void Check(RenderDevice? device, bool isHdr)
	{
		using var scene = new Scene(device);
		var blank = device as BlankDevice;
		var pairs = from a in Enumerable.Range(0, 4) from b in Enumerable.Range(0, 4) where a < b select (int[])[a, b];
		foreach (var pair in pairs)
		{
			var name = string.Join(" and ", pair.Select(i => s_effects[i].Pass));
			scene.SpawnCameras(pair, isHdr);
			scene.Switch(pair, isOn: false);
			var without = scene.Play();
			scene.SpawnCameras(pair, isHdr);
			var expected = scene.Play();
			for (var i = 0; i < Frames && blank is null; i++)
			{
				// In the first one nothing has moved, and there is no history.
				Assert.True(i == 0 || !Left(without[i]).SequenceEqual(Left(expected[i])), $"{name}: frame {i} is as it is without");
				Assert.True(Right(without[i]).SequenceEqual(Right(expected[i])), $"{name}: the camera without them has another frame {i}");
			}
			if (blank is not null)
				Assert.All(s_effects.Index(), effect => Assert.Equal(pair.Contains(effect.Index), blank.Passes.Count(pass => pass == effect.Item.Pass) >= 2));

			After("a resize", () => scene.Resize(Size, Size), before: () => scene.Resize(96, 48));
			After("a dropped frame", scene.DropFrame);
			After("cameras that were off", () => scene.SwitchCameras(isOn: true), between: () => scene.SwitchCameras(isOn: false));
			After("effects that were off", () => scene.Switch(pair, isOn: true), between: () => scene.Switch(pair, isOn: false));

			void After(string what, Action change, Action? before = null, Action? between = null)
			{
				before?.Invoke();
				scene.Rest();
				if (between is not null)
				{
					between();
					scene.Frame(0);
				}
				change();
				var got = scene.Play();
				for (var i = 0; i < Frames; i++)
				{
					var different = expected[i].Zip(got[i]).Count(pixel => pixel.First != pixel.Second);
					Assert.True(different == 0, $"{name}, after {what}: {different} bytes of frame {i} differ");
				}
			}
		}
		Assert.Empty(blank?.Mistakes ?? []);

		static IEnumerable<byte> Left(byte[] picture) => picture.Where((_, i) => i / 4 % Size < Half);
		static IEnumerable<byte> Right(byte[] picture) => picture.Where((_, i) => i / 4 % Size >= Half);
	}

	/// <summary>Each picture is that of cameras that are new.</summary>
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void EveryPair(bool isHdr) => Check(null, isHdr);

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void EveryPairKeepsTheRules(bool isHdr)
	{
		var device = new BlankDevice();
		Check(device, isHdr);
		Assert.Empty(device.Live);
	}
}
