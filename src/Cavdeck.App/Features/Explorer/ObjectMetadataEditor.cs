using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Cavdeck.App.Controls;
using Cavdeck.App.Localization;
using Cavdeck.Domain.Storage;

namespace Cavdeck.App.Features.Explorer;

internal static class MetadataFields
{
    public static KeyValuePair<string, string?>[] Headers(ObjectHttpMetadata h) =>
    [
        new("Content-Type", h.ContentType), new("Cache-Control", h.CacheControl),
        new("Content-Disposition", h.ContentDisposition), new("Content-Encoding", h.ContentEncoding),
        new("Content-Language", h.ContentLanguage), new("Expires", h.Expires)
    ];

    public static string? SuggestedType(string key) => System.IO.Path.GetExtension(key).ToLowerInvariant() switch
    {
        ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp",
        ".svg" => "image/svg+xml", ".gif" => "image/gif", ".mp4" => "video/mp4",
        ".mp3" => "audio/mpeg", ".pdf" => "application/pdf", ".json" => "application/json",
        ".html" or ".htm" => "text/html", ".css" => "text/css", ".js" => "text/javascript",
        ".txt" => "text/plain", ".wasm" => "application/wasm",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".csv" => "text/csv", ".xml" => "application/xml", ".zip" => "application/zip", _ => null
    };
}

internal sealed class ObjectMetadataEditor : StackPanel, IDialogSubmitState
{
    private readonly LocalizationService _texts;
    private readonly ObjectMetadataSnapshot _original;
    private readonly TextBox[] _headers;
    private readonly FormField[] _headerFields;
    private readonly StackPanel _custom = new();
    private readonly TextBlock _validation = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly List<(TextBox Key, TextBox Value, FormField KeyField, FormField ValueField, UIElement Row)> _rows = [];
    private readonly TextBlock _usage = new() { TextWrapping = TextWrapping.Wrap };
    private bool _initializing = true, _blocked;
    public bool IsSaving { get; private set; }
    public bool IsDirty => !TryBuild(out var value) || !_original.Values.SameAs(value!);
    public bool CanSubmit => !IsSaving && !_blocked && TryBuild(out var value) && !_original.Values.SameAs(value!);
    public event EventHandler? CanSubmitChanged;

