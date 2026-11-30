using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace Cavdeck.App.Features.Explorer;

/// <summary>Compact, theme-aware, selectable property row shared by detail views.</summary>
internal sealed class PropertyFactRow : Grid
{
    public PropertyFactRow(string label, string? value, string notSet, string emptyValue,
        string whitespaceValue, string copyText, Action<string> copy)
    {
        var hasValue = value is not null;
        var displayValue = value is null ? notSet
            : value.Length == 0 ? emptyValue
            : value.All(char.IsWhiteSpace) ? string.Format(whitespaceValue, value.Length)
            : value;

        Margin = new Thickness(0, 0, 0, 4);
        SetResourceReference(MinHeightProperty, "ControlHeightCompact");
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // Reserve the same action column even for unset values.
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });

        var name = PropertyText(label, muted: true, selectable: false);
        name.Margin = new Thickness(0, 6, 8, 6);
        Children.Add(name);

        var text = PropertyText(displayValue, muted: !hasValue, selectable: hasValue);
        text.Margin = new Thickness(0, 6, 0, 6);
        AutomationProperties.SetName(text, label);
        SetColumn(text, 1);
        Children.Add(text);
        if (!hasValue) return;

        var glyph = new Path();
        glyph.SetResourceReference(StyleProperty, "IconGlyph");
        glyph.SetResourceReference(Path.DataProperty, "IconCopy");
        var button = new Button { Content = glyph, ToolTip = copyText + " " + label,
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
        button.SetResourceReference(StyleProperty, "IconButton");
        AutomationProperties.SetName(button, copyText + " " + label);
        button.Click += (_, _) => copy(value!);
        SetColumn(button, 2);
        Children.Add(button);
    }

    // Use the same text host for each column so WPF's internal text inset and
    // line metrics cannot introduce a baseline offset, even with CJK fonts.
    private static TextBox PropertyText(string value, bool muted, bool selectable)
    {
        var text = new TextBox { Text = value, Focusable = selectable, IsTabStop = selectable,
            IsHitTestVisible = selectable };
        text.SetResourceReference(StyleProperty, "PropertyText");
        if (muted) text.SetResourceReference(Control.ForegroundProperty, "MutedTextBrush");
        return text;
    }
}
