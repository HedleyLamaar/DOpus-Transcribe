using System.Windows;

namespace DOpusWhisper.App.Views;

public partial class SpeakerRenameDialog : Window
{
    public string SpeakerName => SpeakerNameBox.Text.Trim();
    public bool SaveAsVoiceProfile => SaveProfileCheck.IsChecked == true;

    public SpeakerRenameDialog(string currentLabel)
    {
        InitializeComponent();
        PromptText.Text = $"Rename '{currentLabel}' across all turns in this transcript:";
        SpeakerNameBox.Text = currentLabel.StartsWith("Speaker ", StringComparison.OrdinalIgnoreCase) ? string.Empty : currentLabel;
        SpeakerNameBox.Focus();
        SpeakerNameBox.SelectAll();
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SpeakerNameBox.Text))
        {
            MessageBox.Show(this, "Please enter a speaker name.", "Rename Speaker", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }
}
