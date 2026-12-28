using System.Reflection;

namespace TaffySharp.Tests.Unit;

/// <summary>Port of the unit tests in upstream <c>src/tree/cache.rs</c>.</summary>
/// <remarks>
/// The upstream tests read private fields of <c>Cache</c>; the C# port keeps the same state in
/// private fields, reached here through reflection.
/// </remarks>
public class CacheTests
{
    private const int CacheSize = 9;

    private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static LayoutInput Input(float width) => new()
    {
        RunMode = RunMode.ComputeSize,
        SizingMode = SizingMode.InherentSize,
        Axis = RequestedAxis.Both,
        KnownDimensions = new Size<float?>(width, null),
        KnownDimensionsAreDefinite = new Size<bool>(true, true),
        ParentSize = Size.None,
        AvailableSpace = Size.MaxContent,
        VerticalMarginsAreCollapsible = Line.False,
    };

    private static LayoutOutput Output(float width) => LayoutOutput.FromOuterSize(new Size<float>(width, width));

    private static LayoutInput PerformLayoutInput(float width, float height)
    {
        LayoutInput input = Input(width);
        input.RunMode = RunMode.PerformLayout;
        input.KnownDimensions = new Size<float?>(width, height);
        input.ParentSize = new Size<float?>(width, height);
        return input;
    }

    /// <summary>Inputs that differ from <c>input</c> only in their mode.</summary>
    private static LayoutInput[] OtherModes(LayoutInput input)
    {
        LayoutInput contentSize = input;
        contentSize.SizingMode = SizingMode.ContentSize;
        LayoutInput both = input;
        both.VerticalMarginsAreCollapsible = Line.True;
        LayoutInput start = input;
        start.VerticalMarginsAreCollapsible = new Line<bool>(true, false);
        LayoutInput end = input;
        end.VerticalMarginsAreCollapsible = new Line<bool>(false, true);
        return new[] { contentSize, both, start, end };
    }

    private static T GetField<T>(Cache cache, string name) => (T)typeof(Cache).GetField(name, Private)!.GetValue(cache)!;

    private static int MeasureEntryCount(Cache cache) => GetField<bool[]>(cache, "_hasMeasureEntry").Count(entry => entry);

    [Fact]
    public void recently_used_measure_entries_get_a_second_chance()
    {
        Cache cache = new();
        for (int width = 0; width < CacheSize; width++)
        {
            cache.Store(Input(width), Output(width));
        }

        cache.Store(Input(CacheSize), Output(CacheSize));

        Assert.Equal(Output(1f), cache.Get(Input(1f)));
        cache.Store(Input(CacheSize + 1), Output(CacheSize + 1));

        Assert.Equal(Output(1f), cache.Get(Input(1f)));
        Assert.Null(cache.Get(Input(2f)));
    }

    [Fact]
    public void storing_an_existing_measurement_updates_it_in_place()
    {
        Cache cache = new();
        cache.Store(Input(1f), Output(1f));
        cache.Store(Input(2f), Output(2f));
        cache.Store(Input(1f), Output(3f));

        Assert.Equal(2, MeasureEntryCount(cache));
        Assert.Equal(Output(3f), cache.Get(Input(1f)));
    }

    [Fact]
    public void measurements_with_margin_collapse_metadata_are_not_cached()
    {
        Cache cache = new();

        LayoutOutput collapseThrough = Output(1f);
        collapseThrough.MarginsCanCollapseThrough = true;
        cache.Store(Input(1f), collapseThrough);
        Assert.Null(cache.Get(Input(1f)));

        LayoutOutput carriedMargin = Output(2f);
        carriedMargin.TopMargin = CollapsibleMarginSet.FromMargin(10f);
        cache.Store(Input(2f), carriedMargin);
        Assert.Null(cache.Get(Input(2f)));
    }

