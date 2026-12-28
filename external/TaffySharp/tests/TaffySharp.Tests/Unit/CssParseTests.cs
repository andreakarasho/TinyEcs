namespace TaffySharp.Tests.Unit;

// Css.Parse, the port of taffy's `parse` feature. The tests named like upstream's are ports of the parser tests in
// src/style/alignment.rs, src/style/grid.rs and src/style/mod.rs; the others cover the types upstream tests only
// through its XML fixtures, and the tokenizer.
public class CssParseTests
{
    private static void AssertInvalid<T>(params string[] values)
    {
        foreach (string value in values)
        {
            Assert.False(Css.TryParse(value, out T parsed), $"\"{value}\" parsed as {parsed}");
            Assert.Throws<CssParseException>(() => Css.Parse<T>(value));
        }
    }

    // the names of each line joined by spaces, and the lines by |
    private static string Names(List<List<string>> lineNames) => string.Join("|", lineNames.Select(static names => string.Join(" ", names)));

    [Fact]
    public void parse_align_items_plain()
    {
        Assert.Equal(AlignItems.Start, Css.Parse<AlignItems>("start"));
        Assert.Equal(AlignItems.End, Css.Parse<AlignItems>("end"));
        Assert.Equal(AlignItems.FlexStart, Css.Parse<AlignItems>("flex-start"));
        Assert.Equal(AlignItems.FlexEnd, Css.Parse<AlignItems>("flex-end"));
        Assert.Equal(AlignItems.Center, Css.Parse<AlignItems>("center"));
        Assert.Equal(AlignItems.SelfStart, Css.Parse<AlignItems>("self-start"));
        Assert.Equal(AlignItems.SelfEnd, Css.Parse<AlignItems>("self-end"));
        Assert.Equal(AlignItems.Baseline, Css.Parse<AlignItems>("baseline"));
        Assert.Equal(AlignItems.Stretch, Css.Parse<AlignItems>("stretch"));
    }

    [Fact]
    public void parse_align_items_normal()
    {
        Assert.Equal(AlignItems.Normal, Css.Parse<AlignItems>("normal"));
        Assert.Equal(AlignItems.Normal, Css.Parse<AlignItems>("NORMAL"));
        Assert.Equal(AlignmentSafety.Default, AlignItems.Normal.Safety);
        // `auto` is not an AlignItems keyword: it is null on the *-self styles
        AssertInvalid<AlignItems>("auto");
    }

    [Fact]
    public void parse_align_items_safe()
    {
        Assert.Equal(AlignItems.SafeStart, Css.Parse<AlignItems>("safe start"));
        Assert.Equal(AlignItems.SafeEnd, Css.Parse<AlignItems>("safe end"));
        Assert.Equal(AlignItems.SafeFlexStart, Css.Parse<AlignItems>("safe flex-start"));
        Assert.Equal(AlignItems.SafeFlexEnd, Css.Parse<AlignItems>("safe flex-end"));
        Assert.Equal(AlignItems.SafeSelfStart, Css.Parse<AlignItems>("safe self-start"));
        Assert.Equal(AlignItems.SafeSelfEnd, Css.Parse<AlignItems>("safe self-end"));
        Assert.Equal(AlignItems.SafeCenter, Css.Parse<AlignItems>("safe center"));
    }

    [Fact]
    public void parse_align_items_safe_case_insensitive()
    {
        Assert.Equal(AlignItems.SafeStart, Css.Parse<AlignItems>("SAFE Start"));
        Assert.Equal(AlignItems.SafeFlexEnd, Css.Parse<AlignItems>("Safe FLEX-end"));
    }

    [Fact]
    public void parse_align_items_unsafe()
    {
        static AlignItems Unsafe(AlignItemsKeyword keyword) => new(keyword, AlignmentSafety.Unsafe);
        Assert.Equal(Unsafe(AlignItemsKeyword.Start), Css.Parse<AlignItems>("unsafe start"));
        Assert.Equal(Unsafe(AlignItemsKeyword.End), Css.Parse<AlignItems>("unsafe end"));
        Assert.Equal(Unsafe(AlignItemsKeyword.SelfStart), Css.Parse<AlignItems>("unsafe self-start"));
        Assert.Equal(Unsafe(AlignItemsKeyword.SelfEnd), Css.Parse<AlignItems>("unsafe self-end"));
        Assert.Equal(Unsafe(AlignItemsKeyword.Center), Css.Parse<AlignItems>("unsafe center"));
        // The bare keyword carries no overflow-position modifier
        Assert.Equal(AlignmentSafety.Default, Css.Parse<AlignItems>("start").Safety);
    }

