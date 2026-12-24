using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>An app that renders to an image, on the device all tests share unless it is given another. It ends the threads of the executor that it is given.</summary>
public sealed class RenderHarness : IDisposable
{
	private static readonly Lazy<WgpuDevice> s_device = new(() => WgpuDevice.Create());

	private readonly int _width;
	private readonly SystemExecutor? _executor;
	private byte[] _pixels = [];

	public static WgpuDevice Device => s_device.Value;

	public readonly App App;
	public readonly List<(string Source, Exception Error)> Errors = [];
	public readonly Handle<Image> Target;
	/// <summary>The camera on black over the whole target; 0 without one.</summary>
	public readonly ulong Camera;

	public RenderHarness(int w = 64, int h = 64, bool camera = true, Action<App>? plugins = null, RenderDevice? device = null, SystemExecutor? executor = null)
	{
		(_width, _executor) = (w, executor);
		App = new(new World(), executor ?? new SequentialSystemExecutor());
		App.SetErrorHandler((source, error) => Errors.Add((source, error)));
		// Without a GPU a blank one, for the tests that draw nothing but are in a class that has a scene.
		App.AddPlugin(new RenderPlugin { Device = device ?? (WgpuDevice.IsAvailable ? Device : new BlankDevice()) });
		App.AddPlugin(new QuadPlugin());
		plugins?.Invoke(App);
		Target = Images.Add(Image.NewRenderTarget(w, h));
		if (camera)
			Camera = SpawnCamera(0, ClearColorConfig.Custom(Color.Black));
	}

	public Assets<Image> Images => App.GetResource<Assets<Image>>();
	public Assets<Shader> Shaders => App.GetResource<Assets<Shader>>();
	public RenderApp Render => App.GetResource<RenderApp>();
	internal GpuImages GpuImages => Render.App.GetResource<GpuImages>();

	/// <summary>Lets the GPU cull the 3D meshes of every list from now on, or the CPU.</summary>
	public void CullsOnGpu(bool isOnGpu) => Render.App.GetResource<CullingSettings>().Mode = isOnGpu ? CullingMode.Always : CullingMode.Never;

	public ulong SpawnCamera(int order, ClearColorConfig clear, Viewport? viewport = null, Handle<Image>? target = null)
		=> Spawn(new Camera2d(), new Camera { Order = order, ClearColor = clear, Viewport = viewport, Target = new() { Image = target ?? Target } });

	public ulong Spawn<T1>(T1 a) where T1 : struct => App.GetWorld().Entity().Set(a).ID;

	public ulong Spawn<T1, T2>(T1 a, T2 b) where T1 : struct where T2 : struct
		=> App.GetWorld().Entity().Set(b).Set(a).ID;

	public ref T Get<T>(ulong entity) where T : struct => ref App.GetWorld().Get<T>(entity);

	public void Frame()
	{
		App.Update();
		_pixels = [];
	}

	/// <summary>A pixel of the target, from its top left.</summary>
	public (int R, int G, int B, int A) Pixel(int x, int y)
	{
		if (_pixels.Length == 0)
			_pixels = Render.ReadImage(Target);
		var i = (y * _width + x) * 4;
		return (_pixels[i], _pixels[i + 1], _pixels[i + 2], _pixels[i + 3]);
	}

	public void Dispose()
	{
		Render.Dispose();
		(_executor as IDisposable)?.Dispose();
	}
}

/// <summary>A row for each way of culling: what is given, and false or true for the GPU.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class BothWaysAttribute(params object[] given) : Xunit.Sdk.DataAttribute
{
	public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) => [[.. given, false], [.. given, true]];
}
