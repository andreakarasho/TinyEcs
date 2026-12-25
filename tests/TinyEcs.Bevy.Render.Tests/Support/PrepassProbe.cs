using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Draws what a shader reads from textures, 32 bits for each pixel, so that a test gets it as it is and not as a colour.</summary>
internal static class BitProbe
{
	public const TextureFormat Format = TextureFormat.Rgba8Unorm;

	/// <summary>Draws into a view of <see cref="Format"/>, within a frame of the device.</summary>
	/// <param name="declarations">Of what is bound, in <c>@group(0)</c>.</param>
	/// <param name="bits">A <c>u32</c>, by <c>at: vec2i</c>.</param>
	public static void Draw(RenderDevice device, TextureViewId target, string declarations, string bits, BindingLayout[] bindings, Binding[] bound)
	{
		const string Label = "bit probe";
		var layout = device.CreateLayout(Label, bindings);
		var group = device.CreateBindGroup(Label, layout, bound);
		var shader = new ShaderStage(Label, null, $$"""
			{{declarations}}
			@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
				return vec4f(f32((i << 1u) & 2u) * 2 - 1, 1 - f32(i & 2u) * 2, 0, 1);
			}
			@fragment fn fragment(@builtin(position) position: vec4f) -> @location(0) vec4f {
				let at = vec2i(position.xy);
				return unpack4x8unorm({{bits}});
			}
			""", []);
		var pipeline = device.CreatePipeline(Label, new(shader, shader, [layout], [], Format, 1, BlendMode.Replace, CullMode.None, false, 0));
		var pass = device.BeginPass(Label, new(target, LoadOp.Clear));
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Draw(3);
		pass.End();
		device.Release(pipeline);
		device.Release(group);
		device.Release(layout);
	}

	public static uint[] Read(RenderDevice device, TextureId texture, int width, int height)
		=> MemoryMarshal.Cast<byte, uint>(device.ReadTexture(texture, width, height)).ToArray();
}

/// <summary>What the prepass of a view had in the last frame, before the main pass: of the first of its samples.</summary>
internal sealed class PrepassProbe : IDisposable
{
	private readonly RenderDevice _device;
	private readonly int _view;
	private TextureId _texture;
	private TextureViewId _target;
	private int _width, _height;
	private uint[] _bits = [];

	/// <param name="h">What draws.</param>
	/// <param name="view">Of its views, by order.</param>
	/// <param name="set">When it looks: before the main pass, unless a set of <see cref="RenderSteps.Core3d"/> is given.</param>
	public PrepassProbe(RenderHarness h, int view = 0, SystemSet? set = null)
	{
		(_device, _view) = (h.Render.Device, view);
		h.Render.Own(this);
		var system = h.Render.App.AddSystem((Res<CurrentView> current, Res<ExtractedViews> views, Res<Prepasses> prepasses) =>
		{
			if (current.Value.Index == view)
				Look(views.Value.Views[view], prepasses.Value[view]);
		}).InStage(RenderSteps.Core3d);
		(set is null ? system.After(Core3dSets.Prepass).Before(Core3dSets.MainPass) : system.InSet(set)).Build();
	}

	/// <summary>Whether there was a prepass.</summary>
	public bool Exists { get; private set; }

	/// <summary>Whether something was drawn at a pixel.</summary>
	public bool IsDrawn(int x = 32, int y = 32) => Bits(0, x, y) >> 30 != 0;

	/// <summary>Of the world, as it was drawn: a step is 2 / 1023.</summary>
	public Vector3 Normal(int x = 32, int y = 32)
	{
		var bits = Bits(0, x, y);
		return new Vector3(bits & 1023, bits >> 10 & 1023, bits >> 20 & 1023) / 1023 * 2 - Vector3.One;
	}

	public Vector2 Motion(int x = 32, int y = 32)
	{
		var bits = Bits(1, x, y);
		return new((float)BitConverter.UInt16BitsToHalf((ushort)bits), (float)BitConverter.UInt16BitsToHalf((ushort)(bits >> 16)));
	}

	public float Depth(int x = 32, int y = 32) => BitConverter.UInt32BitsToSingle(Bits(2, x, y));

	// The three beside each other.
	private uint Bits(int picture, int x, int y)
	{
		Assert.True(Exists, $"view {_view} has no prepass");
		if (_bits.Length == 0)
			_bits = BitProbe.Read(_device, _texture, _width * 3, _height);
		return _bits[(y * 3 + picture) * _width + x];
	}

	public void Dispose()
	{
		_device.Release(_target);
		_device.Release(_texture);
	}

