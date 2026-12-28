using System.Diagnostics.CodeAnalysis;

namespace TaffySharp;

/// <summary>
/// A CSS value that <see cref="Css"/> could not parse.
/// </summary>
public sealed class CssParseException : FormatException
{
    internal CssParseException(string type, string css) : base("invalid CSS value for " + type + ": \""
        + (css.Length > 64 ? css.Substring(0, 64) + "..." : css) + "\"")
    {
    }
}

/// <summary>
/// Parses style values from their CSS text, like taffy's <c>parse</c> feature (<c>"50%".parse::&lt;Dimension&gt;()</c>).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Parse{T}"/> and <see cref="TryParse{T}"/> take these types:
/// <see cref="LengthPercentage"/>, <see cref="LengthPercentageAuto"/>, <see cref="Dimension"/>,
/// <see cref="AvailableSpace"/>, <see cref="Display"/>, <see cref="Position"/>, <see cref="BoxSizing"/>,
/// <see cref="Overflow"/>, <see cref="Direction"/>, <see cref="Contain"/>, <see cref="TextAlign"/>,
/// <see cref="Float"/>, <see cref="Clear"/>, <see cref="FlexDirection"/>, <see cref="FlexWrap"/>,
/// <see cref="AlignItems"/> (also for <c>justify-items</c>, <c>align-self</c> and <c>justify-self</c>),
/// <see cref="AlignContent"/> (also for <c>justify-content</c>), <see cref="GridAutoFlow"/>,
/// <see cref="GridPlacement"/>, <see cref="MinTrackSizingFunction"/>, <see cref="MaxTrackSizingFunction"/>,
/// <see cref="TrackSizingFunction"/>, <see cref="RepetitionCount"/> and <see cref="GridTemplateComponent"/>.
/// Track lists have their own methods: <see cref="ParseGridTemplate"/> and <see cref="ParseGridAutoTracks"/>.
/// </para>
/// <para>
/// The grammar is taffy's, which is narrower than CSS: lengths need the unit <c>px</c> (a plain <c>0</c> is not a
/// length), there is no <c>calc()</c>, and a value is one property value without <c>!important</c> or the CSS-wide
/// keywords. <see cref="AvailableSpace"/> is the exception to the unit rule: it takes a number with any unit or
/// none, and ignores the unit. Each type has only the keywords taffy has: <see cref="TextAlign"/> has no
/// <c>left</c> or <c>center</c>, <see cref="Overflow"/> has no <c>auto</c>, and <c>none</c> is not a size (use
/// <see cref="Dimension.Auto"/> for <c>max-width: none</c>). Keywords of the enum types, <see cref="AlignItems"/>, <see cref="AlignContent"/>,
/// <see cref="Contain"/>, <see cref="GridAutoFlow"/> and <see cref="GridPlacement"/>, and the function names
/// <c>minmax</c> and <c>repeat</c>, are matched without regard to ASCII case. The units <c>px</c> and <c>fr</c>,
/// the keywords of the other types (<c>auto</c>, <c>min-content</c>, <c>auto-fill</c>, ...) and the function name
/// <c>fit-content</c> must be lowercase, as in taffy.
/// </para>
/// <para>
/// Values are not checked beyond the grammar, as in taffy: a negative length is accepted everywhere but in a track
/// size, and a number too large for a <see cref="float"/> (<c>1e39px</c>) becomes infinite, which makes layout
/// return infinite or NaN positions. Check the values of text that is not trusted.
/// </para>
/// </remarks>
public static class Css
{
    private delegate bool Parser<T>(ref CssReader reader, out T value);

