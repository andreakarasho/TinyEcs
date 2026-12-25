using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

public struct Tinted : IUiMaterial<Tinted>
{
	public Vector4 Color;

	public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

	public const string Shader = """
		#import tinyecs::ui_material
		@group(2) @binding(0) var<uniform> color: vec4f;
		@fragment fn fragment(in: UiVertexOutput) -> @location(0) vec4f { return ui_color(color); }
		""";
}

public struct Pictured2 : IUiMaterial<Pictured2>
{
	public Handle<Image> Image;

	public readonly void Bind(ref BindGroupBuilder builder)
	{
		builder.Texture(0, Image);
		builder.Sampler(1, Image);
	}

	public const string Shader = """
		#import tinyecs::ui_material
		@group(2) @binding(0) var image: texture_2d<f32>;
		@group(2) @binding(1) var image_sampler: sampler;
		@fragment fn fragment(in: UiVertexOutput) -> @location(0) vec4f { return ui_color(textureSample(image, image_sampler, in.uv)); }
		""";
}

public class UiMaterialTests : UiScene
{
	private Handle<Shader> AddShader(string source) => _h.App.GetResource<Assets<Shader>>().Add(new() { Source = source });

	private Assets<T> Use<T>(string shader) where T : struct, IUiMaterial<T>
	{
		_h.App.AddPlugin(new UiMaterialPlugin<T> { FragmentShader = AddShader(shader) });
		return _h.App.GetResource<Assets<T>>();
	}

	private static MaterialNode<T> With<T>(Handle<T> material) where T : struct, IUiMaterial<T> => new() { Material = material };

	private static readonly Vector4 LinearRed = new(1, 0, 0, 1), LinearGreen = new(0, 1, 0, 1);

	[GpuFact]
	public void APixelIsWhatTheShaderReturns()
	{
		Start();
		var materials = Use<Tinted>(Tinted.Shader);
		Node(10, 10, 20, 20).Set(With(materials.Add(new() { Color = new(0.5f, 0, 1, 1) })));
		Box(40, 10, 20, 20, White);
		Node(40, 10, 20, 20).Set(With(materials.Add(new() { Color = new(0, 0, 0, 0.5f) })));
		Frames();
		// Linear 0.5 in sRGB; half black over white, blended as the rest of the UI is.
		Near(new(188, 0, 255, 255), At(10, 10));
		Near(new(188, 0, 255, 255), At(29, 29));
		Near(new(127.5f, 127.5f, 127.5f, 255), At(50, 20));
		Is(Black, (9, 10), (10, 9), (30, 29), (29, 30));
	}

	[GpuFact]
	public void OneThatShowsWhatTheUiIsPaintedToIsLeftOut()
	{
		Start();
		Node(10, 10, 20, 20).Set(With(Use<Pictured2>(Pictured2.Shader).Add(new() { Image = _h.Target })));
		Box(60, 60, 10, 10, Green);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Is(Green, (65, 65));
		Is(Black, (20, 20));
		Assert.Contains("cannot be read while it is drawn to", Assert.Single(_h.Errors).Error.Message);
	}

	[GpuFact]
	public void WhatIsLeftWhenTheLastOneIsRemovedIsPaintedAgain()
	{
		Start();
		var red = Use<Tinted>(Tinted.Shader).Add(new() { Color = LinearRed });
		var picture = Use<Pictured2>(Pictured2.Shader).Add(new() { Image = _h.Images.Add(Image.FromPixels(1, 1, [0, 255, 0, 255])) });
		var node = Node(10, 10, 20, 20).Set(With(red));
		Frames();
		node.Set(With(picture));
		Frames();
		Is(Green, (20, 20));
		node.Unset<MaterialNode<Pictured2>>();
		Frames();
		Is(UiColor.Red, (20, 20));
		node.Unset<MaterialNode<Tinted>>();
		Frames();
		Is(Black, (20, 20));
		Assert.False(node.Has<UiCustom>());
	}

	/// A control is there for the pointer, whatever it paints.
	[GpuFact]
	public void AButtonHasItsMaterialAndIsAPickSurfaceWithoutIt()
	{
		Start();
		var red = Use<Tinted>(Tinted.Shader).Add(new() { Color = LinearRed });
		var node = Node(10, 10, 20, 20).Set(new Button()).Set(With(red));
		Frames();
		Is(Red, (20, 20));
		node.Unset<MaterialNode<Tinted>>();
		Frames();
		Is(Black, (20, 20));
		Assert.True(node.Has<UiCustom>() && node.Get<UiCustom>().Data is null);
	}

	[GpuFact]
	public void ItLiesOverTheBackgroundAndUnderTheChildrenInsideTheClip()
	{
		Start();
		var red = Use<Tinted>(Tinted.Shader).Add(new() { Color = LinearRed });
		var clip = Box(0, 0, 30, 30, Blue);
		Clip(clip);
		var node = Child(clip, 60, 20, Green).Set(With(red));
		Child(node, 10, 10, White);
		Box(60, 60, 10, 10, Green);
		Frames();
		Is(White, (0, 0), (9, 9));
		Is(UiColor.Red, (10, 0), (29, 19), (0, 10));
		Is(Blue, (0, 20), (29, 29));
		Is(Black, (30, 0), (40, 10));
		Is(Green, (65, 65));
	}

