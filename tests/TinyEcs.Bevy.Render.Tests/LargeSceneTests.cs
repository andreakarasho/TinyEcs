using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What is for scenes with very many things costs nothing in a scene that uses none of it.</summary>
public sealed class LargeSceneTests
{
	private static string Of(IEnumerable<string> lines) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines).ReplaceLineEndings("\n"))))[..16];

	/// <summary>Things of each kind that a list has, a sun with shadows, a camera without effects and one with a prepass.</summary>
	private static RenderHarness Create(BlankDevice device)
	{
		RenderHarness h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()).AddPlugin(new WireframePlugin()), device: device);
		var (app, world) = (h.App, h.App.GetWorld());
		var photo = h.Images.Add(new Image { Width = 4, Height = 4, Data = new byte[64] });
		EntityView Add(Mesh mesh, StandardMaterial material, float x) => world.Entity().Set(Transform.FromXYZ(x, 0, 0)).Set(new Mesh3d { Mesh = app.GetResource<Assets<Mesh>>().Add(mesh) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = app.GetResource<Assets<StandardMaterial>>().Add(material) });
		var plastered = Mesh.Cuboid();
		plastered.Uvs1 = plastered.Uvs;
		foreach (var material in new StandardMaterial[] { new(), new() { AlphaMode = AlphaMode.Mask(0.5f) }, new() { AlphaMode = AlphaMode.Blend } })
		{
			Add(Mesh.Cuboid(), material, 0).Set<Wireframe>();
			Add(plastered, material, 1).Set(new Lightmap { Image = photo });
			Add(SkinScene.Bar(), material, 0).Set(SkinScene.Skin(world, new()));
		}
		world.Entity().Set(Transform.FromXYZ(1, 2, 3).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true });
		for (var i = 0; i < 2; i++)
		{
			var camera = world.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Order = i, Target = new() { Image = h.Target } });
			if (i == 1)
				camera.Set(new MotionBlur());
		}
		return h;
	}

	// Written down before there were visibility ranges and occlusion culling. If something else changed what is recorded, look at the lines and write down the new numbers.
	[Theory]
	[BothWays]
	public void WithoutThemItRecordsWhatItDid(bool isOnGpu)
	{
		var device = new BlankDevice { KeepsCommands = true };
		using var h = Create(device);
		h.CullsOnGpu(isOnGpu);
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
		string[] commands = [.. device.Commands.Where(line => !line.StartsWith("group "))];
		string[] shaders = [.. device.Shaders.Where(shader => shader.Contains("fn mesh3d_vertex") && shader.Contains("@vertex")).Concat(device.ComputeShaders.Where(shader => shader.Contains("tinyecs_culling"))).Order(StringComparer.Ordinal)];
		Assert.Equal(isOnGpu ? (514, 20, "5542C2C03C118E47", "1AD857E47BAF2BA6") : (588, 15, "A4A83BBF3279B037", "53F33A033271BBFA"), (commands.Length, shaders.Length, Of(commands), Of(shaders)));
		Assert.DoesNotContain(device.Live, label => label.Contains("range") || label.Contains("pyramid") || label.Contains("occlusion"));
	}
}
