using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component: a rectangle that shines along its -Z, as a window, a screen or a ceiling panel does. What is smooth mirrors its shape. It gets a <see cref="Transform"/> and a <see cref="Visibility"/> when it has none.
/// It casts no shadows and is not seen itself: put an emissive rectangle there. The 16 nearest light the picture of a camera.
/// </summary>
public struct RectLight
{
	/// <summary>White.</summary>
	public Color Color;
	/// <summary>In lumens: 1,000,000. All that leaves it: a larger one is not brighter, but softer.</summary>
	public float Intensity;
	/// <summary>How far it reaches, in metres from its middle: 20.</summary>
	public float Range;
	/// <summary>In metres, along its X, times the scale of its <see cref="Transform"/>: 1.</summary>
	public float Width;
	/// <summary>In metres, along its Y, times the scale of its <see cref="Transform"/>: 1.</summary>
	public float Height;

	/// <summary>A strong white light of one metre by one.</summary>
	public RectLight() => (Color, Intensity, Range, Width, Height) = (Color.White, 1_000_000, 20, 1, 1);
}

/// <summary>A <see cref="RectLight"/> that is not hidden.</summary>
internal struct ExtractedRect
{
	public Vector3 Center;
	/// <summary>From the middle to its sides. It shines to where their cross product does not point.</summary>
	public Vector3 Right, Up;
	/// <summary>Linear, times how bright it is.</summary>
	public Vector3 Color;
	public float Range;
	public RenderLayers Layers;
}

/// <summary>Resource of the render app: the <see cref="RectLight"/>s of the frame.</summary>
internal sealed class RectLights(RenderDevice device) : IDisposable
{
	/// <summary>How many a camera gets.</summary>
	// shortcut: each pixel adds up all of them, near or far; put them into the clusters when scenes need more.
	public const int Max = 16;

	/// <summary>Bytes of the smallest <see cref="Buffer"/>.</summary>
	public static int BufferSize => (Fit.Length + 4) * 16;

	/// <summary>
	/// For 8 roughnesses, the perceptual ones from 0.089 to 1, and in each column by the square root of 1 less the cosine to the camera: the linear transform that makes of a cosine what GGX mirrors. How wide it is in the plane of the
	/// camera and across it, both over the roughness, how much it leans, and its angle from the normal. LtcFit in the tests computed it.
	/// </summary>
	internal static readonly Vector4[] Fit =
	[
		new(1.999f, 1.999f, 0f, 0f), new(2.0013f, 2.0013f, 0f, 0f), new(1.9862f, 1.9862f, 0f, 0f), new(1.9377f, 1.9377f, 0f, 0f), new(1.8195f, 1.8195f, 0f, 0f), new(1.6206f, 1.6206f, 0f, 0f), new(1.3732f, 1.3732f, 0f, 0f), new(1.1281f, 1.1281f, 0f, 0f),
		new(2.0013f, 1.9591f, 0f, -0.2024f), new(2.0011f, 1.9606f, -0.0001f, -0.2023f), new(1.9832f, 1.9445f, -0.0022f, -0.2001f), new(1.9328f, 1.8993f, -0.0148f, -0.1849f), new(1.8121f, 1.7902f, -0.031f, -0.1548f), new(1.6186f, 1.607f, -0.0368f, -0.1062f), new(1.3797f, 1.3711f, -0.0234f, -0.0504f), new(1.1299f, 1.1299f, 0f, 0f),
		new(2.0003f, 1.8374f, 0f, -0.4068f), new(2.0006f, 1.8383f, -0.0007f, -0.4061f), new(1.9801f, 1.8248f, -0.0101f, -0.3959f), new(1.9163f, 1.7875f, -0.0322f, -0.3677f), new(1.7626f, 1.7084f, -0.0623f, -0.3037f), new(1.575f, 1.5614f, -0.0685f, -0.2071f), new(1.3786f, 1.3631f, -0.0435f, -0.0982f), new(1.1359f, 1.1359f, 0f, 0.0001f),
		new(2.0001f, 1.6327f, -0.0001f, -0.6157f), new(1.9978f, 1.6325f, -0.0037f, -0.6119f), new(1.9767f, 1.6265f, -0.0221f, -0.5915f), new(1.8808f, 1.6078f, -0.0594f, -0.5413f), new(1.6995f, 1.5787f, -0.1037f, -0.4407f), new(1.527f, 1.49f, -0.1076f, -0.297f), new(1.3731f, 1.3476f, -0.0608f, -0.1407f), new(1.1475f, 1.1475f, 0f, 0.0001f),
		new(1.9992f, 1.347f, -0.0002f, -0.8317f), new(1.9951f, 1.3469f, -0.0079f, -0.8235f), new(1.9654f, 1.3465f, -0.0399f, -0.7872f), new(1.824f, 1.3581f, -0.0973f, -0.706f), new(1.6348f, 1.4076f, -0.1545f, -0.5577f), new(1.4938f, 1.4043f, -0.1507f, -0.3695f), new(1.3745f, 1.3259f, -0.0808f, -0.1748f), new(1.1677f, 1.1676f, -0.0001f, 0f),
		new(1.9998f, 0.9798f, -0.0004f, -1.0585f), new(1.9914f, 0.9798f, -0.0155f, -1.0423f), new(1.9365f, 0.9884f, -0.0725f, -0.9761f), new(1.7533f, 1.0706f, -0.1613f, -0.8366f), new(1.5929f, 1.2107f, -0.2157f, -0.6425f), new(1.4898f, 1.3107f, -0.1963f, -0.4167f), new(1.3954f, 1.3113f, -0.1017f, -0.1974f), new(1.2044f, 1.2045f, 0f, 0.0001f),
		new(1.9998f, 0.5304f, -0.001f, -1.3012f), new(1.9754f, 0.5313f, -0.0348f, -1.2646f), new(1.8115f, 0.5854f, -0.1399f, -1.1309f), new(1.6999f, 0.7756f, -0.2517f, -0.91f), new(1.6555f, 1.0288f, -0.2954f, -0.6597f), new(1.5571f, 1.2225f, -0.2433f, -0.4256f), new(1.4616f, 1.3265f, -0.1228f, -0.2036f), new(1.2843f, 1.2847f, -0.0002f, 0.0007f),
		new(2.555f, 0.0144f, -0.0278f, -1.5299f), new(1.7688f, 0.1108f, -0.1753f, -1.3329f), new(1.6416f, 0.3171f, -0.3429f, -1.0799f), new(2.0326f, 0.6953f, -0.4696f, -0.8385f), new(1.9506f, 0.9391f, -0.377f, -0.6126f), new(1.7089f, 1.1642f, -0.293f, -0.4034f), new(1.7101f, 1.5277f, -0.1476f, -0.2104f), new(1.6648f, 1.657f, -0.0008f, -0.0323f),
	];