    [Fact]
    public void parse_align_items_rejects_invalid_safe_combos()
    {
        AssertInvalid<AlignItems>("safe stretch", "safe baseline", "safe space-between", "safe", "safe garbage",
            "unsafe stretch", "unsafe baseline", "safe normal", "safe auto", "unsafe normal", "unsafe auto");
    }

    [Fact]
    public void parse_align_content_plain()
    {
        Assert.Equal(AlignContent.Normal, Css.Parse<AlignContent>("normal"));
        Assert.Equal(AlignContent.Normal, Css.Parse<AlignContent>("Normal"));
        Assert.Equal(AlignmentSafety.Default, AlignContent.Normal.Safety);
        Assert.Equal(AlignContent.Start, Css.Parse<AlignContent>("start"));
        Assert.Equal(AlignContent.End, Css.Parse<AlignContent>("end"));
        Assert.Equal(AlignContent.FlexStart, Css.Parse<AlignContent>("flex-start"));
        Assert.Equal(AlignContent.FlexEnd, Css.Parse<AlignContent>("flex-end"));
        Assert.Equal(AlignContent.Center, Css.Parse<AlignContent>("center"));
        Assert.Equal(AlignContent.SpaceBetween, Css.Parse<AlignContent>("space-between"));
        Assert.Equal(AlignContent.SpaceEvenly, Css.Parse<AlignContent>("space-evenly"));
        Assert.Equal(AlignContent.SpaceAround, Css.Parse<AlignContent>("space-around"));
        Assert.Equal(AlignContent.Stretch, Css.Parse<AlignContent>("stretch"));
    }

    [Fact]
    public void parse_align_content_safe()
    {
        Assert.Equal(AlignContent.SafeStart, Css.Parse<AlignContent>("safe start"));
        Assert.Equal(AlignContent.SafeEnd, Css.Parse<AlignContent>("safe end"));
        Assert.Equal(AlignContent.SafeFlexStart, Css.Parse<AlignContent>("safe flex-start"));
        Assert.Equal(AlignContent.SafeFlexEnd, Css.Parse<AlignContent>("safe flex-end"));
        Assert.Equal(AlignContent.SafeCenter, Css.Parse<AlignContent>("safe center"));
    }

    [Fact]
    public void parse_align_content_unsafe()
    {
        Assert.Equal(new AlignContent(AlignContentKeyword.Start, AlignmentSafety.Unsafe), Css.Parse<AlignContent>("unsafe start"));
        Assert.Equal(new AlignContent(AlignContentKeyword.FlexEnd, AlignmentSafety.Unsafe), Css.Parse<AlignContent>("unsafe flex-end"));
    }

    [Fact]
    public void parse_align_content_rejects_invalid_safe_combos()
    {
        AssertInvalid<AlignContent>("safe stretch", "safe space-between", "safe space-evenly", "safe space-around", "safe",
            "unsafe stretch", "unsafe space-between", "safe normal", "unsafe normal", "auto", "baseline", "self-start");
    }

    [Fact]
    public void parse_contain()
    {
        Assert.Equal(Contain.None, Css.Parse<Contain>("none"));
        Assert.Equal(Contain.Layout | Contain.Paint, Css.Parse<Contain>("content"));
        Assert.Equal(Contain.Layout, Css.Parse<Contain>("layout"));
        Assert.Equal(Contain.None, Css.Parse<Contain>("style"));
        Assert.Equal(Contain.Paint, Css.Parse<Contain>("paint"));
        Assert.Equal(Contain.Layout | Contain.Paint, Css.Parse<Contain>("layout paint"));
        Assert.Equal(Contain.Layout | Contain.Paint, Css.Parse<Contain>("paint layout"));
        Assert.Equal(Contain.Layout | Contain.Paint, Css.Parse<Contain>("layout paint style"));
        Assert.Equal(Contain.Layout | Contain.Paint, Css.Parse<Contain>("Paint LAYOUT"));

        AssertInvalid<Contain>("paint paint", "", "banana", "layout layout", "none layout", "layout none",
            "content layout", "layout content", "style style", "layout 1");
    }

    [Fact]
    public void grid_auto_flow_parser()
    {
        Assert.Equal(GridAutoFlow.Row, Css.Parse<GridAutoFlow>("row"));
        Assert.Equal(GridAutoFlow.Column, Css.Parse<GridAutoFlow>("column"));
        Assert.Equal(GridAutoFlow.RowDense, Css.Parse<GridAutoFlow>("dense"));
        Assert.Equal(GridAutoFlow.RowDense, Css.Parse<GridAutoFlow>("row DENSE"));
        Assert.Equal(GridAutoFlow.ColumnDense, Css.Parse<GridAutoFlow>("DeNsE COLUMN"));
        Assert.Equal(GridAutoFlow.ColumnDense, Css.Parse<GridAutoFlow>("column dense"));

        AssertInvalid<GridAutoFlow>("row column", "column row", "row row", "column column", "dense dense",
            "row dense dense", "", "rows", "row 1");
    }