	private void Look(in ExtractedView view, in PrepassView prepass)
	{
		_bits = [];
		Exists = prepass.Exists;
		if (!Exists)
			return;
		if ((_width, _height) != (view.Viewport.Width, view.Viewport.Height))
		{
			Dispose();
			(_width, _height) = (view.Viewport.Width, view.Viewport.Height);
			_texture = _device.CreateTexture("prepass probe", new(_width * 3, _height, BitProbe.Format, TextureUsage.Target | TextureUsage.CopySource));
			_target = _device.CreateView("prepass probe", _texture, new(BitProbe.Format));
		}
		var (kind, colors, depth) = prepass.Samples > 1
			? (BindingKind.MultisampledTexture, "texture_multisampled_2d<f32>", "texture_depth_multisampled_2d") : (BindingKind.Texture, "texture_2d<f32>", "texture_depth_2d");
		BitProbe.Draw(_device, _target, $$"""
			@group(0) @binding(0) var normals: {{colors}};
			@group(0) @binding(1) var motions: {{colors}};
			@group(0) @binding(2) var depths: {{depth}};
			fn bits(at: vec2i) -> u32 {
				let width = {{_width}};
				let there = vec2i(at.x % width, at.y);
				if (at.x < width) {
					let normal = vec4u(round(textureLoad(normals, there, 0) * vec4f(1023, 1023, 1023, 3)));
					return normal.r | (normal.g << 10u) | (normal.b << 20u) | (normal.a << 30u);
				}
				if (at.x < width * 2) {
					return pack2x16float(textureLoad(motions, there, 0).xy);
				}
				return bitcast<u32>(textureLoad(depths, there, 0));
			}
			""", "bits(at)",
			[new(0, kind, ShaderStages.Fragment), new(1, kind, ShaderStages.Fragment), new(2, prepass.Samples > 1 ? BindingKind.MultisampledDepthTexture : BindingKind.DepthTexture, ShaderStages.Fragment)],
			[new(0, prepass.Normal), new(1, prepass.Motion), new(2, prepass.Depth)]);
	}
}

/// <summary>What a <see cref="ProbedPoints"/> looks at.</summary>
internal enum ProbedLight
{
	/// <summary>The picture after the effects and before the bloom.</summary>
	Picture,
	/// <summary>The picture before the effects.</summary>
	BeforeEffects,
	/// <summary>What <see cref="TemporalAntiAliasing"/> keeps for the next frame.</summary>
	History,
}

/// <summary>What the picture of a 3D camera had in the last frame: the light itself, which with <see cref="Hdr"/> its output cannot show.</summary>
internal sealed class ProbedPoints : IDisposable
{
	private readonly RenderDevice _device;
	private readonly TextureId _texture;
	private readonly TextureViewId _target;
	private readonly int _width, _height;

	/// <param name="h">What draws. It has one camera, whose size stays.</param>
	/// <param name="width">Of the picture.</param>
	/// <param name="height">Of the picture.</param>
	/// <param name="light">What it looks at.</param>
	public ProbedPoints(RenderHarness h, int width = 64, int height = 64, ProbedLight light = ProbedLight.Picture)
	{
		(_device, _width, _height) = (h.Render.Device, width, height);
		_texture = _device.CreateTexture("light probe", new(width, height, BitProbe.Format, TextureUsage.Target | TextureUsage.CopySource));
		_target = _device.CreateView("light probe", _texture, new(BitProbe.Format));
		h.Render.Own(this);
		var system = h.Render.App.AddSystem((Res<ExtractedViews> views, Res<CameraTextures> textures, Res<Prepasses> prepasses) =>
				BitProbe.Draw(_device, _target, "@group(0) @binding(0) var picture: texture_2d<f32>;", "pack2x16float(textureLoad(picture, at, 0).ra)",
					[new(0, BindingKind.Texture, ShaderStages.Fragment)], [new(0, light == ProbedLight.History ? prepasses.Value[0].Record.History : textures.Value.Get(views.Value.Views[0]).View)]))
			.InStage(RenderSteps.Core3d).InSet(Core3dSets.PostProcess);
		(light == ProbedLight.BeforeEffects ? system.Before(EffectSets.Temporal) : system.After(EffectSets.DepthOfField).Before(BloomSets.Bloom)).Build();
	}

	public void Dispose()
	{
		_device.Release(_target);
		_device.Release(_texture);
	}

	/// <summary>Red and alpha of each pixel, row by row.</summary>
	public (float Red, float Alpha)[] Read()
		=> [.. BitProbe.Read(_device, _texture, _width, _height).Select(bits => ((float)BitConverter.UInt16BitsToHalf((ushort)bits), (float)BitConverter.UInt16BitsToHalf((ushort)(bits >> 16))))];
}
