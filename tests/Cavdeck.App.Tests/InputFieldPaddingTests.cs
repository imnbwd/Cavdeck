using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using Cavdeck.App.Controls;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class InputFieldPaddingTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument Styles() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckInputs.xaml"));

    [Fact]
    public void Text_and_password_fields_share_compact_horizontal_padding()
    {
        var styles = Styles();
        var sharedChrome = styles.Descendants(Wpf + "Style").Single(style =>
            (string?)style.Attribute(Xaml + "Key") == "InputChrome");

        Assert.Equal("8,0", SetterValue(sharedChrome, "Padding"));

        foreach (var targetType in new[] { "TextBox", "PasswordBox" })
        {
            var style = styles.Descendants(Wpf + "Style").Single(element =>
                (string?)element.Attribute("TargetType") == targetType &&
                element.Attribute(Xaml + "Key") is null);

            Assert.Equal("{StaticResource InputChrome}", (string?)style.Attribute("BasedOn"));
            Assert.DoesNotContain(style.Elements(Wpf + "Setter"),
                setter => (string?)setter.Attribute("Property") == "Padding");

            var template = style.Descendants(Wpf + "ControlTemplate").Single(element =>
                (string?)element.Attribute("TargetType") == targetType);
            var contentHost = template.Descendants(Wpf + "ScrollViewer").Single(element =>
                (string?)element.Attribute(Xaml + "Name") == "PART_ContentHost");
            var placeholder = template.Descendants(Wpf + "TextBlock").Single(element =>
                (string?)element.Attribute(Xaml + "Name") == "Placeholder");

            // WPF forwards Padding to the ScrollViewer automatically. A margin
            // would add the same inset a second time for the actual text.
            Assert.Null(contentHost.Attribute("Margin"));
            Assert.Equal("{TemplateBinding Padding}", (string?)placeholder.Attribute("Margin"));
        }
    }

    [Fact]
    public void Multiline_text_fields_keep_the_same_horizontal_inset()
    {
        var textBox = Styles().Descendants(Wpf + "Style").Single(style =>
            (string?)style.Attribute("TargetType") == "TextBox" &&
            style.Attribute(Xaml + "Key") is null);
        var multiline = textBox.Descendants(Wpf + "Trigger").Single(trigger =>
            (string?)trigger.Attribute("Property") == "AcceptsReturn" &&
            (string?)trigger.Attribute("Value") == "True");

        Assert.Equal("8,8", SetterValue(multiline, "Padding"));
        Assert.Equal("72", SetterValue(multiline, "MinHeight"));
        Assert.Equal("Top", SetterValue(multiline, "VerticalContentAlignment"));
    }

    private static string? SetterValue(XElement owner, string property) =>
        (string?)owner.Elements(Wpf + "Setter").Single(setter =>
            (string?)setter.Attribute("Property") == property).Attribute("Value");
}

[Collection(WpfApplicationCollection.Name)]
public sealed class InputFieldVisualPaddingTests(WpfApplicationTestHost host)
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Native_text_inset_matches_placeholder_for_default_and_custom_padding(string theme)
    {
        host.Run(theme, _ =>
        {
            Control[] fields =
            [
                new TextBox(),
                new TextBox { Padding = new Thickness(30, 0, 34, 0) },
                new TextBox { AcceptsReturn = true },
                new PasswordBox(),
                new PasswordBox { Padding = new Thickness(30, 0, 34, 0) }
            ];
            var panel = new StackPanel();
            foreach (var field in fields)
            {
                field.Focusable = false;
                InputAssist.SetPlaceholder(field, "Example");
                panel.Children.Add(field);
            }

            var window = new Window
            {
                Content = panel, Width = 360, Height = 340,
                ShowActivated = false, ShowInTaskbar = false
            };
            try
            {
                window.Show();
                window.UpdateLayout();

                foreach (var field in fields)
                {
                    var contentHost = Assert.IsType<ScrollViewer>(field.Template.FindName("PART_ContentHost", field));
                    var placeholder = Assert.IsType<TextBlock>(field.Template.FindName("Placeholder", field));
                    Assert.Equal(Visibility.Visible, placeholder.Visibility);
                    Assert.Equal(new Thickness(0), contentHost.Margin);
                    Assert.Equal(field.Padding, contentHost.Padding);

                    var presenter = Assert.IsType<ScrollContentPresenter>(
                        contentHost.Template.FindName("PART_ScrollContentPresenter", contentHost));
                    var placeholderX = placeholder.TranslatePoint(new Point(), field).X;
                    var contentX = presenter.TranslatePoint(new Point(), field).X;
                    var expectedX = field.BorderThickness.Left + field.Padding.Left;
                    Assert.InRange(Math.Abs(placeholderX - expectedX), 0, 1);
                    Assert.InRange(Math.Abs(contentX - placeholderX), 0, 1);

                    if (field is TextBox textBox)
                    {
                        textBox.Text = "Example";
                        window.UpdateLayout();
                        var firstCharacter = textBox.GetRectFromCharacterIndex(0);
                        Assert.False(firstCharacter.IsEmpty);
                        // Native text formatting can include a small glyph/caret inset.
                        Assert.InRange(Math.Abs(firstCharacter.X - placeholderX), 0, 4);
                    }
                    else if (field is PasswordBox passwordBox)
                    {
                        passwordBox.Password = "example";
                        window.UpdateLayout();
                        Assert.Equal(Visibility.Collapsed, placeholder.Visibility);
                        Assert.InRange(Math.Abs(presenter.TranslatePoint(new Point(), field).X - placeholderX), 0, 1);
                    }
                }
            }
            finally { window.Close(); }
        });
    }
}
