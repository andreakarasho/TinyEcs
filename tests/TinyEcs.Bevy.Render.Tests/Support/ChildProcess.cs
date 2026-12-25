using System.Diagnostics;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The part of a test that <see cref="ChildProcess"/> runs: skipped in the suite's own process.</summary>
public sealed class ChildFactAttribute : FactAttribute
{
	public ChildFactAttribute()
	{
		if (ChildProcess.Result is null)
			Skip = "run by another test, in its own process";
	}
}

/// <summary>Runs one test of this assembly in a process of its own.</summary>
public static class ChildProcess
{
	private const string Variable = "TINYECS_TEST_CHILD", CaseVariable = "TINYECS_TEST_CASE";

	/// <summary>File for what the test found, written as its last step; null in the process that runs the suite.</summary>
	public static string? Result => Environment.GetEnvironmentVariable(Variable);

	/// <summary>Which case the test is to run.</summary>
	public static string? Case => Environment.GetEnvironmentVariable(CaseVariable);

	/// <summary>Returns what the test wrote. Fails with its output when the test failed, ended the process, or did not run to its end.</summary>
	public static string Run(string test, string? backend = null, string? @case = null)
	{
		var file = Path.GetTempFileName();
		var start = new ProcessStartInfo("dotnet", ["vstest", typeof(ChildProcess).Assembly.Location, $"/Tests:{test}"])
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true, // where wgpu says why it ended the process
			Environment = { [Variable] = file },
		};
		if (backend is not null)
			start.Environment["WGPU_BACKEND"] = backend;
		if (@case is not null)
			start.Environment[CaseVariable] = @case;
		try
		{
			using var child = Process.Start(start)!;
			var errors = child.StandardError.ReadToEndAsync(); // beside the other, or a full pipe stops the child
			var output = child.StandardOutput.ReadToEnd() + errors.Result;
			child.WaitForExit();
			var result = File.ReadAllText(file);
			// The exit code is 0 as well when no test has the name, or it was skipped.
			Assert.True(child.ExitCode == 0 && result != "", output);
			return result;
		}
		finally
		{
			File.Delete(file);
		}
	}
}
