namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A test that needs a GPU: skipped where there is none.</summary>
public class GpuFactAttribute : FactAttribute
{
	public GpuFactAttribute()
	{
		if (!WgpuDevice.IsAvailable)
			Skip = "no GPU adapter";
	}
}

/// <summary>As <see cref="GpuFactAttribute"/>, for a theory.</summary>
public class GpuTheoryAttribute : TheoryAttribute
{
	public GpuTheoryAttribute()
	{
		if (!WgpuDevice.IsAvailable)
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

/// <summary>As <see cref="WindowsGpuFactAttribute"/>, for a theory.</summary>
public sealed class WindowsGpuTheoryAttribute : GpuTheoryAttribute
{
	public WindowsGpuTheoryAttribute()
	{
		if (!OperatingSystem.IsWindows())
			Skip = "needs Windows";
	}
}
