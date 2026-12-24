using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace RemoteView.App.Controls;

/// <summary>
/// Text that wraps only between words, like CSS <c>word-break: keep-all</c>. WPF breaks Korean between any two
/// syllables, which splits words ("이|름") in long messages such as the Windows error descriptions. Each word is a
/// TextBlock (font and color are inherited from this element); lines are aligned with <see cref="TextAlignment"/>.
/// A word wider than the available width still wraps inside itself. Line breaks in the text are spaces unless
/// <see cref="KeepLineBreaks"/> (then "\n" starts a new line and "\n\n" leaves an empty one). UI Automation sees one
/// text element.
/// </summary>
public sealed class KeepAllText : Panel
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(KeepAllText),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure, OnTextChanged));

    public static readonly DependencyProperty KeepLineBreaksProperty = DependencyProperty.Register(
        nameof(KeepLineBreaks),
        typeof(bool),
        typeof(KeepAllText),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure, OnTextChanged));

    public static readonly DependencyProperty TextAlignmentProperty = Block.TextAlignmentProperty.AddOwner(
        typeof(KeepAllText),
        new FrameworkPropertyMetadata(TextAlignment.Left, FrameworkPropertyMetadataOptions.AffectsArrange));

    private readonly List<(int Start, int Count, double Width, double Height)> _lines = [];
    private double _spaceWidth;
    private double _emptyLineHeight;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Line breaks in <see cref="Text"/> start new lines (messages with paragraphs). Off: they are spaces.</summary>
    public bool KeepLineBreaks
    {
        get => (bool)GetValue(KeepLineBreaksProperty);
        set => SetValue(KeepLineBreaksProperty, value);
    }

    public TextAlignment TextAlignment
    {
        get => (TextAlignment)GetValue(TextAlignmentProperty);
        set => SetValue(TextAlignmentProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new KeepAllTextAutomationPeer(this);

    protected override Size MeasureOverride(Size availableSize)
    {
        _lines.Clear();
        MeasureSpace();
        var maxWidth = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : availableSize.Width;
        var start = 0;
        double lineWidth = 0, lineHeight = 0, width = 0, height = 0;
        for (var index = 0; index < InternalChildren.Count; index++)
        {
            var word = InternalChildren[index];
            if (word is LineBreakMark)
            {
                // A forced break ends the line; a break right after another one is an empty line.
                var breakHeight = index == start ? _emptyLineHeight : lineHeight;
                _lines.Add((start, index - start, lineWidth, breakHeight));
                width = Math.Max(width, lineWidth);
                height += breakHeight;
                start = index + 1;
                lineWidth = 0;
                lineHeight = 0;
                continue;
            }

            word.Measure(new Size(maxWidth, double.PositiveInfinity));
            var size = word.DesiredSize;
            var needed = index == start ? size.Width : lineWidth + _spaceWidth + size.Width;
            if (index > start && needed > maxWidth)
            {
                _lines.Add((start, index - start, lineWidth, lineHeight));
                width = Math.Max(width, lineWidth);
                height += lineHeight;
                start = index;
                needed = size.Width;
                lineHeight = 0;
            }

            lineWidth = needed;
            lineHeight = Math.Max(lineHeight, size.Height);
        }

        if (InternalChildren.Count > start)
        {
            _lines.Add((start, InternalChildren.Count - start, lineWidth, lineHeight));
            width = Math.Max(width, lineWidth);
            height += lineHeight;
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var y = 0d;
        foreach (var (start, count, lineWidth, lineHeight) in _lines)
        {
            var x = TextAlignment switch
            {
                TextAlignment.Center => Math.Max(0, (finalSize.Width - lineWidth) / 2),
                TextAlignment.Right => Math.Max(0, finalSize.Width - lineWidth),
                _ => 0,
            };
            for (var index = start; index < start + count; index++)
            {
                var word = InternalChildren[index];
                word.Arrange(new Rect(new Point(x, y), word.DesiredSize));
                x += word.DesiredSize.Width + _spaceWidth;
            }

            y += lineHeight;
        }

        foreach (var mark in InternalChildren.OfType<LineBreakMark>())
        {
            mark.Arrange(new Rect(0, 0, 0, 0));
        }

        return finalSize;
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var owner = (KeepAllText)d;
        owner.InternalChildren.Clear();
        var text = owner.Text ?? string.Empty;
        var lines = owner.KeepLineBreaks ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n') : [text];
        for (var line = 0; line < lines.Length; line++)
        {
            if (line > 0)
            {
                owner.InternalChildren.Add(new LineBreakMark());
            }

            foreach (var word in lines[line].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                owner.InternalChildren.Add(new TextBlock { Text = word, TextWrapping = TextWrapping.Wrap });
            }
        }
    }

    /// <summary>The width of a space (the gap between words) and the height of an empty line, in the inherited font.</summary>
    private void MeasureSpace()
    {
        var typeface = new Typeface(
            TextElement.GetFontFamily(this),
            TextElement.GetFontStyle(this),
            TextElement.GetFontWeight(this),
            TextElement.GetFontStretch(this));
        var space = new FormattedText(
            " ",
            CultureInfo.CurrentUICulture,
            FlowDirection,
            typeface,
            TextElement.GetFontSize(this),
            Brushes.Black, // Measured only, never drawn.
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        _spaceWidth = space.WidthIncludingTrailingWhitespace;
        _emptyLineHeight = space.Height;
    }

    /// <summary>Where a line break of the text was (only with <see cref="KeepLineBreaks"/>). Never drawn.</summary>
    private sealed class LineBreakMark : FrameworkElement;

    /// <summary>One text element for screen readers and UI tests (the word blocks are an implementation detail).</summary>
    private sealed class KeepAllTextAutomationPeer(KeepAllText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(KeepAllText);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string GetNameCore()
        {
            var name = base.GetNameCore();
            return string.IsNullOrEmpty(name) ? ((KeepAllText)Owner).Text : name;
        }

        protected override List<AutomationPeer>? GetChildrenCore() => null;
    }
}