    public ObjectMetadataEditor(LocalizationService texts, ObjectMetadataSnapshot original)
    {
        _texts = texts; _original = original;
        Children.Add(Heading(texts["Metadata_Http"]));
        var advanced = new Expander { Header = texts["Metadata_Advanced"], Margin = new Thickness(0, 4, 0, 0) };
        advanced.SetResourceReference(StyleProperty, "ThemedExpander");
        var advancedFields = new StackPanel();
        advanced.Content = advancedFields;
        var fields = MetadataFields.Headers(original.Values.Http);
        _headers = fields.Select(pair => Input(pair.Key, pair.Value)).ToArray();
        _headerFields = fields.Select((pair, index) => Field(pair.Key, _headers[index])).ToArray();
        for (var i = 0; i < fields.Length; i++)
        {
            var panel = i < 3 ? (Panel)this : advancedFields;
            var group = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            group.Children.Add(_headerFields[i]);
            panel.Children.Add(group);
            if (i == 0 && MetadataFields.SuggestedType(original.Head.Key) is { } suggestion)
            {
                var use = Button(string.Format(texts["Metadata_UseType"], suggestion), "GhostButton");
                use.Margin = new Thickness(0, 4, 0, 0);
                use.Visibility = string.Equals(_headers[0].Text, suggestion, StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Collapsed : Visibility.Visible;
                _headers[0].TextChanged += (_, _) => use.Visibility = string.Equals(_headers[0].Text, suggestion, StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Collapsed : Visibility.Visible;
                use.Click += (_, _) => _headers[0].Text = suggestion;
                use.ToolTip = suggestion;
                group.Children.Add(use);
            }
            if (i == 1)
            {
                var presets = new ComboBox { Margin = new Thickness(0, 8, 0, 0),
                    ItemsSource = new[] { texts["Metadata_Preset"], "no-store", "no-cache",
                        "private, max-age=3600", "public, max-age=3600", "public, max-age=86400",
                        "public, max-age=31536000, immutable" }, SelectedIndex = 0 };
                AutomationProperties.SetName(presets, texts["Metadata_Preset"]);
                presets.SelectionChanged += (_, _) =>
                {
                    if (presets.SelectedIndex <= 0) return;
                    _headers[1].Text = (string)presets.SelectedItem;
                    presets.SelectedIndex = 0;
                };
                group.Children.Add(presets);
            }
            if (i == 2)
            {
                var shortcuts = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                foreach (var disposition in new[] { "inline", "attachment" })
                {
                    var preset = Button(disposition, "GhostButton");
                    preset.Margin = new Thickness(0, 0, 8, 0);
                    preset.Click += (_, _) => _headers[2].Text = disposition;
                    shortcuts.Children.Add(preset);
                }
                group.Children.Add(shortcuts);
            }
            if (i == 5)
            {
                var hint = new TextBlock { Text = texts["Metadata_ExpiresHint"], TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0) };
                hint.SetResourceReference(StyleProperty, "TextCaption");
                group.Children.Add(hint);
            }
        }
        advanced.IsExpanded = fields.Skip(3).Any(pair => !string.IsNullOrEmpty(pair.Value));
        Children.Add(advanced);
        Children.Add(Heading(texts["Metadata_Custom"]));
        Children.Add(_custom);
        _usage.SetResourceReference(StyleProperty, "TextCaption");
        _usage.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        _usage.Margin = new Thickness(0, 2, 0, 8);
        Children.Add(_usage);
        foreach (var pair in original.Values.Custom.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            AddRow(pair.Key, pair.Value);
        var add = Button(texts["Metadata_Add"], "SecondaryButton");
        add.Click += (_, _) => AddRow("", "");
        Children.Add(add);
        _validation.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        _error.Margin = _validation.Margin = new Thickness(0, 12, 0, 0);
        Children.Add(_validation); Children.Add(_error);
        _initializing = false;
        Changed();
    }

    private TextBox Input(string name, string? value, bool showUnset = true)
    {
        var box = new TextBox { Text = value ?? "" };
        InputAssist.SetPlaceholder(box, showUnset ? _texts["Metadata_NotSet"] : name);
        AutomationProperties.SetName(box, name);
        box.TextChanged += (_, _) => Changed();
        return box;
    }

    private static TextBlock Heading(string text)
    {
        var title = new TextBlock { Text = text, Margin = new Thickness(0, 12, 0, 12) };
        title.SetResourceReference(StyleProperty, "TextTitle");
        return title;
    }

    private static FormField Field(string label, TextBox input) =>
        new() { Label = label, Content = input };

    private static Button Button(string text, string style)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4) };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        return button;
    }

    private void AddRow(string key, string value)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var k = Input(_texts["Metadata_Key"], key, showUnset: false);
        var v = Input(_texts["Metadata_Value"], value, showUnset: false);
        var remove = Button(_texts["Metadata_Remove"], "GhostButton");
        var keyGroup = Field(_texts["Metadata_Key"], k);
        keyGroup.Margin = new Thickness(0, 0, 8, 0);
        var valueGroup = Field(_texts["Metadata_Value"], v);
        valueGroup.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(valueGroup, 1); Grid.SetColumn(remove, 2);
        remove.VerticalAlignment = VerticalAlignment.Bottom;
        remove.Margin = new Thickness(0);
        remove.SetResourceReference(MinHeightProperty, "ControlHeight");
        row.Children.Add(keyGroup); row.Children.Add(valueGroup); row.Children.Add(remove);
        _rows.Add((k, v, keyGroup, valueGroup, row)); _custom.Children.Add(row);
        remove.Click += (_, _) =>
        {
            _rows.RemoveAll(x => ReferenceEquals(x.Row, row)); _custom.Children.Remove(row); Changed();
        };
        Changed();
        if (!_initializing) { k.Focus(); k.BringIntoView(); }
    }

    private MetadataValidation Build(out ObjectMetadataValues? result)
    {
        result = null;
        var custom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _rows)
        {
            var keyIssue = ObjectMetadataRules.ValidateCustomKey(row.Key.Text);
            if (keyIssue != MetadataValidation.None) return keyIssue;
            var valueIssue = ObjectMetadataRules.ValidateCustomValue(row.Value.Text);
            if (valueIssue != MetadataValidation.None) return valueIssue;
            if (!custom.TryAdd(row.Key.Text, row.Value.Text)) return MetadataValidation.DuplicateKey;
        }
        string? Field(int i) => _headers[i].Text.Length == 0 ? null : _headers[i].Text;
        result = new(new ObjectHttpMetadata(Field(0), Field(1), Field(2), Field(3), Field(4), Field(5)), custom);
        return ObjectMetadataRules.Validate(result);
    }

    public bool TryBuild(out ObjectMetadataValues? result) => Build(out result) == MetadataValidation.None;
    private void Changed()
    {
        if (_initializing) return;
        var issue = Build(out _);
        var customEntries = _rows.Select(row =>
            new KeyValuePair<string, string>(row.Key.Text, row.Value.Text)).ToArray();
        var customBytes = ObjectMetadataRules.CustomMetadataSizeBytes(customEntries);
        _usage.Text = string.Format(_texts["Metadata_CustomUsage"], customBytes);
        _usage.SetResourceReference(TextBlock.ForegroundProperty,
            customBytes > ObjectMetadataRules.MaxCustomMetadataBytes ? "DangerTextBrush" : "MutedTextBrush");

        var duplicateKeys = _rows
            .Where(row => ObjectMetadataRules.ValidateCustomKey(row.Key.Text) == MetadataValidation.None)
            .GroupBy(row => row.Key.Text, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hasCustomFieldError = false;
        foreach (var row in _rows)
        {
            var keyIssue = ObjectMetadataRules.ValidateCustomKey(row.Key.Text);
            if (keyIssue == MetadataValidation.None && duplicateKeys.Contains(row.Key.Text))
                keyIssue = MetadataValidation.DuplicateKey;
            var valueIssue = ObjectMetadataRules.ValidateCustomValue(row.Value.Text);
            row.KeyField.Error = keyIssue == MetadataValidation.None ? "" : _texts["Metadata_Validation_" + keyIssue];
            row.ValueField.Error = valueIssue == MetadataValidation.None ? "" : _texts["Metadata_Validation_" + valueIssue];
            hasCustomFieldError |= keyIssue != MetadataValidation.None || valueIssue != MetadataValidation.None;
        }

        // Reuse FormField's focus/error chrome and the same domain validation
        // for individual HTTP fields; keep aggregate errors in the summary.
        var hasFieldError = false;
        for (var i = 0; i < _headers.Length; i++)
        {
            var value = _headers[i].Text.Length == 0 ? null : _headers[i].Text;
            var http = new ObjectHttpMetadata(i == 0 ? value : null, i == 1 ? value : null,
                i == 2 ? value : null, i == 3 ? value : null, i == 4 ? value : null, i == 5 ? value : null);
            var fieldIssue = ObjectMetadataRules.Validate(new ObjectMetadataValues(http, new Dictionary<string, string>()));
            _headerFields[i].Error = fieldIssue == MetadataValidation.None ? "" : _texts["Metadata_Validation_" + fieldIssue];
            hasFieldError |= fieldIssue != MetadataValidation.None;
        }
        var showSummary = issue == MetadataValidation.TooLarge ||
            issue != MetadataValidation.None && !hasFieldError && !hasCustomFieldError;
        _validation.Text = showSummary ? _texts["Metadata_Validation_" + issue] : "";
        _validation.Visibility = showSummary ? Visibility.Visible : Visibility.Collapsed;
        CanSubmitChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetSaving(bool saving)
    {
        IsSaving = saving;
        // Disable editor fields but leave status visible; the dialog keeps Save disabled.
        foreach (UIElement child in Children)
            if (child != _error && child != _validation) child.IsEnabled = !saving;
        if (saving) _error.Text = _texts["Metadata_Saving"];
        else if (_error.Text == _texts["Metadata_Saving"]) _error.Text = "";
        _error.SetResourceReference(TextBlock.ForegroundProperty, saving ? "MutedTextBrush" : "DangerTextBrush");
        _error.Visibility = string.IsNullOrEmpty(_error.Text) ? Visibility.Collapsed : Visibility.Visible;
        CanSubmitChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ShowError(string error, bool block)
    {
        _error.Text = error; _blocked = block;
        _error.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        _error.Visibility = Visibility.Visible;
        _error.BringIntoView();
        CanSubmitChanged?.Invoke(this, EventArgs.Empty);
    }
}
