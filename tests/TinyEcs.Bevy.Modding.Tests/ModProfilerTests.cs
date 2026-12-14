using System.Diagnostics;
using Xunit;

namespace TinyEcs.Bevy.Modding.Tests;

public sealed class ModProfilerTests
{
    [Fact]
    public void The_worst_call_is_kept_with_its_split()
    {
        var ms = Stopwatch.Frequency / 1000;
        var stat = ModProfiler.Get("worst-test", "sys");
        foreach (var (b, g) in new[] { (1L, 2L), (3 * ms, 4 * ms), (5L, 6L) })
        {
            stat.Calls++;
            stat.Call(b, g, 0);
        }
        Assert.Equal((3 * ms, 4 * ms, 0L), (stat.WorstBuild, stat.WorstGuest, stat.WorstApply));

        var report = ModProfiler.ReportText(Stopwatch.GetTimestamp(), 1);
        Assert.Contains("worst call 7.000 ms (build 3.000 guest 4.000 apply 0.000)", report);
    }
}
