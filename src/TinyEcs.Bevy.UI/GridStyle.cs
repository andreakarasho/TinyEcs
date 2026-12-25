using Tf = TaffySharp;

namespace TinyEcs.Bevy.UI;

/// The grid components -> a Taffy style.
internal static class GridStyle
{
	public static void Apply(Tf.Style s, in GridSpec g, float scale)
	{
		if (g.Template != default)
			Apply(s, g.Template, scale);
		if (g.Place == null && g.Names == null)
			return;
		var p = g.Place ?? default;
		var n = g.Names ?? default;
		s.GridColumn = Line(p.ColumnStart, p.ColumnEnd, p.ColumnSpan, n.ColumnStart, n.ColumnEnd);
		s.GridRow = Line(p.RowStart, p.RowEnd, p.RowSpan, n.RowStart, n.RowEnd);
	}

	// Apart, as it allocates: every element comes by here.
	private static void Apply(Tf.Style s, GridTemplate t, float scale)
	{
		s.GridTemplateColumns = Tracks(t.Columns, scale);
		s.GridTemplateRows = Tracks(t.Rows, scale);
		s.GridAutoColumns = (t.AutoColumns ?? []).Select(c => Size(c, scale)).ToList();
		s.GridAutoRows = (t.AutoRows ?? []).Select(r => Size(r, scale)).ToList();
		s.GridAutoFlow = t.AutoFlow switch
		{
			GridAutoFlow.Column => Tf.GridAutoFlow.Column,
			GridAutoFlow.RowDense => Tf.GridAutoFlow.RowDense,
			GridAutoFlow.ColumnDense => Tf.GridAutoFlow.ColumnDense,
			_ => Tf.GridAutoFlow.Row,
		};
		if (t.Areas is { Length: > 0 } areas)
			s.GridTemplateAreas = new Tf.GridTemplateAreas
			{
				Areas = areas.Select(a => new Tf.GridTemplateArea(a.Name, a.RowStart, a.RowEnd, a.ColumnStart, a.ColumnEnd)).ToList(),
				RowCount = (ushort)(areas.Max(a => a.RowEnd) - 1),
				ColumnCount = (ushort)(areas.Max(a => a.ColumnEnd) - 1),
			};
		s.GridTemplateColumnNames = Names(t.Columns, t.ColumnNames);
		s.GridTemplateRowNames = Names(t.Rows, t.RowNames);
	}

	private static Tf.Line<Tf.GridPlacement> Line(short start, short end, ushort span, string? nameStart, string? nameEnd)
	{
		var hasEnd = end != 0 || nameEnd != null;
		return new(
			nameStart != null ? Tf.GridPlacement.NamedLine(nameStart, 0)
				: start != 0 ? Tf.GridPlacement.Line(start)
				: hasEnd && span > 1 ? Tf.GridPlacement.Span(span)
				: Tf.GridPlacement.Auto,
			nameEnd != null ? Tf.GridPlacement.NamedLine(nameEnd, 0)
				: end != 0 ? Tf.GridPlacement.Line(end)
				: Tf.GridPlacement.Span(Math.Max((ushort)1, span)));
	}

	private static List<Tf.GridTemplateComponent> Tracks(GridTrack[]? tracks, float scale)
		=> (tracks ?? []).Select(t => t.Kind is GridTrackKind.Repeat or GridTrackKind.AutoFill or GridTrackKind.AutoFit
			? Tf.GridTemplateComponent.Repeat(new Tf.GridTemplateRepetition(
				t.Kind switch { GridTrackKind.AutoFill => Tf.RepetitionCount.AutoFill, GridTrackKind.AutoFit => Tf.RepetitionCount.AutoFit, _ => Tf.RepetitionCount.Count(t.Count) },
				t.Tracks.Select(x => Size(x, scale)).ToList(),
				PerLine(t.LineNames, t.Tracks.Length)))
			: Tf.GridTemplateComponent.Single(Size(t, scale))).ToList();

	/// A single track (a nested repeat is auto: Taffy's repeat holds single tracks).
	private static Tf.TrackSizingFunction Size(GridTrack t, float scale) => t.Kind switch
	{
		GridTrackKind.MinMax => Tf.TrackSizingFunction.MinMax(Min(t.Min, scale), Max(t.Max, scale)),
		GridTrackKind.FitContent => Tf.TrackSizingFunction.FitContent(
			t.Limit.Type == ValType.Percent ? Tf.LengthPercentage.Percent(t.Limit.Value * 0.01f) : Tf.LengthPercentage.Length(t.Limit.Value * scale)),
		_ => Tf.TrackSizingFunction.Auto,
	};

	private static Tf.MinTrackSizingFunction Min(GridBreadth b, float scale) => b.Kind switch
	{
		GridBreadthKind.Px => Tf.MinTrackSizingFunction.Length(b.Value * scale),
		GridBreadthKind.Percent => Tf.MinTrackSizingFunction.Percent(b.Value * 0.01f),
		GridBreadthKind.MinContent => Tf.MinTrackSizingFunction.MinContent,
		GridBreadthKind.MaxContent => Tf.MinTrackSizingFunction.MaxContent,
		_ => Tf.MinTrackSizingFunction.Auto,
	};

	private static Tf.MaxTrackSizingFunction Max(GridBreadth b, float scale) => b.Kind switch
	{
		GridBreadthKind.Px => Tf.MaxTrackSizingFunction.Length(b.Value * scale),
		GridBreadthKind.Percent => Tf.MaxTrackSizingFunction.Percent(b.Value * 0.01f),
		GridBreadthKind.Fr => Tf.MaxTrackSizingFunction.Fr(b.Value),
		GridBreadthKind.MinContent => Tf.MaxTrackSizingFunction.MinContent,
		GridBreadthKind.MaxContent => Tf.MaxTrackSizingFunction.MaxContent,
		_ => Tf.MaxTrackSizingFunction.Auto,
	};

	/// Every line gets a list: Taffy counts a repeat's lines through them.
	private static List<List<string>> PerLine(string[][] names, int tracks)
		=> Enumerable.Range(0, tracks + 1).Select(i => i < names.Length ? names[i].ToList() : new List<string>()).ToList();

	/// The names per line, or none when nothing is named.
	private static List<List<string>> Names(GridTrack[]? tracks, string[][]? names)
		=> (names?.Any(n => n.Length > 0) ?? false) || (tracks?.Any(t => t.LineNames.Any(n => n.Length > 0)) ?? false)
			? PerLine(names ?? [], tracks?.Length ?? 0)
			: new();
}
