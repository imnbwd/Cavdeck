using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Cavdeck.App.Features.Explorer;

/// <summary>Compact, theme-aware, selectable property row shared by detail views.</summary>
internal sealed class PropertyFactRow : Grid
{
    public PropertyFactRow(string label, string? value, string notSet, string copyText, Action<string> copy)
    {
        var hasValue = !string.IsNullOrWhiteSpace(value);
        Margin = new Thickness(0, 0, 0, 4);
        MinHeight = 30;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 10, 5), VerticalAlignment = VerticalAlignment.Top };
        name.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        Children.Add(name);
        if (!hasValue)
        {
            var empty = new TextBlock { Text = notSet, VerticalAlignment = VerticalAlignment.Center };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            SetColumn(empty, 1);
            Children.Add(empty);
            return;
        }

        var text = new TextBox { Text = value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0, 4, 0, 4),
            VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        AutomationProperties.SetName(text, label);
        SetColumn(text, 1);
        Children.Add(text);

        var glyph = new Path();
        glyph.SetResourceReference(StyleProperty, "IconGlyph");
        glyph.SetResourceReference(Path.DataProperty, "IconCopy");
        var button = new Button { Content = glyph, ToolTip = copyText + " " + label,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 0, 0, 0) };
        button.SetResourceReference(StyleProperty, "IconButton");
        AutomationProperties.SetName(button, copyText + " " + label);
        button.Click += (_, _) => copy(value!);
        SetColumn(button, 2);
        Children.Add(button);
    }
}
