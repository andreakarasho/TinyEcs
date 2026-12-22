using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Looks at a cube on the shared device, by drawing it.</summary>
internal static class CubeProbe
{
	/// <summary>Straight at each side, in the order of the faces.</summary>
	public static readonly Vector3[] Sides = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];

	/// <summary>What a shader sees of it in these directions, which are in the space of the cube, cut off at 0 and 1 and in steps of 1 / 255.</summary>
	/// <param name="cube">A view of <see cref="ViewKind.Cube"/>.</param>
	/// <param name="level">Of its mipmaps.</param>
	/// <param name="directions">Of any length.</param>
	public static Vector4[] See(TextureViewId cube, float level, Vector3[] directions)
	{
		const string Label = "cube probe";
		RenderDevice device = RenderHarness.Device;
		var target = device.CreateTexture(Label, new(directions.Length, 1, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.CopySource));
		var view = device.CreateView(Label, target, new(TextureFormat.Rgba8Unorm));
		var layout = device.CreateLayout(Label, [new(0, BindingKind.CubeTexture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
		var sampler = device.CreateSampler(Label, new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: true));
		var group = device.CreateBindGroup(Label, layout, [new(0, cube), new(1, sampler)]);
		var shader = new ShaderStage(Label, null, FormattableString.Invariant($$"""
			@group(0) @binding(0) var cube: texture_cube<f32>;
			@group(0) @binding(1) var cube_sampler: sampler;
			@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
				return vec4f(f32((i << 1u) & 2u) * 2 - 1, 1 - f32(i & 2u) * 2, 0, 1);
			}
			@fragment fn fragment(@builtin(position) at: vec4f) -> @location(0) vec4f {
				var directions = array({{string.Join(", ", directions.Select(d => FormattableString.Invariant($"vec3f({d.X}, {d.Y}, {d.Z})")))}});
				return textureSampleLevel(cube, cube_sampler, directions[u32(at.x)], {{level}});
			}
			"""), []);
		var pipeline = device.CreatePipeline(Label, new(shader, shader, [layout], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Replace, CullMode.None, false, 0));
		device.BeginFrame();
		var pass = device.BeginPass(Label, new(view, LoadOp.Clear));
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Draw(3);
		pass.End();
		Assert.True(device.SubmitFrame());
		var pixels = device.ReadTexture(target, directions.Length, 1)!;
		device.Release(pipeline);
		device.Release(group);
		device.Release(sampler);
		device.Release(layout);
		device.Release(view);
		device.Release(target);
		return [.. Enumerable.Range(0, directions.Length).Select(i => new Vector4(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) / 255)];
	}
}
