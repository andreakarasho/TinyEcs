namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A test that needs a GPU: skipped where there is none.</summary>
public sealed class GpuFactAttribute : FactAttribute
{
	public GpuFactAttribute()
	{
		if (!RenderDevice.IsAvailable)
			Skip = "no GPU adapter";
	}
}

/// <summary>As <see cref="GpuFactAttribute"/>, for a theory.</summary>
public sealed class GpuTheoryAttribute : TheoryAttribute
{
	public GpuTheoryAttribute()
	{
		if (!RenderDevice.IsAvailable)
			Skip = "no GPU adapter";
	}
}