    [Fact]
    public void grid_placement_parser_saturates_numeric_values()
    {
        Assert.Equal(GridPlacement.Line(short.MaxValue), Css.Parse<GridPlacement>("32768"));
        Assert.Equal(GridPlacement.Line(short.MinValue), Css.Parse<GridPlacement>("-32769"));
        Assert.Equal(GridPlacement.Span(ushort.MaxValue), Css.Parse<GridPlacement>("span 65536"));
        Assert.Equal(GridPlacement.NamedLine("line", short.MaxValue), Css.Parse<GridPlacement>("32768 line"));
        Assert.Equal(GridPlacement.NamedSpan("line", ushort.MaxValue), Css.Parse<GridPlacement>("span 65536 line"));
        // beyond the range of int
        Assert.Equal(GridPlacement.Line(short.MaxValue), Css.Parse<GridPlacement>("99999999999999999999"));
        Assert.Equal(GridPlacement.Line(short.MinValue), Css.Parse<GridPlacement>("-99999999999999999999"));
    }

    [Fact]
    public void grid_placement_span_grammar()
    {
        AssertInvalid<GridPlacement>("span", "span -1", "-2 span", "span 0", "span -1 Label", "Label span 2", "2 span Label");

        Assert.Equal(GridPlacement.Auto, Css.Parse<GridPlacement>("AUTO"));
        Assert.Equal(GridPlacement.Line(-2), Css.Parse<GridPlacement>("-2"));
        Assert.Equal(GridPlacement.Span(2), Css.Parse<GridPlacement>("2 SpAn"));
        Assert.Equal(GridPlacement.NamedSpan("Label", 0), Css.Parse<GridPlacement>("span Label"));
        Assert.Equal(GridPlacement.NamedSpan("Label", 2), Css.Parse<GridPlacement>("SPAN Label 2"));
        Assert.Equal(GridPlacement.NamedSpan("Label", 2), Css.Parse<GridPlacement>("2 Label span"));
    }

    [Fact]
    public void grid_placement_lines()
    {
        Assert.Equal(GridPlacement.Auto, Css.Parse<GridPlacement>("auto"));
        Assert.Equal(GridPlacement.Line(3), Css.Parse<GridPlacement>("3"));
        Assert.Equal(GridPlacement.Line(3), Css.Parse<GridPlacement>("+3"));
        Assert.Equal(GridPlacement.Span(3), Css.Parse<GridPlacement>("span 3"));
        Assert.Equal(GridPlacement.NamedLine("header", 0), Css.Parse<GridPlacement>("header"));
        Assert.Equal(GridPlacement.NamedLine("header", 2), Css.Parse<GridPlacement>("header 2"));
        Assert.Equal(GridPlacement.NamedLine("header", -1), Css.Parse<GridPlacement>("-1 header"));

        AssertInvalid<GridPlacement>("", "0", "1.0", "1e1", "2px", "50%", "auto 1", "1 auto", "auto auto", "span auto",
            "1 2", "a b", "span span 2", "\"a\"", "1,2");
    }

    [Fact]
    public void repetition_parser_saturates_numeric_values()
    {
        Assert.Equal(RepetitionCount.Count(ushort.MaxValue), Css.Parse<RepetitionCount>("65536"));

        GridTemplateComponent component = Css.Parse<GridTemplateComponent>("repeat(65536, 1px)");
        Assert.Equal(RepetitionCount.Count(ushort.MaxValue), component.Repetition!.Count);
    }

    [Fact]
    public void repetition_count()
    {
        Assert.Equal(RepetitionCount.Count(3), Css.Parse<RepetitionCount>("3"));
        Assert.Equal(RepetitionCount.AutoFill, Css.Parse<RepetitionCount>("auto-fill"));
        Assert.Equal(RepetitionCount.AutoFit, Css.Parse<RepetitionCount>("auto-fit"));

        AssertInvalid<RepetitionCount>("0", "-1", "1.5", "2.0", "auto", "AUTO-FILL", "3px", "");
    }

    [Fact]
    public void track_sizes_must_be_non_negative()
    {
        AssertInvalid<TrackSizingFunction>("-10px", "-1%", "-1fr", "minmax(-10px, auto)", "minmax(-1%, auto)",
            "minmax(auto, -5%)", "fit-content(-10px)", "fit-content(-5%)");

        foreach (string value in new[] { "0px", "0%", "-0fr", "minmax(0px, 1fr)", "fit-content(0%)" })
        {
            Assert.True(Css.TryParse(value, out TrackSizingFunction _), value);
        }
    }

