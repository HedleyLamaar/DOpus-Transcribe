using System.Windows;
using DOpusWhisper.App.ViewModels;

namespace DOpusWhisper.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ApplyWindowScale(viewModel.UiScale);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.UiScale))
            {
                ApplyWindowScale(viewModel.UiScale);
            }
        };
        viewModel.PickProfileColorRequested += (_, profile) =>
        {
            var dlg = new ColorPickerDialog(profile.Name, profile.ColorHex, viewModel.UiScale)
            {
                Owner = this
            };
            if (dlg.ShowDialog() == true)
            {
                viewModel.ApplyProfileColor(profile, dlg.SelectedColorHex);
            }
        };
        viewModel.RequestClose += (_, _) =>
        {
            DialogResult = true;
            Close();
        };
    }

    private void ApplyWindowScale(double uiScale)
    {
        var scale = Math.Clamp(uiScale, 0.85, 1.60);
        var work = SystemParameters.WorkArea;
        Width = Math.Min(work.Width * 0.94, 760 * scale);
        Height = Math.Min(work.Height * 0.92, 620 * scale);
    }
}
