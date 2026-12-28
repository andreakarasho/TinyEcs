namespace TaffySharp.Tests.Unit;

// Port of the unit tests in upstream src/compute/grid/types/named.rs.
public class NamedGridTests
{
    private static NamedLineResolver Resolver(ushort explicitTrackCount)
    {
        NamedLineResolver resolver = NamedLineResolver.New(Style.Default, 0, 0);
        resolver.SetExplicitColumnCount(explicitTrackCount);
        return resolver;
    }

    private static short ResolvedStartLine(NamedLineResolver resolver, GridPlacement placement)
    {
        GenericGridPlacement<GridLine> start = resolver.ResolveColumnNames(new Line<GridPlacement>(placement, GridPlacement.Auto)).Start;
        Assert.True(start.IsLine, "expected a resolved line");
        return start.LineValue.AsI16();
    }

    private static short ResolvedEndLine(NamedLineResolver resolver, GridPlacement placement)
    {
        GenericGridPlacement<GridLine> end = resolver.ResolveColumnNames(new Line<GridPlacement>(GridPlacement.Auto, placement)).End;
        Assert.True(end.IsLine, "expected a resolved line");
        return end.LineValue.AsI16();
    }

    private static GridPlacement NamedLine(string name, short index) => GridPlacement.NamedLine(name, index);

    private static GenericGridPlacement<GridLine> NonNamedLine(short line) => GenericGridPlacement<GridLine>.Line(new GridLine(line));

    private static GridLine MaxOzGridLine(ushort explicitTrackCount) => new OriginZeroLine(GridConstants.MaxOzLine).IntoGridLine(explicitTrackCount);

    [Fact]
    public void extreme_missing_named_line_indices_do_not_overflow()
    {
        // Lines are clamped to the limits of the grid, in the same way as `GridLine::into_origin_zero_line`
        NamedLineResolver resolver = Resolver(10_000);
        Assert.Equal(MaxOzGridLine(10_000).AsI16(), ResolvedStartLine(resolver, NamedLine("missing", short.MaxValue)));
        Assert.Equal(
            new OriginZeroLine(GridConstants.MinOzLine).IntoGridLine(10_000).AsI16(),
            ResolvedStartLine(resolver, NamedLine("missing", short.MinValue)));
    }

    [Fact]
    public void large_named_span_does_not_wrap_negative()
    {
        NamedLineResolver resolver = Resolver(10_000);
        Line<GenericGridPlacement<GridLine>> resolved = resolver.ResolveColumnNames(
            new Line<GridPlacement>(GridPlacement.Line(1), GridPlacement.NamedSpan("missing", ushort.MaxValue)));
        Assert.True(resolved.End.IsLine, "expected a resolved line");
        Assert.Equal(MaxOzGridLine(10_000), resolved.End.LineValue);
    }

    [Fact]
    public void area_lines_saturate_when_converted_to_grid_lines()
    {
        Style style = new()
        {
            GridTemplateAreas = new GridTemplateAreas
            {
                Areas = { new GridTemplateArea("area", 1, 2, ushort.MaxValue, ushort.MaxValue) },
                RowCount = 1,
                ColumnCount = ushort.MaxValue,
            },
        };
        NamedLineResolver resolver = NamedLineResolver.New(style, 0, 0);
        Assert.Equal(MaxOzGridLine(0).AsI16(), ResolvedStartLine(resolver, NamedLine("area-start", 1)));
        Assert.Equal(MaxOzGridLine(0).AsI16(), ResolvedStartLine(resolver, NamedLine("area", 0)));
    }

    /// <summary>
    /// A resolver for a grid with 4 explicit columns, the passed names for each of the 5 column lines, and a
    /// single grid area named "area" which spans columns 2 and 3 (lines 2 to 4).
    /// </summary>
    private static NamedLineResolver AreaResolver(params string[][] columnLineNames)
    {
        Assert.Equal(5, columnLineNames.Length);
        Style style = new()
        {
            GridTemplateColumnNames = columnLineNames.Select(names => names.ToList()).ToList(),
            GridTemplateAreas = new GridTemplateAreas
            {
                Areas = { new GridTemplateArea("area", 1, 2, 2, 4) },
                RowCount = 1,
                ColumnCount = 4,
            },
        };
        NamedLineResolver resolver = NamedLineResolver.New(style, 0, 0);
        resolver.SetExplicitColumnCount(4);
        resolver.SetExplicitRowCount(1);
        return resolver;
    }

    private static readonly string[] None = Array.Empty<string>();