    [Fact]
    public void track_sizing_functions()
    {
        Assert.Equal(TrackSizingFunction.Length(100f), Css.Parse<TrackSizingFunction>("100px"));
        Assert.Equal(TrackSizingFunction.Percent(0.25f), Css.Parse<TrackSizingFunction>("25%"));
        Assert.Equal(TrackSizingFunction.Fr(2f), Css.Parse<TrackSizingFunction>("2fr"));
        Assert.Equal(TrackSizingFunction.Auto, Css.Parse<TrackSizingFunction>("auto"));
        Assert.Equal(TrackSizingFunction.MinContent, Css.Parse<TrackSizingFunction>("min-content"));
        Assert.Equal(TrackSizingFunction.MaxContent, Css.Parse<TrackSizingFunction>("max-content"));
        Assert.Equal(TrackSizingFunction.FitContent(LengthPercentage.Length(100f)), Css.Parse<TrackSizingFunction>("fit-content(100px)"));
        Assert.Equal(TrackSizingFunction.FitContent(LengthPercentage.Percent(0.5f)), Css.Parse<TrackSizingFunction>("fit-content( 50% )"));
        Assert.Equal(TrackSizingFunction.MinMax(MinTrackSizingFunction.Length(10f), MaxTrackSizingFunction.Fr(1f)),
            Css.Parse<TrackSizingFunction>("minmax(10px, 1fr)"));
        Assert.Equal(TrackSizingFunction.MinMax(MinTrackSizingFunction.MinContent, MaxTrackSizingFunction.FitContentPx(20f)),
            Css.Parse<TrackSizingFunction>("MinMax(min-content,fit-content(20px))"));
        // a block that the input does not close ends with the input, as in CSS
        Assert.Equal(Css.Parse<TrackSizingFunction>("minmax(10px, 1fr)"), Css.Parse<TrackSizingFunction>("minmax(10px, 1fr"));

        Assert.Equal(MinTrackSizingFunction.Percent(0.1f), Css.Parse<MinTrackSizingFunction>("10%"));
        Assert.Equal(MaxTrackSizingFunction.Fr(1.5f), Css.Parse<MaxTrackSizingFunction>("1.5fr"));

        AssertInvalid<TrackSizingFunction>("", "1", "10", "1em", "10PX", "1FR", "Auto", "stretch", "minmax(1fr, 10px)",
            "minmax(10px)", "minmax(10px 1fr)", "minmax(10px, 1fr, 2fr)", "minmax(10px, 1fr) x", "fit-content",
            "fit-content()", "fit-content(1fr)", "fit-content(10px 20px)", "Fit-Content(10px)", "repeat(2, 1fr)", "10px 20px");
        AssertInvalid<MinTrackSizingFunction>("1fr", "fit-content(10px)", "minmax(1px, 2px)");
        AssertInvalid<MaxTrackSizingFunction>("minmax(1px, 2px)");
    }

    [Fact]
    public void grid_template_components()
    {
        Assert.Equal(GridTemplateComponent.Single(TrackSizingFunction.Fr(1f)), Css.Parse<GridTemplateComponent>("1fr"));

        GridTemplateRepetition repeat = Css.Parse<GridTemplateComponent>("repeat(auto-fill, [a b] 100px [c] minmax(0px, 1fr))").Repetition!;
        Assert.Equal(RepetitionCount.AutoFill, repeat.Count);
        Assert.Equal(new[]
        {
            TrackSizingFunction.Length(100f),
            TrackSizingFunction.MinMax(MinTrackSizingFunction.Length(0f), MaxTrackSizingFunction.Fr(1f)),
        }, repeat.Tracks);
        Assert.Equal("a b|c|", Names(repeat.LineNames));

        // the same value built by hand; the parser always gives one group of names for every line
        Assert.Equal(GridTemplateComponent.Repeat(new GridTemplateRepetition(RepetitionCount.Count(2),
                new List<TrackSizingFunction> { TrackSizingFunction.Auto }, new List<List<string>> { new(), new() })),
            Css.Parse<GridTemplateComponent>("REPEAT(2, auto)"));

        AssertInvalid<GridTemplateComponent>("repeat(2)", "repeat(2,)", "repeat(0, 1fr)", "repeat(auto, 1fr)",
            "repeat(2 1fr)", "repeat(2, repeat(2, 1fr))", "repeat(2, [a])", "repeat(2, 1fr) 1fr", "[a] 1fr");
    }