    private static readonly Dictionary<Type, Delegate> Parsers = new()
    {
        [typeof(LengthPercentage)] = (Parser<LengthPercentage>)ParseLengthPercentage,
        [typeof(LengthPercentageAuto)] = (Parser<LengthPercentageAuto>)ParseLengthPercentageAuto,
        [typeof(Dimension)] = (Parser<Dimension>)ParseDimension,
        [typeof(AvailableSpace)] = (Parser<AvailableSpace>)ParseAvailableSpace,
        [typeof(Display)] = Keywords(("none", Display.None), ("flex", Display.Flex), ("grid", Display.Grid),
            ("block", Display.Block), ("flow-root", Display.FlowRoot)),
        [typeof(Position)] = Keywords(("static", Position.Static), ("relative", Position.Relative),
            ("absolute", Position.Absolute), ("fixed", Position.Fixed), ("sticky", Position.Sticky)),
        [typeof(BoxSizing)] = Keywords(("border-box", BoxSizing.BorderBox), ("content-box", BoxSizing.ContentBox)),
        [typeof(Overflow)] = Keywords(("visible", Overflow.Visible), ("hidden", Overflow.Hidden), ("clip", Overflow.Clip),
            ("scroll", Overflow.Scroll)),
        [typeof(Direction)] = Keywords(("ltr", Direction.Ltr), ("rtl", Direction.Rtl)),
        [typeof(Contain)] = (Parser<Contain>)ParseContain,
        [typeof(TextAlign)] = Keywords(("auto", TextAlign.Auto), ("-webkit-left", TextAlign.LegacyLeft),
            ("-webkit-right", TextAlign.LegacyRight), ("-webkit-center", TextAlign.LegacyCenter)),
        [typeof(Float)] = Keywords(("left", Float.Left), ("right", Float.Right), ("none", Float.None)),
        [typeof(Clear)] = Keywords(("left", Clear.Left), ("right", Clear.Right), ("both", Clear.Both), ("none", Clear.None)),
        [typeof(FlexDirection)] = Keywords(("row", FlexDirection.Row), ("column", FlexDirection.Column),
            ("row-reverse", FlexDirection.RowReverse), ("column-reverse", FlexDirection.ColumnReverse)),
        [typeof(FlexWrap)] = (Parser<FlexWrap>)ParseFlexWrap,
        [typeof(AlignItems)] = (Parser<AlignItems>)ParseAlignItems,
        [typeof(AlignContent)] = (Parser<AlignContent>)ParseAlignContent,
        [typeof(GridAutoFlow)] = (Parser<GridAutoFlow>)ParseGridAutoFlow,
        [typeof(GridPlacement)] = (Parser<GridPlacement>)ParseGridPlacement,
        [typeof(MinTrackSizingFunction)] = (Parser<MinTrackSizingFunction>)ParseMinTrack,
        [typeof(MaxTrackSizingFunction)] = (Parser<MaxTrackSizingFunction>)ParseMaxTrack,
        [typeof(TrackSizingFunction)] = (Parser<TrackSizingFunction>)ParseTrack,
        [typeof(RepetitionCount)] = (Parser<RepetitionCount>)ParseRepetitionCount,
        [typeof(GridTemplateComponent)] = (Parser<GridTemplateComponent>)ParseTemplateComponent,
    };

    private static class For<T>
    {
        public static readonly Parser<T>? Parser = Parsers.TryGetValue(typeof(T), out Delegate? parser) ? (Parser<T>)parser : null;
    }

    /// <summary>Parses the CSS text of one style value, such as <c>"50%"</c>, <c>"flow-root"</c> or <c>"span 2"</c>.</summary>
    /// <typeparam name="T">The type of the value; one of the types listed on <see cref="Css"/>.</typeparam>
    /// <param name="css">The text of the value. Whitespace and comments around it are ignored.</param>
    /// <exception cref="ArgumentNullException"><paramref name="css"/> is <see langword="null"/>.</exception>
    /// <exception cref="CssParseException">The text is not a value of the type.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a type this class parses.</exception>
    public static T Parse<T>(string css)
    {
        if (css is null)
        {
            throw new ArgumentNullException(nameof(css));
        }
        return TryParse(css, out T value) ? value : throw new CssParseException(typeof(T).Name, css);
    }

