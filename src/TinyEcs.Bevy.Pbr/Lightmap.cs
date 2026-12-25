using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component beside a <see cref="Mesh3d"/>: light that was computed beforehand, by a program that bakes it, in an image that is laid over the mesh by its <see cref="Mesh.Uvs1"/>. It takes the place of the
/// light that the surroundings send to the surface; ambient light, lights and what the surface mirrors are added as ever. For what stands still.
/// </summary>
/// <remarks>
/// A <see cref="StandardMaterial"/> shows it, times <see cref="StandardMaterial.LightmapExposure"/>. A mesh without <see cref="Mesh.Uvs1"/> is reported, and drawn without it, as it is while the image is
/// not there. What has a <see cref="SkinnedMesh"/> or a <see cref="MeshMorphWeights"/> has no lightmap. For <see cref="TemporalAntiAliasing"/> and <see cref="MotionBlur"/> what has one does not move.
/// </remarks>
public struct Lightmap
{
	/// <summary>The light, best in an image of floats, as it may be more than 1. Entities with the same image are drawn together: put the light of many things into one.</summary>
	public Handle<Image> Image;
	/// <summary>Which part of the image is for this entity, in UVs: (0, 0) of the mesh is at its <see cref="Rect.Min"/>, (1, 1) at its <see cref="Rect.Max"/>. The whole image.</summary>
	public Rect UvRect;
	/// <summary>Whether it is made smooth between its pixels with four looks instead of one, against the steps that a coarse one shows. False.</summary>
	public bool BicubicSampling;

	/// <summary>One of a whole image.</summary>
	public Lightmap() => UvRect = new() { Max = Vector2.One };
}

/// <summary>What the shader gets for each instance, at the place of a <see cref="MeshInstance"/>.</summary>
[StructLayout(LayoutKind.Sequential, Size = 48)]
internal struct LightmapPlace
{
	/// <summary>How a shader reads them.</summary>
	public static readonly VertexBuffer Buffer = new(48, PerInstance: true, [new(VertexFormat.Float32x4, 0, 9), new(VertexFormat.Uint32, 16, 10)]);

	/// <summary>Of <see cref="Mesh.Uvs1"/>.</summary>
	public static readonly VertexBuffer Uvs = new(8, PerInstance: false, [new(VertexFormat.Float32x2, 0, 11)]);

	public Vector2 Min, Max;
	public uint IsBicubic;
}

/// <summary>For one type of material: <c>@group(1)</c> of what has a <see cref="Lightmap"/>, with the image after the threshold of alpha. One for each image and threshold that is in use.</summary>
internal sealed class LightmapGroups(App render) : IDisposable
{
	private readonly BindGroups _bindGroups = render.GetResource<BindGroups>();
	private readonly GpuImages _images = render.GetResource<GpuImages>();
	private readonly BindGroupShape _shape = new("lightmap");
	private readonly Dictionary<(Handle<Image> Image, float Threshold), Entry> _groups = [];
	private uint _frame;

	private sealed class Entry
	{
		public readonly BoundGroup Bound = new();
		public uint Frame;
	}

	/// <summary>Once there was a group.</summary>
	public BindGroupLayoutId Layout => _shape.Layout;

	/// <summary>Begins a frame: lets go of what the last one did not <see cref="Use"/>.</summary>
	public void Begin()
	{
		foreach (var (key, entry) in _groups)
		{
			if (entry.Frame == _frame)
				continue;
			entry.Bound.Dispose();
			_groups.Remove(key);
		}
		_frame++;
	}

	/// <summary>Makes the group, if the image is there. In each frame, before the uniforms are sent.</summary>
	public void Use(Handle<Image> image, float threshold)
	{
		if (!_groups.TryGetValue((image, threshold), out var entry))
			_groups.Add((image, threshold), entry = new());
		var isNew = entry.Frame != _frame;
		entry.Frame = _frame;
		if (!isNew || entry.Bound.Group.IsNotNull && entry.Bound.IsCurrent(_images))
			return;
		var builder = _bindGroups.Begin();
		builder.Uniform(0, threshold);
		builder.Texture(1, image);
		builder.Sampler(2, image);
		_bindGroups.End(_shape, entry.Bound);
	}

	/// <summary>Null when the image is not there, or none.</summary>
	public BindGroupId Of(Handle<Image> image, float threshold) => _groups.TryGetValue((image, threshold), out var entry) ? entry.Bound.Group : default;

	public void Dispose()
	{
		foreach (var entry in _groups.Values)
			entry.Bound.Dispose();
		_groups.Clear();
		_shape.Dispose();
	}
}