    [Fact]
    public void grid_template_track_lists()
    {
        List<GridTemplateComponent> tracks = Css.ParseGridTemplate("[sidebar-start] 200px [sidebar-end main-start] repeat(2, 1fr) auto", out List<List<string>> names);
        Assert.Equal(3, tracks.Count);
        Assert.Equal(GridTemplateComponent.Single(TrackSizingFunction.Length(200f)), tracks[0]);
        Assert.Equal(RepetitionCount.Count(2), tracks[1].Repetition!.Count);
        Assert.Equal("|", Names(tracks[1].Repetition!.LineNames));
        Assert.Equal(GridTemplateComponent.Single(TrackSizingFunction.Auto), tracks[2]);
        // one group for every line, empty when the line has no name
        Assert.Equal("sidebar-start|sidebar-end main-start||", Names(names));

        tracks = Css.ParseGridTemplate(" 10px/* gap */20% ", out names);
        Assert.Equal(new[] { GridTemplateComponent.Single(TrackSizingFunction.Length(10f)), GridTemplateComponent.Single(TrackSizingFunction.Percent(0.2f)) }, tracks);
        Assert.Equal(3, names.Count);
        Assert.All(names, static group => Assert.Empty(group));

        tracks = Css.ParseGridTemplate("[] 1fr []", out names);
        Assert.Single(tracks);
        Assert.Equal("|", Names(names));

        // "1fr [a] [b]": one bracket group names a line, and the second group is not a track
        foreach (string value in new[] { "", "none", "[a]", "1fr,1fr", "1fr [a b", "[1] 1fr", "[a, b] 1fr", "10", "1fr ]", "1fr [a] [b]", "[a] [b] 1fr" })
        {
            bool ok = Css.TryParseGridTemplate(value, out List<GridTemplateComponent>? parsed, out List<List<string>>? parsedNames);
            if (value == "1fr [a b")
            {
                // an unclosed block ends with the input
                Assert.True(ok);
                Assert.Equal("|a b", Names(parsedNames!));
                continue;
            }
            Assert.False(ok, value);
            Assert.Null(parsed);
            Assert.Null(parsedNames);
            Assert.Throws<CssParseException>(() => Css.ParseGridTemplate(value, out _));
        }
        Assert.False(Css.TryParseGridTemplate(null, out _, out _));
        Assert.Throws<ArgumentNullException>(() => Css.ParseGridTemplate(null!, out _));
    }

    [Fact]
    public void grid_auto_tracks()
    {
        Assert.Equal(new[] { TrackSizingFunction.Length(100f), TrackSizingFunction.MinMax(MinTrackSizingFunction.Length(10f), MaxTrackSizingFunction.Fr(1f)), TrackSizingFunction.Auto },
            Css.ParseGridAutoTracks("100px minmax(10px, 1fr) auto"));

        foreach (string value in new[] { "", " ", "repeat(2, 1fr)", "[a] 1fr", "1fr, 1fr", "none" })
        {
            Assert.False(Css.TryParseGridAutoTracks(value, out List<TrackSizingFunction>? parsed), value);
            Assert.Null(parsed);
            Assert.Throws<CssParseException>(() => Css.ParseGridAutoTracks(value));
        }
        Assert.False(Css.TryParseGridAutoTracks(null, out _));
        Assert.Throws<ArgumentNullException>(() => Css.ParseGridAutoTracks(null!));
    }

    [Fact]
    public void lengths()
    {
        Assert.Equal(LengthPercentage.Length(30f), Css.Parse<LengthPercentage>("30px"));
        Assert.Equal(LengthPercentage.Percent(0.5f), Css.Parse<LengthPercentage>("50%"));
        Assert.Equal(LengthPercentage.Length(-1.5f), Css.Parse<LengthPercentage>("-1.5px"));
        Assert.Equal(LengthPercentage.Length(0f), Css.Parse<LengthPercentage>("0px"));
        AssertInvalid<LengthPercentage>("", "0", "30", "auto", "30em", "30 px", "30px 40px", "calc(1px + 2px)", "px");

        Assert.Equal(LengthPercentageAuto.Auto, Css.Parse<LengthPercentageAuto>("auto"));
        Assert.Equal(LengthPercentageAuto.Length(30f), Css.Parse<LengthPercentageAuto>("30px"));
        Assert.Equal(LengthPercentageAuto.Percent(-0.1f), Css.Parse<LengthPercentageAuto>("-10%"));
        AssertInvalid<LengthPercentageAuto>("", "AUTO", "min-content", "0", "auto auto");

        Assert.Equal(Dimension.Auto, Css.Parse<Dimension>("auto"));
        Assert.Equal(Dimension.Length(12.5f), Css.Parse<Dimension>("12.5px"));
        Assert.Equal(Dimension.Percent(1f), Css.Parse<Dimension>("100%"));
        Assert.Equal(Dimension.MinContent, Css.Parse<Dimension>("min-content"));
        Assert.Equal(Dimension.MaxContent, Css.Parse<Dimension>("max-content"));
        Assert.Equal(Dimension.FitContent, Css.Parse<Dimension>("fit-content"));
        Assert.Equal(Dimension.Stretch, Css.Parse<Dimension>("stretch"));
        Assert.Equal(Dimension.Content, Css.Parse<Dimension>("content"));
        Assert.Equal(Dimension.FitContentPx(100f), Css.Parse<Dimension>("fit-content(100px)"));
        Assert.Equal(Dimension.FitContentPercent(0.3f), Css.Parse<Dimension>("fit-content(30%)"));
        AssertInvalid<Dimension>("", "Auto", "10", "1fr", "fit-content()", "fit-content(auto)", "fit-content(1px) 2px",
            "FIT-CONTENT(1px)", "none");
    }

