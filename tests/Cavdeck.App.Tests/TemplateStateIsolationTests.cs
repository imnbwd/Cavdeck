using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using Cavdeck.App.Controls;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class TemplateStateIsolationTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Focus_cues_follow_each_control_not_the_shared_template_owner(string theme)
    {
        RunSta(() =>
        {
            // These are real Cavdeck control styles instantiated as children of another
            // control template, just like the three buttons inside AppWindow's template.
            var host = CreateHost(theme, """
                <Button x:Name="Minimize" Style="{DynamicResource CaptionButton}" Content="-"/>
                <Button x:Name="Maximize" Style="{DynamicResource CaptionButton}" Content="+"/>
                <Button x:Name="Close" Style="{DynamicResource CaptionCloseButton}" Content="x"/>
                <Button x:Name="Primary" Style="{DynamicResource PrimaryButton}" Content="Primary"/>
                <Button x:Name="Secondary" Style="{DynamicResource SecondaryButton}" Content="Secondary"/>
                <Button x:Name="Ghost" Style="{DynamicResource GhostButton}" Content="Ghost"/>
                <Button x:Name="Danger" Style="{DynamicResource DangerButton}" Content="Danger"/>
                <Button x:Name="Icon" Style="{DynamicResource IconButton}" Content="Icon"/>
                <ListBoxItem x:Name="Folder" Style="{DynamicResource DialogFolderListItem}" Content="Folder"/>
                <ListBoxItem x:Name="Tile" Style="{DynamicResource IconTile}" Content="Tile"/>
                <TabItem x:Name="SettingsTab" Style="{DynamicResource SettingsTabItem}" Header="Settings"/>
                """, includeLocalStyles: true);

            var controls = new[] { "Minimize", "Maximize", "Close", "Primary", "Secondary",
                "Ghost", "Danger", "Icon", "Folder", "Tile", "SettingsTab" }
                .Select(name => Part<Control>(host, name)).ToArray();

            Assert.All(controls, control => Assert.Same(host, control.TemplatedParent));
            var isCueVisible = controls.Select(control => ObserveCue(host, control)).ToArray();
            Assert.All(isCueVisible, visible => Assert.False(visible()));

            // Reproduce the failure without sending global input or activating a desktop
            // window: one cue on the outer templated control must not light up its children.
            FocusCue.SetVisible(host, true);
            Assert.All(isCueVisible, visible => Assert.False(visible()));
            FocusCue.SetVisible(host, false);

            // Model the cue being moved by keyboard navigation and cleared by mouse input.
            for (var i = 0; i < controls.Length; i++)
            {
                FocusCue.SetVisible(controls[i], true);
                for (var j = 0; j < controls.Length; j++)
                    Assert.Equal(i == j, isCueVisible[j]());
                FocusCue.SetVisible(controls[i], false);
                Assert.All(isCueVisible, visible => Assert.False(visible()));
            }
        });
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Input_validation_empty_password_and_danger_menu_states_are_local(string theme)
    {
        RunSta(() =>
        {
            var host = CreateHost(theme, """
                <TextBox x:Name="Text" Text="value"/>
                <PasswordBox x:Name="Password"/>
                <ComboBox x:Name="Combo"/>
                <MenuItem x:Name="NormalMenu" Header="Normal"/>
                <MenuItem x:Name="DangerMenu" Header="Danger"/>
                """);
            var text = Part<TextBox>(host, "Text");
            var password = Part<PasswordBox>(host, "Password");
            var combo = Part<ComboBox>(host, "Combo");
            var normal = Part<MenuItem>(host, "NormalMenu");
            var danger = Part<MenuItem>(host, "DangerMenu");
            var textBorder = Part<Border>(text, "Bd");
            var passwordBorder = Part<Border>(password, "Bd");
            var placeholder = Part<TextBlock>(password, "Placeholder");
            var dangerColor = ColorOf((Brush)host.FindResource("DangerTextBrush"));
            var primaryColor = ColorOf((Brush)host.FindResource("PrimaryTextBrush"));

            Color[] InputBorders() => [ColorOf(textBorder.BorderBrush),
                ColorOf(passwordBorder.BorderBrush), ColorOf(combo.BorderBrush)];

            var initial = InputBorders();
            Assert.DoesNotContain(dangerColor, initial);
            InputAssist.SetIsInvalid(host, true);
            Assert.Equal(initial, InputBorders());
            InputAssist.SetIsInvalid(host, false);

            var inputs = new Control[] { text, password, combo };
            for (var i = 0; i < inputs.Length; i++)
            {
                InputAssist.SetIsInvalid(inputs[i], true);
                var actual = InputBorders();
                for (var j = 0; j < inputs.Length; j++)
                    Assert.Equal(i == j ? dangerColor : initial[j], actual[j]);
                InputAssist.SetIsInvalid(inputs[i], false);
                Assert.Equal(initial, InputBorders());
            }

            Assert.Equal(Visibility.Visible, placeholder.Visibility);
            password.Password = "test-value";
            Assert.Equal(Visibility.Collapsed, placeholder.Visibility);
            password.Clear();
            Assert.Equal(Visibility.Visible, placeholder.Visibility);

            MenuAssist.SetIsDanger(host, true);
            Assert.Equal(primaryColor, ColorOf(normal.Foreground));
            Assert.Equal(primaryColor, ColorOf(danger.Foreground));
            MenuAssist.SetIsDanger(host, false);

            MenuAssist.SetIsDanger(danger, true);
            Assert.Equal(dangerColor, ColorOf(danger.Foreground));
            Assert.Equal(primaryColor, ColorOf(normal.Foreground));
            MenuAssist.SetIsDanger(danger, false);
            Assert.Equal(primaryColor, ColorOf(danger.Foreground));
        });
    }

    private static ContentControl CreateHost(string theme, string children, bool includeLocalStyles = false)
    {
        var host = new ContentControl();
        var resources = WpfResourceTestHost.LoadApplicationResources();
        if (theme == "Dark")
            resources.MergedDictionaries[0] = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Cavdeck;component/Themes/Colors.Dark.xaml")
            };
        host.Resources.MergedDictionaries.Add(resources);
        if (includeLocalStyles)
        {
            host.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Cavdeck;component/Features/Explorer/FileGlyph.xaml")
            });
            // SettingsTabItem is scoped to its UserControl. Load its real style without
            // constructing the entire Settings page and its view model.
            XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            var settings = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckSettings.xaml"));
            var style = new XElement(settings.Descendants(wpf + "Style").Single(
                element => (string?)element.Attribute(xaml + "Key") == "SettingsTabItem"));
            style.Attribute(xaml + "Key")!.Remove();
            style.SetAttributeValue("xmlns", wpf.NamespaceName);
            style.SetAttributeValue(XNamespace.Xmlns + "x", xaml.NamespaceName);
            style.SetAttributeValue(XNamespace.Xmlns + "controls", "clr-namespace:Cavdeck.App.Controls;assembly=Cavdeck");
            host.Resources["SettingsTabItem"] = (Style)XamlReader.Parse(style.ToString());
        }

        host.Template = (ControlTemplate)XamlReader.Parse($"""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                             TargetType="ContentControl">
                <StackPanel>
                    {children}
                </StackPanel>
            </ControlTemplate>
            """);
        host.ApplyTemplate();
        host.Measure(new Size(800, 800));
        host.Arrange(new Rect(0, 0, 800, 800));
        host.UpdateLayout();
        return host;
    }

    private static Func<bool> ObserveCue(ContentControl host, Control control)
    {
        if (control is Button)
        {
            var ring = Part<Border>(control, "FocusRing");
            return () => ring.Opacity == 1;
        }
        if (control is TabItem)
        {
            var ring = Part<Border>(control, "FocusRing");
            return () => ring.Visibility == Visibility.Visible;
        }

        var border = Part<Border>(control, control.Name == "Tile" ? "Tile" : "Row");
        var focusColor = ColorOf((Brush)host.FindResource("FocusBorderBrush"));
        return () => ColorOf(border.BorderBrush) == focusColor;
    }

    private static T Part<T>(Control control, string name) where T : FrameworkElement
    {
        control.ApplyTemplate();
        return Assert.IsAssignableFrom<T>(control.Template.FindName(name, control));
    }

    private static Color ColorOf(Brush brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "WPF template state test timed out.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
