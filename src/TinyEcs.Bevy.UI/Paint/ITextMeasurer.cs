namespace TinyEcs.Bevy.UI.Paint;

/// <summary>
/// Interface for measuring text dimensions.
/// Implement this interface to integrate your font rendering system with the layout engine.
/// </summary>
public interface ITextMeasurer
{
    /// <summary>
    /// Measures the dimensions of the given text with the specified configuration.
    /// When <paramref name="maxWidth"/> is greater than 0 the text is wrapped to it:
    /// the returned width is the widest resulting line (≤ maxWidth) and the height
    /// grows with the line count. The layout pass passes a maxWidth once an
    /// element's available width is known so a text run that overflows its
    /// container reflows instead of running off-box. maxWidth ≤ 0 means no wrap;
    /// measurers that don't support wrapping ignore it.
    /// </summary>
    /// <param name="text">The text to measure.</param>
    /// <param name="fontId">Font identifier.</param>
    /// <param name="fontSize">Font size in pixels.</param>
    /// <param name="letterSpacing">Extra spacing between the letters of a line: none before the first or behind the
    /// last, so a line of one letter is as wide as without. The text editor puts its caret in the middle of it.</param>
    /// <param name="maxWidth">Wrap width in pixels, or ≤ 0 for no wrap.</param>
    /// <returns>The dimensions of the rendered text.</returns>
    Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0);

    /// <summary>Moves when the same text may measure differently (a face was registered or replaced, the
    /// resolution glyphs are made at changed): the layout then measures every text again.</summary>
    int Version => 0;
}

/// <summary>
/// A simple text measurer that estimates text size based on character count.
/// Use only for testing - implement ITextMeasurer properly for production.
/// </summary>
public class SimpleTextMeasurer : ITextMeasurer
{
    /// <summary>
    /// Average character width as a fraction of font size.
    /// </summary>
    public float CharacterWidthRatio { get; set; } = 0.6f;

    /// <summary>
    /// Line height as a fraction of font size.
    /// </summary>
    public float LineHeightRatio { get; set; } = 1.2f;

    public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0)
    {
        float lineHeight = fontSize * LineHeightRatio;

        if (text.IsEmpty)
            return new Dimensions(0, lineHeight);

        float charWidth = fontSize * CharacterWidthRatio + letterSpacing;
        float LineWidth(int letters) => letters == 0 ? 0 : letters * charWidth - letterSpacing;
        float maxLineWidth = 0;
        int lineCount = 1;
        int currentLineLength = 0;

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                float lineWidth = LineWidth(currentLineLength);
                if (lineWidth > maxLineWidth)
                    maxLineWidth = lineWidth;
                currentLineLength = 0;
                lineCount++;
            }
            else
            {
                currentLineLength++;
            }
        }

        // Account for the last line
        float lastLineWidth = LineWidth(currentLineLength);
        if (lastLineWidth > maxLineWidth)
            maxLineWidth = lastLineWidth;

        return new Dimensions(maxLineWidth, lineCount * lineHeight);
    }
}
