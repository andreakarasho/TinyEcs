using System.Diagnostics;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The part of a test that <see cref="ChildProcess"/> runs: skipped in the suite's own process.</summary>
public sealed class ChildFactAttribute : FactAttribute
{
	public ChildFactAttribute()
	{
		if (ChildProcess.Argument is null)
			Skip = "run by another test, in its own process";
	}
}

/// <summary>Runs one test of this assembly in a process of its own.</summary>
public static class ChildProcess
{
	private const string Variable = "TINYECS_TEST_CHILD";

	/// <summary>What <see cref="Run"/> gave to this process; null in the one that runs the suite.</summary>
	public static string? Argument => Environment.GetEnvironmentVariable(Variable);

	/// <summary>Fails with its output when the test does, or ends the process.</summary>
	public static void Run(string test, string argument, string? backend = null)
	{
		var start = new ProcessStartInfo("dotnet", ["vstest", typeof(ChildProcess).Assembly.Location, $"/Tests:{test}"])
		{
			RedirectStandardOutput = true,
			Environment = { [Variable] = argument },
		};
		if (backend is not null)
			start.Environment["WGPU_BACKEND"] = backend;
		using var child = Process.Start(start)!;
		var output = child.StandardOutput.ReadToEnd();
		child.WaitForExit();
		Assert.True(child.ExitCode == 0, output);
	}
}