    [Fact]
    public void available_space()
    {
        Assert.Equal(AvailableSpace.Definite(100f), Css.Parse<AvailableSpace>("100"));
        Assert.Equal(AvailableSpace.Definite(100f), Css.Parse<AvailableSpace>("100px"));
        Assert.Equal(AvailableSpace.Definite(0f), Css.Parse<AvailableSpace>("0"));
        Assert.Equal(AvailableSpace.MinContent, Css.Parse<AvailableSpace>("min-content"));
        Assert.Equal(AvailableSpace.MaxContent, Css.Parse<AvailableSpace>("max-content"));
        AssertInvalid<AvailableSpace>("", "-1", "-1px", "50%", "auto", "MAX-CONTENT");
    }

    [Fact]
    public void keyword_enums()
    {
        Assert.Equal(Display.None, Css.Parse<Display>("none"));
        Assert.Equal(Display.Flex, Css.Parse<Display>("flex"));
        Assert.Equal(Display.Grid, Css.Parse<Display>("GRID"));
        Assert.Equal(Display.Block, Css.Parse<Display>("block"));
        Assert.Equal(Display.FlowRoot, Css.Parse<Display>("Flow-Root"));
        AssertInvalid<Display>("", "inline", "grid-lanes", "flex flex", "flex,", "1", "\u017Flex");

        Assert.Equal(Position.Static, Css.Parse<Position>("static"));
        Assert.Equal(Position.Relative, Css.Parse<Position>("relative"));
        Assert.Equal(Position.Absolute, Css.Parse<Position>("absolute"));
        Assert.Equal(Position.Fixed, Css.Parse<Position>("fixed"));
        Assert.Equal(Position.Sticky, Css.Parse<Position>("sticky"));

        Assert.Equal(BoxSizing.BorderBox, Css.Parse<BoxSizing>("border-box"));
        Assert.Equal(BoxSizing.ContentBox, Css.Parse<BoxSizing>("content-box"));

        Assert.Equal(Overflow.Visible, Css.Parse<Overflow>("visible"));
        Assert.Equal(Overflow.Hidden, Css.Parse<Overflow>("hidden"));
        Assert.Equal(Overflow.Clip, Css.Parse<Overflow>("clip"));
        Assert.Equal(Overflow.Scroll, Css.Parse<Overflow>("scroll"));
        AssertInvalid<Overflow>("auto");

        Assert.Equal(Direction.Ltr, Css.Parse<Direction>("ltr"));
        Assert.Equal(Direction.Rtl, Css.Parse<Direction>("RTL"));

        Assert.Equal(TextAlign.Auto, Css.Parse<TextAlign>("auto"));
        Assert.Equal(TextAlign.LegacyLeft, Css.Parse<TextAlign>("-webkit-left"));
        Assert.Equal(TextAlign.LegacyRight, Css.Parse<TextAlign>("-webkit-right"));
        Assert.Equal(TextAlign.LegacyCenter, Css.Parse<TextAlign>("-webkit-center"));
        AssertInvalid<TextAlign>("left", "center");

        Assert.Equal(Float.Left, Css.Parse<Float>("left"));
        Assert.Equal(Float.Right, Css.Parse<Float>("right"));
        Assert.Equal(Float.None, Css.Parse<Float>("none"));

        Assert.Equal(Clear.Left, Css.Parse<Clear>("left"));
        Assert.Equal(Clear.Right, Css.Parse<Clear>("right"));
        Assert.Equal(Clear.Both, Css.Parse<Clear>("both"));
        Assert.Equal(Clear.None, Css.Parse<Clear>("none"));

        Assert.Equal(FlexDirection.Row, Css.Parse<FlexDirection>("row"));
        Assert.Equal(FlexDirection.Column, Css.Parse<FlexDirection>("column"));
        Assert.Equal(FlexDirection.RowReverse, Css.Parse<FlexDirection>("row-reverse"));
        Assert.Equal(FlexDirection.ColumnReverse, Css.Parse<FlexDirection>("column-reverse"));
    }