    /// <summary>Parses the CSS text of one style value, like <see cref="Parse{T}"/>, without throwing for text that is not a value.</summary>
    /// <param name="css">The text of the value.</param>
    /// <param name="value">
    /// The parsed value, or the default value of the type when the method returns <see langword="false"/>. That
    /// default is a valid value (a zero length, the first keyword), not the property's initial value.
    /// </param>
    /// <returns><see langword="false"/> when <paramref name="css"/> is <see langword="null"/> or not a value of the type.</returns>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a type this class parses.</exception>
    public static bool TryParse<T>(string? css, out T value)
    {
        Parser<T> parser = For<T>.Parser ?? throw new NotSupportedException(
            "Css does not parse " + typeof(T) + "; the types it parses are listed in its documentation");
        value = default!;
        if (css is null)
        {
            return false;
        }
        CssReader reader = new(css);
        if (parser(ref reader, out value) && reader.IsExhausted())
        {
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>
    /// Parses a <c>grid-template-columns</c> or <c>grid-template-rows</c> value, such as
    /// <c>"[sidebar] 200px repeat(2, 1fr) [end]"</c>.
    /// </summary>
    /// <param name="css">The text of the value. <c>none</c> is not accepted: leave the track list empty instead.</param>
    /// <param name="lineNames">
    /// The names of each grid line, for <see cref="Style.GridTemplateColumnNames"/> or
    /// <see cref="Style.GridTemplateRowNames"/>: one list for every line, empty for a line without a name.
    /// </param>
    /// <returns>The tracks, for <see cref="Style.GridTemplateColumns"/> or <see cref="Style.GridTemplateRows"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="css"/> is <see langword="null"/>.</exception>
    /// <exception cref="CssParseException">The text is not a track list.</exception>
    public static List<GridTemplateComponent> ParseGridTemplate(string css, out List<List<string>> lineNames)
    {
        if (css is null)
        {
            throw new ArgumentNullException(nameof(css));
        }
        if (!TryParseGridTemplate(css, out List<GridTemplateComponent>? tracks, out List<List<string>>? names))
        {
            throw new CssParseException("a grid template", css);
        }
        lineNames = names;
        return tracks;
    }

    /// <summary>Parses a track list like <see cref="ParseGridTemplate"/>, without throwing for text that is not one.</summary>
    public static bool TryParseGridTemplate(string? css, [NotNullWhen(true)] out List<GridTemplateComponent>? tracks,
        [NotNullWhen(true)] out List<List<string>>? lineNames)
    {
        tracks = null;
        lineNames = null;
        if (css is null)
        {
            return false;
        }
        CssReader reader = new(css);
        if (!ParseTemplateTracks(ref reader, ParseTemplateComponent, out List<GridTemplateComponent> parsed, out List<List<string>> names))
        {
            return false;
        }
        tracks = parsed;
        lineNames = names;
        return true;
    }

    /// <summary>Parses a <c>grid-auto-columns</c> or <c>grid-auto-rows</c> value, such as <c>"100px minmax(10px, 1fr)"</c>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="css"/> is <see langword="null"/>.</exception>
    /// <exception cref="CssParseException">The text is not a list of track sizes.</exception>
    public static List<TrackSizingFunction> ParseGridAutoTracks(string css)
    {
        if (css is null)
        {
            throw new ArgumentNullException(nameof(css));
        }
        return TryParseGridAutoTracks(css, out List<TrackSizingFunction>? tracks) ? tracks : throw new CssParseException("grid auto tracks", css);
    }

    /// <summary>Parses a list of track sizes like <see cref="ParseGridAutoTracks"/>, without throwing for text that is not one.</summary>
    public static bool TryParseGridAutoTracks(string? css, [NotNullWhen(true)] out List<TrackSizingFunction>? tracks)
    {
        tracks = null;
        if (css is null)
        {
            return false;
        }
        CssReader reader = new(css);
        List<TrackSizingFunction> parsed = new();
        while (!reader.IsExhausted())
        {
            if (!ParseTrack(ref reader, out TrackSizingFunction track))
            {
                return false;
            }
            parsed.Add(track);
        }
        if (parsed.Count == 0)
        {
            return false;
        }
        tracks = parsed;
        return true;
    }

    // What follows mirrors the FromCss implementations in taffy's src/style, in the same order of checks.

    // cssparser's match_ignore_ascii_case; the keyword is lowercase
    private static bool Is(string ident, string keyword)
    {
        if (ident.Length != keyword.Length)
        {
            return false;
        }
        for (int i = 0; i < ident.Length; i++)
        {
            char c = ident[i];
            if (c != keyword[i] && !(c >= 'A' && c <= 'Z' && c + 32 == keyword[i]))
            {
                return false;
            }
        }
        return true;
    }

    private static Parser<T> Keywords<T>(params (string Keyword, T Value)[] keywords)
    {
        return (ref CssReader reader, out T value) =>
        {
            value = default!;
            if (!reader.Ident(out string ident))
            {
                return false;
            }
            foreach ((string keyword, T keywordValue) in keywords)
            {
                if (Is(ident, keyword))
                {
                    value = keywordValue;
                    return true;
                }
            }
            return false;
        };
    }

    private static bool IsPx(CssToken token) => token.Kind == CssTokenKind.Dimension && token.Text == "px";

    private static bool ParseLengthPercentage(ref CssReader reader, out LengthPercentage value)
    {
        CssToken token = reader.Next();
        if (token.Kind == CssTokenKind.Percentage)
        {
            value = LengthPercentage.Percent(token.Value);
            return true;
        }
        value = IsPx(token) ? LengthPercentage.Length(token.Value) : default;
        return IsPx(token);
    }

    private static bool ParseLengthPercentageAuto(ref CssReader reader, out LengthPercentageAuto value)
    {
        CssReader start = reader;
        CssToken token = reader.Next();
        if (token.Kind == CssTokenKind.Ident && token.Text == "auto")
        {
            value = LengthPercentageAuto.Auto;
            return true;
        }
        reader = start;
        bool ok = ParseLengthPercentage(ref reader, out LengthPercentage length);
        value = length;
        return ok;
    }

    private static bool ParseDimension(ref CssReader reader, out Dimension value)
    {
        value = default;
        CssToken token = reader.Next();
        switch (token.Kind)
        {
            case CssTokenKind.Percentage:
                value = Dimension.Percent(token.Value);
                return true;
            case CssTokenKind.Dimension when token.Text == "px":
                value = Dimension.Length(token.Value);
                return true;
            case CssTokenKind.Ident:
                switch (token.Text)
                {
                    case "auto":
                        value = Dimension.Auto;
                        return true;
                    case "min-content":
                        value = Dimension.MinContent;
                        return true;
                    case "max-content":
                        value = Dimension.MaxContent;
                        return true;
                    case "fit-content":
                        value = Dimension.FitContent;
                        return true;
                    case "stretch":
                        value = Dimension.Stretch;
                        return true;
                    case "content":
                        value = Dimension.Content;
                        return true;
                    default:
                        return false;
                }
            case CssTokenKind.Function when token.Text == "fit-content":
            {
                char outer = reader.Enter(')');
                CssToken limit = reader.Next();
                if (limit.Kind == CssTokenKind.Percentage)
                {
                    value = Dimension.FitContentPercent(limit.Value);
                }
                else if (IsPx(limit))
                {
                    value = Dimension.FitContentPx(limit.Value);
                }
                else
                {
                    return false;
                }
                return reader.Leave(outer);
            }
            default:
                return false;
        }
    }

    private static bool ParseAvailableSpace(ref CssReader reader, out AvailableSpace value)
    {
        value = default;
        CssToken token = reader.Next();
        switch (token.Kind)
        {
            // a dimension of any unit, as upstream
            case CssTokenKind.Number or CssTokenKind.Dimension when token.Value >= 0f:
                value = AvailableSpace.Definite(token.Value);
                return true;
            case CssTokenKind.Ident when token.Text == "max-content":
                value = AvailableSpace.MaxContent;
                return true;
            case CssTokenKind.Ident when token.Text == "min-content":
                value = AvailableSpace.MinContent;
                return true;
            default:
                return false;
        }
    }

    private static bool ParseFlexWrap(ref CssReader reader, out FlexWrap value)
    {
        value = default;
        FlexWrap? wrap = null;
        bool balance = false;
        bool isFirst = true;
        while (true)
        {
            CssReader start = reader;
            if (!reader.Ident(out string ident))
            {
                if (isFirst)
                {
                    return false;
                }
                reader = start;
                break;
            }
            if (Is(ident, "nowrap"))
            {
                value = FlexWrap.NoWrap;
                return isFirst;
            }
            if (Is(ident, "wrap") || Is(ident, "wrap-reverse"))
            {
                if (wrap != null)
                {
                    return false;
                }
                wrap = Is(ident, "wrap") ? FlexWrap.Wrap : FlexWrap.WrapReverse;
            }
            else if (Is(ident, "balance") && !balance)
            {
                balance = true;
            }
            else
            {
                return false;
            }
            isFirst = false;
        }
        value = balance
            ? wrap == FlexWrap.WrapReverse ? FlexWrap.BalanceReverse : FlexWrap.Balance
            : wrap ?? FlexWrap.NoWrap;
        return true;
    }

    private static bool ParseContain(ref CssReader reader, out Contain value)
    {
        value = Contain.None;
        // which keywords were seen: layout, paint and style, which maps to no flag
        int seen = 0;
        while (true)
        {
            if (!reader.Ident(out string ident))
            {
                return false;
            }
            int bit;
            if (Is(ident, "none") || Is(ident, "content"))
            {
                // only valid on their own
                value = Is(ident, "content") ? Contain.Content : Contain.None;
                return seen == 0 && reader.IsExhausted();
            }
            if (Is(ident, "layout"))
            {
                bit = 1;
                value |= Contain.Layout;
            }
            else if (Is(ident, "paint"))
            {
                bit = 2;
                value |= Contain.Paint;
            }
            else if (Is(ident, "style"))
            {
                // style containment has no layout effect: accepted and ignored
                bit = 4;
            }
            else
            {
                return false;
            }
            if ((seen & bit) != 0)
            {
                return false;
            }
            seen |= bit;
            if (reader.IsExhausted())
            {
                return true;
            }
        }
    }

    private static readonly (string, AlignItemsKeyword)[] ItemPositions =
    {
        ("start", AlignItemsKeyword.Start), ("end", AlignItemsKeyword.End), ("flex-start", AlignItemsKeyword.FlexStart),
        ("flex-end", AlignItemsKeyword.FlexEnd), ("self-start", AlignItemsKeyword.SelfStart),
        ("self-end", AlignItemsKeyword.SelfEnd), ("center", AlignItemsKeyword.Center),
    };

    private static readonly (string, AlignItemsKeyword)[] ItemKeywords =
    {
        ("normal", AlignItemsKeyword.Normal), ("baseline", AlignItemsKeyword.Baseline), ("stretch", AlignItemsKeyword.Stretch),
    };

    private static readonly (string, AlignContentKeyword)[] ContentPositions =
    {
        ("start", AlignContentKeyword.Start), ("end", AlignContentKeyword.End), ("flex-start", AlignContentKeyword.FlexStart),
        ("flex-end", AlignContentKeyword.FlexEnd), ("center", AlignContentKeyword.Center),
    };

    private static readonly (string, AlignContentKeyword)[] ContentKeywords =
    {
        ("normal", AlignContentKeyword.Normal), ("stretch", AlignContentKeyword.Stretch),
        ("space-between", AlignContentKeyword.SpaceBetween), ("space-evenly", AlignContentKeyword.SpaceEvenly),
        ("space-around", AlignContentKeyword.SpaceAround),
    };

    private static bool ParseAlignItems(ref CssReader reader, out AlignItems value)
    {
        bool ok = ParseAlignment(ref reader, ItemPositions, ItemKeywords, out AlignItemsKeyword keyword, out AlignmentSafety safety);
        value = new AlignItems(keyword, safety);
        return ok;
    }

    private static bool ParseAlignContent(ref CssReader reader, out AlignContent value)
    {
        bool ok = ParseAlignment(ref reader, ContentPositions, ContentKeywords, out AlignContentKeyword keyword, out AlignmentSafety safety);
        value = new AlignContent(keyword, safety);
        return ok;
    }

    // [ safe | unsafe ]? <position>, or one of the keywords that take no overflow position
    private static bool ParseAlignment<T>(ref CssReader reader, (string, T)[] positions, (string, T)[] others, out T keyword, out AlignmentSafety safety)
    {
        keyword = default!;
        safety = AlignmentSafety.Default;
        if (!reader.Ident(out string ident))
        {
            return false;
        }
        if (Is(ident, "safe") || Is(ident, "unsafe"))
        {
            safety = Is(ident, "safe") ? AlignmentSafety.Safe : AlignmentSafety.Unsafe;
            return reader.Ident(out ident) && Find(positions, ident, out keyword);
        }
        return Find(positions, ident, out keyword) || Find(others, ident, out keyword);
    }

    private static bool Find<T>((string Keyword, T Value)[] keywords, string ident, out T value)
    {
        foreach ((string keyword, T keywordValue) in keywords)
        {
            if (Is(ident, keyword))
            {
                value = keywordValue;
                return true;
            }
        }
        value = default!;
        return false;
    }

    private static bool ParseGridAutoFlow(ref CssReader reader, out GridAutoFlow value)
    {
        value = default;
        bool? column = null;
        bool dense = false;
        for (int i = 0; i < 2; i++)
        {
            CssReader start = reader;
            if (!reader.Ident(out string ident))
            {
                reader = start;
                break;
            }
            if (column == null && (Is(ident, "row") || Is(ident, "column")))
            {
                column = Is(ident, "column");
            }
            else if (!dense && Is(ident, "dense"))
            {
                dense = true;
            }
            else
            {
                return false;
            }
        }
        if (column == null && !dense)
        {
            return false;
        }
        value = column == true
            ? dense ? GridAutoFlow.ColumnDense : GridAutoFlow.Column
            : dense ? GridAutoFlow.RowDense : GridAutoFlow.Row;
        return true;
    }

    private static bool ParseGridPlacement(ref CssReader reader, out GridPlacement value)
    {
        value = default;
        bool span = false;
        int? number = null;
        string? name = null;
        while (!reader.IsExhausted())
        {
            CssToken token = reader.Next();
            if (token.Kind == CssTokenKind.Ident)
            {
                if (Is(token.Text, "auto"))
                {
                    value = GridPlacement.Auto;
                    return !span && number == null && name == null && reader.IsExhausted();
                }
                if (Is(token.Text, "span"))
                {
                    // The number and name form one group. `span` may precede or follow it.
                    if (span || ((number != null || name != null) && !reader.IsExhausted()))
                    {
                        return false;
                    }
                    span = true;
                }
                else if (name != null)
                {
                    return false;
                }
                else
                {
                    name = token.Text;
                }
            }
            else if (token.Kind == CssTokenKind.Number && token.Int is int line && line != 0 && number == null)
            {
                number = line;
            }
            else
            {
                return false;
            }
        }
        if (span)
        {
            if (number < 0 || (number == null && name == null))
            {
                return false;
            }
            ushort count = (ushort)Math.Min(number ?? 0, ushort.MaxValue);
            value = name != null ? GridPlacement.NamedSpan(name, count) : GridPlacement.Span(count);
            return true;
        }
        if (number == null && name == null)
        {
            return false;
        }
        short index = (short)Math.Max(short.MinValue, Math.Min(number ?? 0, short.MaxValue));
        value = name != null ? GridPlacement.NamedLine(name, index) : GridPlacement.Line(index);
        return true;
    }

    private static bool ParseMaxTrack(ref CssReader reader, out MaxTrackSizingFunction value)
    {
        value = default;
        CssToken token = reader.Next();
        switch (token.Kind)
        {
            case CssTokenKind.Percentage when token.Value >= 0f:
                value = MaxTrackSizingFunction.Percent(token.Value);
                return true;
            case CssTokenKind.Dimension when token.Text == "px" && token.Value >= 0f:
                value = MaxTrackSizingFunction.Length(token.Value);
                return true;
            case CssTokenKind.Dimension when token.Text == "fr" && token.Value >= 0f:
                value = MaxTrackSizingFunction.Fr(token.Value);
                return true;
            case CssTokenKind.Ident when token.Text == "auto":
                value = MaxTrackSizingFunction.Auto;
                return true;
            case CssTokenKind.Ident when token.Text == "min-content":
                value = MaxTrackSizingFunction.MinContent;
                return true;
            case CssTokenKind.Ident when token.Text == "max-content":
                value = MaxTrackSizingFunction.MaxContent;
                return true;
            case CssTokenKind.Function when token.Text == "fit-content":
            {
                char outer = reader.Enter(')');
                CssToken limit = reader.Next();
                if (limit.Kind == CssTokenKind.Percentage && limit.Value >= 0f)
                {
                    value = MaxTrackSizingFunction.FitContentPercent(limit.Value);
                }
                else if (IsPx(limit) && limit.Value >= 0f)
                {
                    value = MaxTrackSizingFunction.FitContentPx(limit.Value);
                }
                else
                {
                    return false;
                }
                return reader.Leave(outer);
            }
            default:
                return false;
        }
    }

    private static bool ParseMinTrack(ref CssReader reader, out MinTrackSizingFunction value)
    {
        value = default;
        CssToken token = reader.Next();
        switch (token.Kind)
        {
            case CssTokenKind.Percentage when token.Value >= 0f:
                value = MinTrackSizingFunction.Percent(token.Value);
                return true;
            case CssTokenKind.Dimension when token.Text == "px" && token.Value >= 0f:
                value = MinTrackSizingFunction.Length(token.Value);
                return true;
            case CssTokenKind.Ident when token.Text == "auto":
                value = MinTrackSizingFunction.Auto;
                return true;
            case CssTokenKind.Ident when token.Text == "min-content":
                value = MinTrackSizingFunction.MinContent;
                return true;
            case CssTokenKind.Ident when token.Text == "max-content":
                value = MinTrackSizingFunction.MaxContent;
                return true;
            default:
                return false;
        }
    }

    // Enters name( when it is the next token; otherwise leaves the reader where it was.
    private static bool EnterFunction(ref CssReader reader, string name, out char outer)
    {
        CssReader start = reader;
        CssToken token = reader.Next();
        if (token.Kind == CssTokenKind.Function && Is(token.Text, name))
        {
            outer = reader.Enter(')');
            return true;
        }
        reader = start;
        outer = '\0';
        return false;
    }

    private static bool ParseTrack(ref CssReader reader, out TrackSizingFunction value)
    {
        CssReader start = reader;
        if (EnterFunction(ref reader, "minmax", out char outer)
            && ParseMinTrack(ref reader, out MinTrackSizingFunction min)
            && reader.Comma()
            && ParseMaxTrack(ref reader, out MaxTrackSizingFunction max)
            && reader.Leave(outer))
        {
            value = new TrackSizingFunction(min, max);
            return true;
        }
        reader = start;
        bool ok = ParseMaxTrack(ref reader, out max);
        value = new TrackSizingFunction(MinTrackSizingFunction.From(max), max);
        return ok;
    }

    private static bool ParseRepetitionCount(ref CssReader reader, out RepetitionCount value)
    {
        value = default;
        CssToken token = reader.Next();
        switch (token.Kind)
        {
            case CssTokenKind.Number when token.Int > 0:
                value = RepetitionCount.Count((ushort)Math.Min(token.Int.Value, ushort.MaxValue));
                return true;
            case CssTokenKind.Ident when token.Text == "auto-fit":
                value = RepetitionCount.AutoFit;
                return true;
            case CssTokenKind.Ident when token.Text == "auto-fill":
                value = RepetitionCount.AutoFill;
                return true;
            default:
                return false;
        }
    }

    private static bool ParseTemplateComponent(ref CssReader reader, out GridTemplateComponent value)
    {
        CssReader start = reader;
        if (EnterFunction(ref reader, "repeat", out char outer)
            && ParseRepetitionCount(ref reader, out RepetitionCount count)
            && reader.Comma()
            && ParseTemplateTracks(ref reader, ParseTrack, out List<TrackSizingFunction> tracks, out List<List<string>> lineNames)
            && reader.Leave(outer))
        {
            value = GridTemplateComponent.Repeat(new GridTemplateRepetition(count, tracks, lineNames));
            return true;
        }
        reader = start;
        bool ok = ParseTrack(ref reader, out TrackSizingFunction track);
        value = GridTemplateComponent.Single(track);
        return ok;
    }

    // [ <line-names>? <track> ]+ <line-names>?, to the end of the input or of the block
    private static bool ParseTemplateTracks<T>(ref CssReader reader, Parser<T> parseTrack, out List<T> tracks, out List<List<string>> lineNames)
    {
        tracks = new List<T>();
        // Line name groups are positional (group i names line i), so a group is added for every line,
        // empty when the line has no [...] in the source
        lineNames = new List<List<string>> { ParseLineNames(ref reader) };
        while (!reader.IsExhausted())
        {
            if (!parseTrack(ref reader, out T track))
            {
                return false;
            }
            tracks.Add(track);
            lineNames.Add(ParseLineNames(ref reader));
        }
        return tracks.Count > 0;
    }

    // The names in [...] when that is next; otherwise none, with the reader left where it was.
    private static List<string> ParseLineNames(ref CssReader reader)
    {
        CssReader start = reader;
        List<string> names = new();
        if (reader.Next().Kind == CssTokenKind.OpenSquare)
        {
            char outer = reader.Enter(']');
            while (!reader.IsExhausted())
            {
                if (!reader.Ident(out string name))
                {
                    reader = start;
                    return new List<string>();
                }
                names.Add(name);
            }
            reader.Leave(outer);
            return names;
        }
        reader = start;
        return names;
    }
}