	private const string Shape = """
		#import tinyecs::ui_material
		@group(2) @binding(0) var<uniform> color: vec4f;
		@fragment fn fragment(in: UiVertexOutput) -> @location(0) vec4f {
		    let p = in.uv * in.size;
		    let b = in.border_widths * in.size.xxyy;
		    if (p.x < b.x) { return vec4f(1, 0, 0, 1); }
		    if (p.x > in.size.x - b.y) { return vec4f(0, 1, 0, 1); }
		    if (p.y < b.z) { return vec4f(0, 0, 1, 1); }
		    if (p.y > in.size.y - b.w) { return vec4f(1, 1, 1, 1); }
		    // Top left, top right, bottom right, bottom left.
		    return vec4f(in.border_radius_x.xyz / 20.0, 1.0) * f32(all(in.border_radius_x == in.border_radius_y));
		}
		""";

	[GpuFact]
	public void TheShaderKnowsTheShapeInPixels()
	{
		Start();
		_h.App.GetResource<UiZoom>().Value = 2;
		var material = Use<Tinted>(Shape).Add(new());
		var node = Node(0, 0, 40, 40).Set(With(material)).Set(new BorderRadius { TopLeft = 2, TopRight = 4, BottomRight = 6, BottomLeft = 1 });
		node.Get<UiNode>().Border = new UiRect(Val.Px(1), Val.Px(2), Val.Px(3), Val.Px(4));
		Frames();
		Is(Red, (0, 40), (1, 40));
		Is(Green, (76, 40), (79, 40));
		Is(Blue, (2, 0), (2, 5), (75, 5));
		Is(White, (2, 79), (40, 72));
		Near(new(4 / 20f * 255, 8 / 20f * 255, 12 / 20f * 255, 255), At(40, 40));
	}

	[GpuTheory]
	[InlineData(1), InlineData(0.5f)]
	public void AMaterialTurnsWithItsNodeAndUiShapeCutsIt(float scale)
	{
		Start();
		var material = Use<Tinted>(Tinted.Shader.Replace("ui_color(color)", "ui_color(vec4f(step(vec2f(0.5), in.uv), 1.0, ui_shape(in)))")).Add(new());
		var radius = new BorderRadius { TopLeft = 20, TopRight = 5, BottomLeft = 0, BottomRight = 12 };
		UiTransform turned = new() { Rotation = 0.5f, Scale = new(scale) };
		var clip = Node(0, 0, 45, 100).Set(UiTransform.FromRotation(0.1f));
		Clip(clip);
		Child(clip, 40, 40).Set(With(material)).Set(radius).Set(turned);
		var other = Node(50, 0, 45, 100).Set(UiTransform.FromRotation(0.1f));
		Clip(other);
		Child(other, 40, 40, White).Set(radius).Set(turned);
		Frames();
		var blues = 0;
		for (var y = 0; y < 100; y++)
		for (var x = 0; x < 45; x++)
		{
			// A material stops at the edge, where a background goes on for half a pixel.
			var (own, background) = (At(x, y).Z, At(x + 50, y).Z);
			Assert.True(MathF.Abs(own - background) <= 4 || own == 0 && background < 180, $"({x}, {y}): {At(x, y)}, a background {At(x + 50, y)}");
			blues += At(x, y).Z > 128 ? 1 : 0;
		}
		Assert.InRange(blues, 1300 * scale * scale, 1600 * scale * scale);
		// Its own top left is where it turned to, its bottom right opposite of that.
		var middle = Vector2.Transform(new(20, 20), Matrix3x2.CreateRotation(0.1f, new(22.5f, 50)));
		var way = Vector2.Transform(new Vector2(10 * scale), Matrix3x2.CreateRotation(0.6f));
		Assert.True(At((int)(middle.X - way.X), (int)(middle.Y - way.Y)) is { X: 0, Y: 0, Z: > 250 });
		Assert.True(At((int)(middle.X + way.X), (int)(middle.Y + way.Y)) is { X: > 250, Y: > 250, Z: > 250 });
	}

	[GpuFact]
	public void UiShapeRoundsAsABackgroundDoes()
	{
		Start();
		var material = Use<Tinted>(Tinted.Shader.Replace("ui_color(color)", "ui_color(vec4f(1, 0, 0, ui_shape(in)))")).Add(new());
		var radius = new BorderRadius { TopLeft = 20, TopRight = 5, BottomLeft = 0, BottomRight = 12 };
		Node(0, 0, 40, 40).Set(With(material)).Set(radius);
		Box(50, 0, 40, 40, Red).Set(radius);
		Frames();
		for (var y = 0; y < 40; y++)
		{
			for (var x = 0; x < 40; x++)
				Near(At(x + 50, y), At(x, y), 2);
		}
		Is(Black, (0, 0), (39, 39));
		Is(Red, (0, 39), (20, 20));
	}