    [Fact]
    public void flex_wrap()
    {
        Assert.Equal(FlexWrap.NoWrap, Css.Parse<FlexWrap>("nowrap"));
        Assert.Equal(FlexWrap.Wrap, Css.Parse<FlexWrap>("wrap"));
        Assert.Equal(FlexWrap.WrapReverse, Css.Parse<FlexWrap>("Wrap-Reverse"));
        Assert.Equal(FlexWrap.Balance, Css.Parse<FlexWrap>("balance"));
        Assert.Equal(FlexWrap.Balance, Css.Parse<FlexWrap>("wrap balance"));
        Assert.Equal(FlexWrap.Balance, Css.Parse<FlexWrap>("balance wrap"));
        Assert.Equal(FlexWrap.BalanceReverse, Css.Parse<FlexWrap>("wrap-reverse balance"));
        Assert.Equal(FlexWrap.BalanceReverse, Css.Parse<FlexWrap>("BALANCE wrap-reverse"));

        AssertInvalid<FlexWrap>("", "nowrap wrap", "wrap nowrap", "nowrap balance", "balance nowrap", "wrap wrap",
            "wrap wrap-reverse", "balance balance", "wrap balance wrap", "wrap 1", "reverse");
    }

    [Fact]
    public void tokens()
    {
        // whitespace and comments around and between tokens
        Assert.Equal(Dimension.Length(10f), Css.Parse<Dimension>(" \t\r\n\f10px /* ten */ "));
        Assert.Equal(AlignItems.SafeCenter, Css.Parse<AlignItems>("safe/**/center"));
        Assert.Equal(Dimension.Auto, Css.Parse<Dimension>("auto /* unclosed"));
        AssertInvalid<Dimension>("10 px", "1 0px", "/* only a comment */");

        // preprocessing: CR, FF and CRLF are one newline, NUL is U+FFFD
        Assert.Equal(Dimension.Auto, Css.Parse<Dimension>("\\61\r\nuto"));
        Assert.Equal(Dimension.Auto, Css.Parse<Dimension>("\\61\futo"));
        Assert.Equal(Css.Parse<GridPlacement>("a\uFFFDb"), Css.Parse<GridPlacement>("a\0b"));
        Assert.Equal(Css.Parse<GridPlacement>("a\uFFFD"), Css.Parse<GridPlacement>("a\\\0"));

        // numbers
        Assert.Equal(Dimension.Length(0.5f), Css.Parse<Dimension>(".5px"));
        Assert.Equal(Dimension.Length(5f), Css.Parse<Dimension>("+5px"));
        Assert.Equal(Dimension.Length(-0.5f), Css.Parse<Dimension>("-.5px"));
        Assert.Equal(Dimension.Length(1500f), Css.Parse<Dimension>("1.5e3px"));
        Assert.Equal(Dimension.Length(0.015f), Css.Parse<Dimension>("1.5E-2px"));
        Assert.Equal(Dimension.Length(10f), Css.Parse<Dimension>("1e+1px"));
        Assert.Equal(Dimension.Percent(0.125f), Css.Parse<Dimension>("12.5%"));
        Assert.Equal(Dimension.Length(float.PositiveInfinity), Css.Parse<Dimension>("1e999px"));
        Assert.Equal(Dimension.Length(float.NegativeInfinity), Css.Parse<Dimension>("-1e999px"));
        // "5." is the number 5 and a point, "1e" a dimension with the unit e, "1epx" one with the unit epx
        AssertInvalid<Dimension>("5.px", "1e", "1epx", "--5px", "+-5px", "5 %", "0x10px", "1_000px", "\u0661px");

        // escapes in names
        Assert.Equal(Dimension.Auto, Css.Parse<Dimension>(@"a\75to"));
        Assert.Equal(Dimension.Auto, Css.Parse<Dimension>(@"a\000075 to"));
        Assert.Equal(Dimension.Auto, Css.Parse<Dimension>(@"\61uto"));
        Assert.Equal(Dimension.Length(1f), Css.Parse<Dimension>(@"1\70x"));
        Assert.Equal(GridPlacement.NamedLine("a b", 0), Css.Parse<GridPlacement>(@"a\ b"));
        Assert.Equal(GridPlacement.NamedLine("1st", 0), Css.Parse<GridPlacement>(@"\31st"));
        Assert.Equal(GridPlacement.NamedLine("\uD83D\uDE00\uFFFD", 0), Css.Parse<GridPlacement>("\\1F600\\0"));
        Assert.Equal(GridPlacement.NamedLine("\uC601\uC5ED-1_\u00E9", 2), Css.Parse<GridPlacement>("\uC601\uC5ED-1_\u00E9 2"));
        Assert.Equal(GridPlacement.NamedLine("--main", 0), Css.Parse<GridPlacement>("--main"));
        Assert.Equal(GridPlacement.NamedLine("-a", 0), Css.Parse<GridPlacement>("-a"));

        // tokens no value takes
        AssertInvalid<GridPlacement>("\"a\"", "'a'", "#a", "a()", "(a)", "a)", "]", "{a}", "a;", "a!important", "-", "-->",
            "@a", "1 /");
        AssertInvalid<Dimension>("auto)", "auto]", "auto,", "auto\0");
        // a string is one token: the bracket inside it does not close the block
        Assert.False(Css.TryParseGridTemplate("[a \"]\" b] 1fr", out _, out _));
    }

