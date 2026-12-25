using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A test that needs the shader compiler DXC, of the Windows SDK: skipped without it.</summary>
public sealed class DxcFactAttribute : GpuFactAttribute
{
	public DxcFactAttribute()
	{
		if (!File.Exists(DxcTests.Dxc))
			Skip = "no dxcompiler.dll of a Windows SDK";
	}
}

/// <summary>What compiles the shaders of a <see cref="WgpuDevice"/> on DirectX 12. Each device is in a process of its own, as the variable that names the graphics API is read there.</summary>
public sealed class DxcTests : IDisposable
{
	/// <summary>The file of the newest Windows SDK.</summary>
	internal static readonly string Dxc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
		"Windows Kits", "10", "Redist", "D3D", RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(), "dxcompiler.dll");

	private static readonly string s_missing = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "dxcompiler.dll");
	private static readonly Lazy<Drawn> s_withoutFile = new(() => Draw("dx12", s_missing));

	private readonly string _noLibrary = Path.GetTempFileName();

	public DxcTests() => File.WriteAllBytes(_noLibrary, new byte[100]);

	public void Dispose() => File.Delete(_noLibrary);

	private sealed record Drawn(string Api, bool HasDxc, bool IsLoaded, string[] Errors, byte[] Pixels);

	/// <summary>Draws the scene in a process of its own.</summary>
	/// <param name="backend">The graphics API; empty when none is named.</param>
	/// <param name="dxc">The file that the device is given.</param>
	private static Drawn Draw(string backend, string dxc)
	{
		var lines = ChildProcess.Run(nameof(DrawChild), backend, dxc).Split('\n');
		return new(lines[0], bool.Parse(lines[1]), bool.Parse(lines[2]), lines[4..], Convert.FromBase64String(lines[3]));
	}

	/// <summary>Writes the graphics API, whether DXC is used, whether its file is loaded, a picture with lamps, a sun and shadows, and the errors that the game is told.</summary>
	[ChildFact]
	public void DrawChild()
	{
		using var device = WgpuDevice.Create(false, default, ChildProcess.Case);
		using var h = WholeScene.Create(device, hasEffects: false);
		h.Frame();
		h.Frame();
		using var process = Process.GetCurrentProcess();
		var isLoaded = process.Modules.Cast<ProcessModule>().Any(module => string.Equals(module.FileName, ChildProcess.Case, StringComparison.OrdinalIgnoreCase));
		File.WriteAllText(ChildProcess.Result!, string.Join('\n',
			[device.GraphicsApi, device.HasDxc.ToString(), isLoaded.ToString(), Convert.ToBase64String(h.Render.ReadImage(h.Target)), .. h.Errors.Select(e => $"{e.Source}: {e.Error.Message.ReplaceLineEndings(" ")}")]));
	}

	private static void IsThePictureOf(Drawn expected, Drawn drawn)
	{
		Assert.True(expected.Pixels.Chunk(4).Select(pixel => BitConverter.ToInt32(pixel)).Distinct().Count() > 1000, "the picture should show the scene");
		Assert.Equal(expected.Pixels.Length, drawn.Pixels.Length);
		var others = expected.Pixels.Zip(drawn.Pixels, (a, b) => Math.Abs(a - b)).Index().Where(byByte => byByte.Item > 1).ToArray();
		Assert.True(others.Length == 0, $"{others.Length} bytes differ, of pixel and by: {string.Join(", ", others.Take(20).Select(other => $"{other.Index / 4}: {other.Item}"))}");
	}

	[WindowsGpuFact]
	public void WithoutTheFile()
	{
		var drawn = s_withoutFile.Value;
		Assert.Equal("DX12", drawn.Api);
		Assert.False(drawn.HasDxc);
		Assert.Empty(drawn.Errors);
	}

	[DxcFact]
	public void WithTheFile()
	{
		var drawn = Draw("dx12", Dxc);
		Assert.Equal("DX12", drawn.Api);
		Assert.True(drawn.HasDxc);
		Assert.True(drawn.IsLoaded);
		Assert.Empty(drawn.Errors);
		IsThePictureOf(s_withoutFile.Value, drawn);
	}

	[WindowsGpuFact]
	public void WithAFileThatIsNoLibrary()
	{
		var drawn = Draw("dx12", _noLibrary);
		Assert.Equal("DX12", drawn.Api);
		Assert.False(drawn.HasDxc);
		var error = Assert.Single(drawn.Errors);
		Assert.Contains(_noLibrary, error);
		Assert.Contains("FXC", error);
		Assert.Contains("With it: No GPU adapter was found", error);
		IsThePictureOf(s_withoutFile.Value, drawn);
	}

	[WindowsGpuFact]
	public void WithoutANamedBackend()
	{
		var expected = Draw("", s_missing);
		var drawn = Draw("", _noLibrary);
		Assert.Equal(expected.Api, drawn.Api);
		Assert.False(drawn.HasDxc);
		Assert.Equal(expected.Api == "DX12" ? 1 : 0, drawn.Errors.Length);
		IsThePictureOf(expected, drawn);
	}

	[DxcFact]
	public void OnVulkan()
	{
		var drawn = Draw("vulkan", Dxc);
		Assert.Equal("Vulkan", drawn.Api);
		Assert.False(drawn.HasDxc);
		Assert.Empty(drawn.Errors);
	}

	[DxcFact]
	public void LabelsHaveNoColons() => Assert.Equal("a::b", ChildProcess.Run(nameof(LabelChild), "dx12", Dxc));

	/// <summary>Writes the labels of the errors of a good shader and a wrong one, both named a::b.</summary>
	[ChildFact]
	public void LabelChild()
	{
		using var device = WgpuDevice.Create(false, default, ChildProcess.Case);
		Assert.True(device.HasDxc);
		using var h = new RenderHarness(device: device);
		foreach (var body in new[] { "", "oops" })
			device.Release(device.CreateComputePipeline("test", new(new("a::b", null, $$"""@compute @workgroup_size(1) fn compute() { {{body}} }""", []), [])));
		h.Frame();
		File.WriteAllText(ChildProcess.Result!, string.Join('\n', h.Errors.Select(e => e.Source)));
	}
}
