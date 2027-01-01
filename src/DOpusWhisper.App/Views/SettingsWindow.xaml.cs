using System.Windows;
using DOpusWhisper.App.ViewModels;

namespace DOpusWhisper.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += (_, _) =>
        {
            DialogResult = true;
            Close();
        };
    }
}