    [Fact]
    public void bare_ident_resolves_to_area_edge()
    {
        NamedLineResolver resolver = AreaResolver(None, None, None, None, None);
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("area", 0)));
        Assert.Equal(4, ResolvedEndLine(resolver, NamedLine("area", 0)));

        Line<GenericGridPlacement<GridLine>> rows = resolver.ResolveRowNames(new Line<GridPlacement>(NamedLine("area", 0), NamedLine("area", 0)));
        Assert.Equal(NonNamedLine(1), rows.Start);
        Assert.Equal(NonNamedLine(2), rows.End);
    }

    [Fact]
    public void bare_ident_resolves_to_edge_of_implicitly_named_area()
    {
        NamedLineResolver resolver = AreaResolver(None, new[] { "foo-start" }, new[] { "foo-start" }, new[] { "foo-end" }, new[] { "foo-end" });
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("foo", 0)));
        Assert.Equal(4, ResolvedEndLine(resolver, NamedLine("foo", 0)));
    }

    [Fact]
    public void area_edges_are_lines_named_with_start_and_end_suffixes()
    {
        NamedLineResolver resolver = AreaResolver(None, None, None, None, None);
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("area-start", 0)));
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("area-start", 1)));
        Assert.Equal(4, ResolvedStartLine(resolver, NamedLine("area-end", 1)));
        Assert.Equal(4, ResolvedStartLine(resolver, NamedLine("area-end", -1)));
        // There is only one such line, so the second is the first implicit line after the grid
        Assert.Equal(6, ResolvedStartLine(resolver, NamedLine("area-start", 2)));
    }

    [Fact]
    public void area_edges_are_merged_with_explicitly_named_lines()
    {
        // The area's start edge is line 2 and its end edge is line 4
        NamedLineResolver resolver = AreaResolver(
            new[] { "area-start" }, None, new[] { "area-start" }, new[] { "area-end" }, new[] { "area-end" });
        Assert.Equal(1, ResolvedStartLine(resolver, NamedLine("area-start", 1)));
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("area-start", 2)));
        Assert.Equal(3, ResolvedStartLine(resolver, NamedLine("area-start", 3)));
        Assert.Equal(3, ResolvedStartLine(resolver, NamedLine("area-start", -1)));
        Assert.Equal(6, ResolvedStartLine(resolver, NamedLine("area-start", 4)));
        // The area's end edge has the same line number as an explicitly named line
        Assert.Equal(4, ResolvedStartLine(resolver, NamedLine("area-end", 1)));
        Assert.Equal(5, ResolvedStartLine(resolver, NamedLine("area-end", 2)));
        Assert.Equal(6, ResolvedStartLine(resolver, NamedLine("area-end", 3)));
        // A bare ident matches the first line of the edge
        Assert.Equal(1, ResolvedStartLine(resolver, NamedLine("area", 0)));
        Assert.Equal(4, ResolvedEndLine(resolver, NamedLine("area", 0)));

        Line<GenericGridPlacement<GridLine>> span = resolver.ResolveColumnNames(
            new Line<GridPlacement>(GridPlacement.Line(1), GridPlacement.NamedSpan("area-start", 2)));
        Assert.Equal(NonNamedLine(3), span.End);
    }

    [Fact]
    public void area_edges_are_only_matched_by_bare_idents()
    {
        NamedLineResolver resolver = AreaResolver(None, None, None, None, None);
        // There are no lines named "area", so these resolve to implicit lines after the grid
        Assert.Equal(6, ResolvedStartLine(resolver, NamedLine("area", 1)));
        Assert.Equal(7, ResolvedStartLine(resolver, NamedLine("area", 2)));

        Line<GenericGridPlacement<GridLine>> span = resolver.ResolveColumnNames(
            new Line<GridPlacement>(GridPlacement.Line(1), GridPlacement.NamedSpan("area", 0)));
        Assert.Equal(NonNamedLine(6), span.End);
    }

    [Fact]
    public void area_edge_is_the_first_line_with_the_edge_name()
    {
        // Explicit lines named after the area's edges which come after the area's generated lines (lines 2 and
        // 4) don't replace them
        NamedLineResolver resolver = AreaResolver(None, None, new[] { "area-start" }, None, new[] { "area-end" });
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("area", 0)));
        Assert.Equal(4, ResolvedEndLine(resolver, NamedLine("area", 0)));
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("area-start", 1)));
        Assert.Equal(3, ResolvedStartLine(resolver, NamedLine("area-start", 2)));
        Assert.Equal(5, ResolvedStartLine(resolver, NamedLine("area-end", 2)));

        // An explicit line with the same number as the generated line is the same line
        resolver = AreaResolver(None, new[] { "area-start" }, None, new[] { "area-end" }, None);
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("area", 0)));
        Assert.Equal(4, ResolvedEndLine(resolver, NamedLine("area", 0)));
        Assert.Equal(2, ResolvedStartLine(resolver, NamedLine("area-start", 1)));
        Assert.Equal(6, ResolvedStartLine(resolver, NamedLine("area-start", 2)));
        Assert.Equal(6, ResolvedStartLine(resolver, NamedLine("area-end", 2)));
    }
}
