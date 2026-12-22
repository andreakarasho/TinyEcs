namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A test that needs a GPU: skipped where there is none.</summary>
public class GpuFactAttribute : FactAttribute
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

/// <summary>A test that needs a GPU and Windows: skipped elsewhere.</summary>
public sealed class WindowsGpuFactAttribute : GpuFactAttribute
{
	public WindowsGpuFactAttribute()
	{
		if (!OperatingSystem.IsWindows())
			Skip = "needs Windows";
	}
}

/// <summary>A theory that needs a GPU: skipped where there is none.</summary>
public sealed class GpuTheoryAttribute : TheoryAttribute
{
	public GpuTheoryAttribute()
	{
		if (!RenderDevice.IsAvailable)
			Skip = "no GPU adapter";
	}
}
