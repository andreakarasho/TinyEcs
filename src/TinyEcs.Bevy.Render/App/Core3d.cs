namespace TinyEcs.Bevy.Render;

/// <summary>The sets of <see cref="RenderSteps.Core3d"/>, in this order. After them the camera's texture goes over its output.</summary>
public static class Core3dSets
{
	/// <summary>Draws the shadow maps of this camera alone.</summary>
	public static readonly SystemSet Shadows = new("core3d:shadows");
	/// <summary>Draws what is opaque a first time, for cameras with an effect that has to know how far away each pixel is, which way it faces or how it moved.</summary>
	public static readonly SystemSet Prepass = new("core3d:prepass");
	/// <summary>Draws the phases of the view.</summary>
	public static readonly SystemSet MainPass = new("core3d:main-pass");
	/// <summary>For what changes the picture of one camera.</summary>
	public static readonly SystemSet PostProcess = new("core3d:post-process");
}

internal static class Core3d
{
	public static void Build(App render)
	{
		render.ConfigureSets(Core3dSets.Shadows, Core3dSets.Prepass, Core3dSets.MainPass, Core3dSets.PostProcess).Chain();
		// A chain does not reach across a set without systems, as Prepass may be.
		render.ConfigureSets(Core3dSets.Shadows).Before(Core3dSets.MainPass);
		Core2d.AddPasses(render, RenderSteps.Core3d, Core3dSets.MainPass, Core3dSets.PostProcess);
	}
}
