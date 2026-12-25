using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

public class ViewportNodeTests : UiScene
{
	private Handle<Image> _image;

	private EntityView Spawn(bool withImage = true)
	{
		Start();
		_image = _h.Images.Add(Image.NewRenderTarget(7, 7));
		var camera = _h.App.GetWorld().Entity().Set(new Camera2d())
			.Set(new Camera { Order = -1, ClearColor = ClearColorConfig.Custom(Color.Blue), Target = withImage ? new() { Image = _image } : default });
		if (!withImage)
			camera.Get<Camera>().IsActive = false;
		// Behind the first camera's black, 10 wide at the centre of both.
		_h.Spawn(Sprite.FromColor(Color.Red, new(10, 10)), new Transform { Scale = Vector3.One });
		return Node(10, 20, 40, 30).Set(new ViewportNode { Camera = camera.ID });
	}

	private (int, int) Size()
	{
		Assert.True(_h.Images.TryGet(_image, out var image));
		return (image.Width, image.Height);
	}

	[GpuFact]
	public void TheImageGetsTheSizeOfTheNodeAndIsShownPixelForPixel()
	{
		var node = Spawn();
		Frames(4);
		Assert.Equal((40, 30), Size());
		Is(Blue, (10, 20), (49, 49), (24, 35), (35, 35), (30, 29), (30, 40));
		Is(Red, (25, 35), (34, 35), (30, 30), (30, 39));

		node.Get<UiNode>().Width = Val.Px(60);
		node.SetChanged<UiNode>();
		_h.App.GetResource<UiZoom>().Value = 1.5f;
		Frames(4);
		Assert.Equal((90, 45), Size());
		Is(Blue, (15, 30), (99, 74));
	}

	[GpuFact]
	public void OfTwoNodesOfACameraTheLastToChangeGivesTheSize()
	{
		var first = Spawn();
		var second = Node(60, 20, 20, 10).Set(new ViewportNode { Camera = first.Get<ViewportNode>().Camera });
		Frames(4);
		Assert.Contains(Size(), new[] { (40, 30), (20, 10) });
		var size = Size();
		// It does not go back and forth.
		for (var i = 0; i < 4; i++)
		{
			Frames(1);
			Assert.Equal(size, Size());
		}
		first.Get<UiNode>().Width = Val.Px(50);
		first.SetChanged<UiNode>();
		Frames(2);
		Assert.Equal((50, 30), Size());
		second.Set(new ViewportNode { Camera = first.Get<ViewportNode>().Camera });
		Frames(2);
		Assert.Equal((20, 10), Size());
	}

	[GpuFact]
	public void ACameraThatDrawsWhereTheUiIsPaintedKeepsItsSize()
	{
		Start();
		var camera = _h.App.GetWorld().Entity().Set(new Camera2d()).Set(new Camera { Order = 1, ClearColor = ClearColorConfig.None, Target = new() { Image = _h.Target } });
		Node(10, 20, 40, 30).Set(new ViewportNode { Camera = camera.ID });
		Box(60, 60, 10, 10, Green);
		for (var i = 0; i < 4; i++)
			_h.Frame();
		Assert.True(_h.Images.TryGet(_h.Target, out var image));
		Assert.Equal((100, 100), (image.Width, image.Height));
		Is(Green, (65, 65));
	}

	[GpuFact]
	public void WithoutAnImageOrACameraNothingHappens()
	{
		var node = Spawn(withImage: false);
		Frames(3);
		Assert.Equal((7, 7), Size());
		Assert.False(node.Has<UiImage>());
		_h.App.GetWorld().Delete(node.Get<ViewportNode>().Camera);
		Frames(3);
		node.Get<ViewportNode>().Camera = 0;
		Frames(3);
	}

	[GpuFact]
	public void AnOwnUiImageOfTheSameImageStays()
	{
		var node = Spawn();
		var own = new UiImageDraw { Image = _image, Opacity = 0.5f };
		node.Set(new UiImage { ImageData = own });
		Frames(4);
		Assert.Same(own, node.Get<UiImage>().ImageData);
		Near(new(0, 0, 127.5f, 255), At(12, 22));
	}
}