    [Fact]
    public void retrieving_a_measurement_only_marks_its_slot_as_used()
    {
        Cache cache = new();
        cache.Store(Input(1f), Output(1f));
        cache.Store(Input(2f), Output(2f));
        FieldInfo recentlyUsed = typeof(Cache).GetField("_recentlyUsedEntries", Private)!;
        recentlyUsed.SetValue(cache, (ushort)0);
        bool[] has = (bool[])GetField<bool[]>(cache, "_hasMeasureEntry").Clone();
        Size<float>[] contents = (Size<float>[])GetField<Size<float>[]>(cache, "_measureContents").Clone();
        Array keys = (Array)GetField<Array>(cache, "_measureKeys").Clone();

        Assert.Equal(Output(1f), cache.Get(Input(1f)));
        Assert.Equal(has, GetField<bool[]>(cache, "_hasMeasureEntry"));
        Assert.Equal(contents, GetField<Size<float>[]>(cache, "_measureContents"));
        Assert.Equal(keys.Cast<object>(), GetField<Array>(cache, "_measureKeys").Cast<object>());
        Assert.NotEqual((ushort)0, (ushort)recentlyUsed.GetValue(cache)!);
    }

    private static byte CacheModeFrom(LayoutInput input)
    {
        MethodInfo method = typeof(Cache).GetMethod("CacheModeFrom", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (byte)method.Invoke(null, new object[] { input })!;
    }

    [Fact]
    public void cache_mode_distinguishes_every_combination_of_inputs()
    {
        byte[] modes = new byte[8];
        for (int index = 0; index < modes.Length; index++)
        {
            LayoutInput input = Input(1f);
            input.SizingMode = (index & 1) == 0 ? SizingMode.ContentSize : SizingMode.InherentSize;
            input.VerticalMarginsAreCollapsible = new Line<bool>((index & 2) != 0, (index & 4) != 0);
            modes[index] = CacheModeFrom(input);
        }

        for (int index = 0; index < modes.Length; index++)
        {
            Assert.DoesNotContain(modes[index], modes.Take(index));
        }
    }

    [Fact]
    public void retrieving_with_a_different_mode_misses_and_keeps_the_entries()
    {
        Cache cache = new();
        cache.Store(PerformLayoutInput(100f, 50f), Output(1f));
        cache.Store(Input(1f), Output(2f));

        foreach (LayoutInput other in OtherModes(PerformLayoutInput(100f, 50f)))
        {
            Assert.Null(cache.Get(other));
        }

        foreach (LayoutInput other in OtherModes(Input(1f)))
        {
            Assert.Null(cache.Get(other));
        }

        Assert.Equal(Output(1f), cache.Get(PerformLayoutInput(100f, 50f)));
        Assert.Equal(Output(2f), cache.Get(Input(1f)));
    }

    [Fact]
    public void storing_with_a_different_mode_drops_the_existing_entries()
    {
        foreach (LayoutInput other in OtherModes(Input(3f)))
        {
            Cache cache = new();
            cache.Store(PerformLayoutInput(100f, 50f), Output(1f));
            cache.Store(Input(1f), Output(2f));

            cache.Store(other, Output(3f));
            Assert.Equal(Output(3f), cache.Get(other));
            Assert.False(GetField<bool>(cache, "_hasFinalLayoutEntry"));
            Assert.Equal(1, MeasureEntryCount(cache));

            // The old entries are gone, even for inputs that have the mode that the cache had before
            cache.Store(Input(4f), Output(4f));
            Assert.Null(cache.Get(PerformLayoutInput(100f, 50f)));
            Assert.Null(cache.Get(Input(1f)));
            Assert.Null(cache.Get(other));
            Assert.Equal(Output(4f), cache.Get(Input(4f)));
        }

        foreach (LayoutInput other in OtherModes(PerformLayoutInput(100f, 50f)))
        {
            Cache cache = new();
            cache.Store(PerformLayoutInput(100f, 50f), Output(1f));
            cache.Store(Input(1f), Output(2f));

            cache.Store(other, Output(3f));
            Assert.Equal(Output(3f), cache.Get(other));
            Assert.Equal(0, MeasureEntryCount(cache));
            Assert.Null(cache.Get(PerformLayoutInput(100f, 50f)));
        }
    }

    [Fact]
    public void hidden_layouts_do_not_affect_the_cache()
    {
        Cache cache = new();
        cache.Store(Input(1f), Output(1f));
        cache.Store(LayoutInput.Hidden, Output(2f));
        Assert.Equal(Output(1f), cache.Get(Input(1f)));
    }

    // mode_change_evictions_are_counted_for_non_empty_caches_only: skipped, it tests a
    // debug-only thread-local counter (cache_mode_change_evictions) that the C# port does not have.
}
