using System.Windows;
using System.Windows.Controls;

namespace DOpusWhisper.App.Views;

public partial class SpeakerRenameDialog : Window
{
    private const string PlaceholderItem = "— Select existing speaker —";
    private const string EmptyListItem = "(No existing speakers yet)";

    private readonly string _currentLabel;
    private readonly IReadOnlyList<string> _existingSpeakers;
    private readonly HashSet<string> _profileNames;
    private bool _suppressSync;

    public string SpeakerName { get; private set; } = string.Empty;
    public bool ApplyToAllMatching { get; private set; } = true;
    public bool SaveAsVoiceProfile => SaveProfileCheck.IsChecked == true;

    public SpeakerRenameDialog(
        string currentLabel,
        IReadOnlyList<string> existingSpeakers,
        IReadOnlyCollection<string> profileNames,
        double uiScale = 1.0)
    {
        InitializeComponent();

        _currentLabel = currentLabel;
        _existingSpeakers = existingSpeakers;
        _profileNames = new HashSet<string>(profileNames, StringComparer.OrdinalIgnoreCase);

        var scale = Math.Clamp(uiScale, 0.85, 1.60);
        DialogScaleTransform.ScaleX = scale;
        DialogScaleTransform.ScaleY = scale;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(work.Width * 0.90, 440 * scale);
        Height = Math.Min(work.Height * 0.90, 390 * scale);

        PromptText.Text = $"Assign speaker for '{currentLabel}':";
        ScopeAllRadio.Content = $"All entries for '{currentLabel}' in this recording";

        if (existingSpeakers.Count == 0)
        {
            ExistingSpeakerCombo.Items.Add(EmptyListItem);
            ExistingSpeakerCombo.SelectedIndex = 0;
            ExistingSpeakerCombo.IsEnabled = false;
            NewSpeakerNameBox.Focus();
        }
        else
        {
            ExistingSpeakerCombo.Items.Add(PlaceholderItem);
            foreach (var name in existingSpeakers)
            {
                ExistingSpeakerCombo.Items.Add(name);
            }
            ExistingSpeakerCombo.SelectedIndex = 0;
            ExistingSpeakerCombo.Focus();
        }
    }

    private void OnExistingSpeakerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSync) return;
        if (ExistingSpeakerCombo.SelectedIndex > 0)
        {
            _suppressSync = true;
            NewSpeakerNameBox.Text = string.Empty;
            DuplicateHintText.Visibility = Visibility.Collapsed;
            _suppressSync = false;
        }
    }

    private void OnNewSpeakerTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSync) return;

        var typed = NewSpeakerNameBox.Text.Trim();
        if (!string.IsNullOrEmpty(typed) && ExistingSpeakerCombo.IsEnabled && ExistingSpeakerCombo.SelectedIndex > 0)
        {
            _suppressSync = true;
            ExistingSpeakerCombo.SelectedIndex = 0;
            _suppressSync = false;
        }

        var matched = FindExistingMatch(typed);
        if (matched is not null)
        {
            DuplicateHintText.Text = $"'{matched}' already exists in your speaker list / voice profiles. Clicking Apply will ask how to assign them.";
            DuplicateHintText.Visibility = Visibility.Visible;
        }
        else
        {
            DuplicateHintText.Visibility = Visibility.Collapsed;
        }
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        var typed = NewSpeakerNameBox.Text.Trim();
        var selectedExisting = ExistingSpeakerCombo.IsEnabled && ExistingSpeakerCombo.SelectedIndex > 0
            ? ExistingSpeakerCombo.SelectedItem as string
            : null;

        if (!string.IsNullOrEmpty(typed))
        {
            var matched = FindExistingMatch(typed);
            if (matched is not null)
            {
                var answer = MessageBox.Show(
                    this,
                    $"'{matched}' already exists as a saved speaker.\n\n" +
                    $"• Yes — Assign '{matched}' to ALL entries for '{_currentLabel}' across this recording\n" +
                    $"• No — Assign '{matched}' to THIS entry only\n" +
                    $"• Cancel — Go back and enter a different name",
                    "Existing Speaker Found",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);

                if (answer == MessageBoxResult.Yes)
                {
                    SpeakerName = matched;
                    ApplyToAllMatching = true;
                    DialogResult = true;
                }
                else if (answer == MessageBoxResult.No)
                {
                    SpeakerName = matched;
                    ApplyToAllMatching = false;
                    DialogResult = true;
                }
                return;
            }

            SpeakerName = typed;
            ApplyToAllMatching = ScopeAllRadio.IsChecked == true;
            DialogResult = true;
            return;
        }

        if (!string.IsNullOrWhiteSpace(selectedExisting))
        {
            SpeakerName = selectedExisting;
            ApplyToAllMatching = ScopeAllRadio.IsChecked == true;
            DialogResult = true;
            return;
        }

        MessageBox.Show(
            this,
            "Please select an existing speaker or enter a new speaker name.",
            "Assign Speaker",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private string? FindExistingMatch(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return null;

        var fromSpeakers = _existingSpeakers.FirstOrDefault(s =>
            string.Equals(s, candidate, StringComparison.OrdinalIgnoreCase));
        if (fromSpeakers is not null) return fromSpeakers;

        return _profileNames.FirstOrDefault(p =>
            string.Equals(p, candidate, StringComparison.OrdinalIgnoreCase));
    }
}