	[GpuFact]
	public void ItFollowsItsComponentAndItsAsset()
	{
		Start();
		var materials = Use<Tinted>(Tinted.Shader);
		var (red, green) = (materials.Add(new() { Color = LinearRed }), materials.Add(new() { Color = LinearGreen }));
		var node = Box(0, 0, 10, 10, White).Set(With(red));
		Frames();
		Is(Red, (5, 5));
		// In place: no Changed, no new layout.
		node.Get<MaterialNode<Tinted>>().Material = green;
		Frames(1);
		Is(Green, (5, 5));
		materials.GetMut(green).Color = new(0, 0, 1, 1);
		Frames(1);
		Is(Blue, (5, 5));
		materials.Remove(green);
		Frames(1);
		Is(White, (5, 5));
		node.Set(With(red));
		Frames();
		Is(Red, (5, 5));
		node.Unset<MaterialNode<Tinted>>();
		Frames();
		Is(White, (5, 5));
		Assert.False(node.Has<UiCustom>());
		node.Set(With(red));
		Frames();
		node.Delete();
		Frames();
		Is(Black, (5, 5));
	}

	[GpuFact]
	public void AnotherKindOfMaterialTakesThePlace()
	{
		Start();
		var red = Use<Tinted>(Tinted.Shader).Add(new() { Color = LinearRed });
		var picture = _h.App.GetResource<Assets<Image>>().Add(Image.FromPixels(1, 1, [0, 255, 0, 255]));
		var green = Use<Pictured2>(Pictured2.Shader).Add(new() { Image = picture });
		var node = Node(0, 0, 10, 10).Set(With(red));
		Frames();
		Is(Red, (5, 5));
		node.Set(With(green));
		node.Unset<MaterialNode<Tinted>>();
		Frames();
		Is(Green, (5, 5));
		// Its image is gone: skipped without a report, as any material.
		_h.App.GetResource<Assets<Image>>().Remove(picture);
		Frames();
		Is(Black, (5, 5));
	}

	[GpuFact]
	public void NeighboursWithOneMaterialAreOneDrawAndTheOrderIsKept()
	{
		Start();
		var materials = Use<Tinted>(Tinted.Shader);
		var (red, green) = (materials.Add(new() { Color = LinearRed }), materials.Add(new() { Color = LinearGreen }));
		Node(0, 0, 20, 20).Set(With(red));
		Node(20, 0, 20, 20).Set(With(red));
		Node(10, 0, 5, 20).Set(With(green));
		Box(30, 0, 5, 20, White);
		Node(32, 0, 2, 20).Set(With(red));
		Frames();
		Is(Red, (9, 5), (15, 5), (29, 5), (32, 5), (33, 5), (39, 5));
		Is(Green, (10, 5), (14, 5));
		Is(White, (30, 5), (31, 5), (34, 5));
		IsSound();
		var list = new UiPaintList(new(new FontTextMeasurer(_h.App.GetResource<UiFontRegistry>()), new GlyphAtlas(4096)), _h.Render.App.GetResource<GpuImages>());
		list.Build(_h.Render.App.GetResource<ExtractedUi>(), 100, 100);
		Assert.Equal([2, 1, 1, 1], list.Steps.Select(s => s.Count));
	}

	[GpuFact]
	public void WhatIsWrongIsReportedAndTheRestGoesOn()
	{
		Start();
		var broken = Use<Tinted>("#import tinyecs::ui_material\n@fragment fn fragment(in: UiVertexOutput) -> @location(0) vec4f { return nothing; }").Add(new());
		Node(0, 0, 10, 10).Set(With(broken));
		Box(20, 0, 10, 10, Red);
		_h.App.AddPlugin(new UiMaterialPlugin<Pictured2>());
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Is(Red, (25, 5));
		Is(Black, (5, 5));
		Assert.Contains(_h.Errors, e => e.Source.Contains("Tinted"));
		Assert.Contains(_h.Errors, e => e.Error.Message.Contains("no FragmentShader"));
	}

	[GpuFact]
	public void AVertexShaderOfItsOwnMovesIt()
	{
		Start();
		var vertex = AddShader("""
			#import tinyecs::ui_material
			@vertex fn vertex(@builtin(vertex_index) corner: u32, @builtin(instance_index) node: u32) -> UiVertexOutput {
			    var out = ui_material_vertex(corner, node);
			    out.position.x += 1.0; // half of the output
			    return out;
			}
			""");
		_h.App.AddPlugin(new UiMaterialPlugin<Tinted> { FragmentShader = AddShader(Tinted.Shader), VertexShader = vertex });
		Node(0, 0, 10, 10).Set(With(_h.App.GetResource<Assets<Tinted>>().Add(new() { Color = LinearRed })));
		Frames();
		Is(Red, (50, 0), (59, 9));
		Is(Black, (5, 5), (60, 5));
	}

	[Fact]
	public void ItNeedsTheUiRenderPlugin()
		=> Assert.Throws<InvalidOperationException>(() => new App().AddPlugin(new UiMaterialPlugin<Tinted>()));
}