	public readonly List<ExtractedRect> All = [];

	// Fit, and four for each light of each view.
	private readonly GpuBuffer<Vector4> _data = new("rect lights", BufferUsage.Storage);
	private readonly List<(float Distance, int Index)> _nearest = [];
	private readonly HashSet<ulong> _tooMany = [];

	public BufferId Buffer => _data.Buffer;

	/// <summary>Brings the <see cref="RectLight"/>s of the game to the renderer.</summary>
	public static void AddTo(App app)
	{
		app.RequireComponent<RectLight, Transform>(() => new Transform());
		app.RequireComponent<RectLight, Visibility>();
		var render = app.GetResource<RenderApp>();
		render.Own(new RectLights(render.Device));
		app.AddSystem((Query<View<RectLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> lights, RenderRes<RectLights> to) => to.Value.Extract(lights)).InStage(RenderStages.Extract).Build();
	}

	private void Extract(Query<View<RectLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> lights)
	{
		All.Clear();
		foreach (var (light, at, shown, layers) in lights)
		{
			var world = at.Ref.Value;
			ExtractedRect rect = new()
			{
				Center = world.Translation,
				Right = new Vector3(world.M11, world.M12, world.M13) * (light.Ref.Width / 2),
				Up = new Vector3(world.M21, world.M22, world.M23) * (light.Ref.Height / 2),
				Range = light.Ref.Range,
				Layers = layers.IsValid() ? layers.Ref : new(),
			};
			// The shader takes it to shine to the other side of their cross product, which a mirrored one has in front.
			if (Vector3.Dot(Vector3.Cross(rect.Right, rect.Up), new(world.M31, world.M32, world.M33)) < 0)
				rect.Right = -rect.Right;
			var area = 4 * rect.Right.Length() * rect.Up.Length();
			rect.Color = light.Ref.Color.ToLinear().AsVector3() * (light.Ref.Intensity / (area * MathF.PI));
			if (shown.Ref.Value && area > 0 && rect.Range > 0 && ExtractedLight.IsFinite(rect.Color) && ExtractedLight.IsFinite(rect.Center + rect.Right + rect.Up))
				All.Add(rect);
		}
	}

	/// <summary>Before <see cref="AddTo(ref MoreLight, in ExtractedView)"/>.</summary>
	public void Begin()
	{
		_data.Clear();
		Fit.CopyTo(_data.AddRange(Fit.Length));
	}

	/// <summary>Adds the nearest ones that reach into a view, and says where they are.</summary>
	public void AddTo(ref MoreLight more, in ExtractedView view)
	{
		more.FirstRect = (_data.Count - Fit.Length) / 4;
		if (!view.Is3d)
			return;
		_nearest.Clear();
		var all = CollectionsMarshal.AsSpan(All);
		for (var i = 0; i < all.Length; i++)
		{
			if (all[i].Layers.Intersects(view.Layers) && view.Frustum.Intersects(all[i].Center, all[i].Range))
				_nearest.Add((Vector3.DistanceSquared(all[i].Center, view.WorldPosition), i));
		}
		_nearest.Sort(static (a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Index.CompareTo(b.Index));
		if (_nearest.Count > Max && _tooMany.Add(view.Camera))
			device.Errors.Add("lights", $"Camera entity {view.Camera} has more than {Max} rect lights: the nearest {Max} of them shine.");
		more.Rects = Math.Min(_nearest.Count, Max);
		foreach (var (_, index) in CollectionsMarshal.AsSpan(_nearest)[..more.Rects])
		{
			ref readonly var rect = ref all[index];
			var to = _data.AddRange(4);
			(to[0], to[1], to[2], to[3]) = (new(rect.Center, 1 / (rect.Range * rect.Range)), new(rect.Right, 0), new(rect.Up, 0), new(rect.Color, 0));
		}
	}

	/// <summary>Sends what was added. False when the GPU has no room for it.</summary>
	public bool Upload()
	{
		// The array of lights in the shader is not empty.
		if (_data.Count == Fit.Length)
			_data.AddRange(4).Clear();
		_data.Upload(device);
		return Buffer.IsNotNull;
	}

	public void Dispose() => _data.Dispose();
}
