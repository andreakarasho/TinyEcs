namespace TinyEcs.Bevy.UI;

public enum GridBreadthKind : byte { Auto, Px, Percent, Fr, MinContent, MaxContent }

/// <summary>One side of a <see cref="GridTrack"/>. <c>Fr</c> is only valid as the max (as a min it is Auto).</summary>
public readonly record struct GridBreadth(GridBreadthKind Kind, float Value = 0);

public enum GridTrackKind : byte { MinMax, FitContent, Repeat, AutoFill, AutoFit }

/// <summary>One grid track size, or a CSS <c>repeat()</c> of them.</summary>
public sealed record GridTrack
{
	public GridTrackKind Kind { get; private init; }
	/// <summary>The track's size; a plain one has the same on both sides.</summary>
	public GridBreadth Min { get; private init; }
	public GridBreadth Max { get; private init; }
	/// <summary><c>fit-content()</c>: px or percent.</summary>
	public Val Limit { get; private init; }
	/// <summary>A repeat's count (<see cref="GridTrackKind.Repeat"/>) and its tracks, single ones only.</summary>
	public ushort Count { get; private init; }
	public GridTrack[] Tracks { get; private init; } = [];
	/// <summary>A repeat's <c>[name]</c>s, one list per line (<c>Tracks.Length + 1</c>, or none).</summary>
	public string[][] LineNames { get; private init; } = [];

	public static GridTrack Px(float v) => Of(new(GridBreadthKind.Px, v));
	/// <summary>0..100 of the grid container.</summary>
	public static GridTrack Percent(float v) => Of(new(GridBreadthKind.Percent, v));
	/// <summary>A share of the free space.</summary>
	public static GridTrack Fr(float v) => Of(new(GridBreadthKind.Fr, v));
	public static readonly GridTrack Auto = Of(default);
	public static GridTrack Of(GridBreadth b) => new() { Min = b, Max = b };
	public static GridTrack MinMax(GridBreadth min, GridBreadth max) => new() { Min = min, Max = max };
	public static GridTrack FitContent(Val limit) => new() { Kind = GridTrackKind.FitContent, Limit = limit };
	public static GridTrack Repeat(ushort count, params GridTrack[] tracks) => new() { Kind = GridTrackKind.Repeat, Count = count, Tracks = tracks };
	/// <summary>As many as fit; the empty ones stay, or collapse (<paramref name="fit"/>).</summary>
	public static GridTrack AutoRepeat(bool fit, GridTrack[] tracks, string[][]? lineNames = null)
		=> new() { Kind = fit ? GridTrackKind.AutoFit : GridTrackKind.AutoFill, Tracks = tracks, LineNames = lineNames ?? [] };
}

/// <summary>How auto-placed grid items fill the grid (CSS <c>grid-auto-flow</c>).</summary>
public enum GridAutoFlow : byte { Row = 0, Column = 1, RowDense = 2, ColumnDense = 3 }

/// <summary>A named rectangle of a grid (CSS <c>grid-template-areas</c>), in 1-based lines. Its name also names the
/// lines <c>name-start</c> and <c>name-end</c>.</summary>
public readonly record struct GridArea(string Name, ushort RowStart, ushort RowEnd, ushort ColumnStart, ushort ColumnEnd);

/// <summary>The tracks of a <see cref="Display.Grid"/> node (CSS <c>grid-template-*</c>, <c>grid-auto-*</c>).
/// Replace it (with new arrays) through an Insert: an in-place write doesn't relayout.</summary>
public record struct GridTemplate
{
	public GridTrack[]? Columns, Rows;
	/// <summary>The size of implicit tracks, cycled (single tracks only). None: auto.</summary>
	public GridTrack[]? AutoRows, AutoColumns;
	public GridAutoFlow AutoFlow;
	public GridArea[]? Areas;
	/// <summary>The <c>[name]</c>s of each line, in order (index 0: before the first track; a repeat counts as
	/// one entry). Shorter than the lines is fine.</summary>
	public string[][]? ColumnNames, RowNames;
}

/// <summary>Where a grid item goes: 1-based start lines (0: auto-placed, negative: from the end of the explicit
/// grid), spans (0 = 1) and optional end lines (0: use the span). Replace it through an Insert.</summary>
public record struct GridPlacement
{
	public short ColumnStart, RowStart;
	public ushort ColumnSpan, RowSpan;
	public short ColumnEnd, RowEnd;
}

/// <summary><see cref="GridPlacement"/> by name, beside it or alone: a named line, or an area. A name wins over
/// the number of the same side. Replace it through an Insert.</summary>
public record struct GridPlacementNames
{
	public string? ColumnStart, ColumnEnd, RowStart, RowEnd;

	/// <summary>The item fills the area <paramref name="name"/> of <see cref="GridTemplate.Areas"/>.</summary>
	public static GridPlacementNames Area(string name) => new() { ColumnStart = name, ColumnEnd = name, RowStart = name, RowEnd = name };
}