    [Fact]
    public void api()
    {
        Assert.Throws<ArgumentNullException>(() => Css.Parse<Dimension>(null!));
        Assert.False(Css.TryParse(null, out Dimension value));
        Assert.Equal(default, value);
        Assert.False(Css.TryParse("layout banana", out Contain contain));
        Assert.Equal(default, contain);

        CssParseException error = Assert.Throws<CssParseException>(() => Css.Parse<Dimension>("10em"));
        Assert.Equal("invalid CSS value for Dimension: \"10em\"", error.Message);
        Assert.IsAssignableFrom<FormatException>(error);
        error = Assert.Throws<CssParseException>(() => Css.Parse<Dimension>(new string('x', 1000)));
        Assert.Equal("invalid CSS value for Dimension: \"" + new string('x', 64) + "...\"", error.Message);

        Assert.Throws<NotSupportedException>(() => Css.Parse<int>("1"));
        Assert.Throws<NotSupportedException>(() => Css.TryParse("1", out float _));
        Assert.Throws<NotSupportedException>(() => Css.TryParse(null, out Style? _));

        // a parsed style lays out like one built by hand
        TaffyTree tree = new();
        NodeId child = tree.NewLeaf(new Style
        {
            Size = new Size<Dimension>(Css.Parse<Dimension>("50%"), Css.Parse<Dimension>("auto")),
            Margin = new Rect<LengthPercentageAuto>(Css.Parse<LengthPercentageAuto>("auto"), Css.Parse<LengthPercentageAuto>("auto"),
                Css.Parse<LengthPercentageAuto>("0px"), Css.Parse<LengthPercentageAuto>("0px")),
        });
        NodeId root = tree.NewWithChildren(new Style
        {
            Display = Css.Parse<Display>("flex"),
            Size = new Size<Dimension>(Css.Parse<Dimension>("100px"), Css.Parse<Dimension>("100px")),
        }, child);
        tree.ComputeLayout(root, new Size<AvailableSpace>(Css.Parse<AvailableSpace>("100"), Css.Parse<AvailableSpace>("max-content")));
        Layout layout = tree.Layout(child);
        Assert.Equal((25f, 0f, 50f, 100f), (layout.Location.X, layout.Location.Y, layout.Size.Width, layout.Size.Height));
    }

    [Fact]
    public void readme_example()
    {
        TaffyTree tree = new();
        NodeId item = tree.NewLeaf(new Style
        {
            GridColumn = new Line<GridPlacement>(Css.Parse<GridPlacement>("main"), Css.Parse<GridPlacement>("span 2")),
        });
        NodeId grid = tree.NewWithChildren(new Style
        {
            Display = Css.Parse<Display>("grid"),
            Size = new Size<Dimension>(Css.Parse<Dimension>("300px"), Css.Parse<Dimension>("auto")),
            GridTemplateColumns = Css.ParseGridTemplate("[side] 100px [main] repeat(2, 1fr)", out List<List<string>> columnNames),
            GridTemplateColumnNames = columnNames,
            GridAutoRows = Css.ParseGridAutoTracks("40px"),
        }, item);
        tree.ComputeLayout(grid, Size.MaxContent);
        Layout layout = tree.Layout(item);
        Assert.Equal((100f, 0f, 200f, 40f), (layout.Location.X, layout.Location.Y, layout.Size.Width, layout.Size.Height));
    }

    [Fact]
    public void lengths_print_without_regard_to_culture()
    {
        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("1.5px", Dimension.Length(1.5f).ToString());
            Assert.Equal("12.5%", LengthPercentage.Percent(0.125f).ToString());
            Assert.Equal(Dimension.Length(1.5f), Css.Parse<Dimension>(Dimension.Length(1.5f).ToString()));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }
}
