using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DOpusWhisper.App.Services;
using DOpusWhisper.App.ViewModels;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ListerDockingService _docking;

    public MainWindow(MainViewModel vm, DOpusBridgeService dopusBridge)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = _vm;

        _docking = new ListerDockingService(this);
        _docking.Configure(ScaledDockedWidth(), _vm.Settings.DockInsideWhenRoom);

        _vm.PopOutChanged += (_, poppedOut) => ApplyLayoutMode(poppedOut);
        _vm.OpenSettingsRequested += (_, _) => OpenSettings();
        _vm.CloseRequested += (_, _) => Close();
        _vm.RenameSpeakerRequested += OnRenameSpeakerRequested;

        Loaded += (_, _) =>
        {
            ApplyLayoutMode(_vm.IsPoppedOut);
            if (!_vm.IsPoppedOut)
            {
                _docking.Start();
            }
        };

        Closed += (_, _) =>
        {
            _docking.Dispose();
        };
    }

    private int ScaledDockedWidth() =>
        (int)Math.Round(_vm.Settings.DockedWidth * Math.Clamp(_vm.Settings.UiScale, 0.85, 1.60));

    public void UpdateListerTarget(ListerBounds bounds)
    {
        _docking.Configure(ScaledDockedWidth(), _vm.Settings.DockInsideWhenRoom, bounds);
    }

    public void ShowAndActivate()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void OpenSettings()
    {
        var settingsVm = _vm.CreateSettingsViewModel();
        var dlg = new SettingsWindow(settingsVm) { Owner = this };
        dlg.ShowDialog();
        _vm.RefreshSegmentColors();
        _docking.Configure(ScaledDockedWidth(), _vm.Settings.DockInsideWhenRoom);
        ApplyLayoutMode(_vm.IsPoppedOut);
    }

    private void ApplyLayoutMode(bool poppedOut)
    {
        if (poppedOut)
        {
            _docking.SetDockedMode(false);
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            var scale = Math.Clamp(_vm.Settings.UiScale, 0.85, 1.60);
            var work = SystemParameters.WorkArea;
            Width = Math.Min(work.Width * 0.95, Math.Max(820, _vm.Settings.PopoutWidth) * scale);
            Height = Math.Min(work.Height * 0.92, Math.Max(540, _vm.Settings.PopoutHeight) * scale);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            // Switch to spacious 2-column side-by-side layout
            QueueRowDef.Height = new GridLength(1, GridUnitType.Star);
            SplitterRowDef.Height = new GridLength(0);
            ResultsRowDef.Height = new GridLength(0);

            LeftColDef.Width = new GridLength(430, GridUnitType.Pixel);
            SplitterColDef.Width = new GridLength(6);
            RightColDef.Width = new GridLength(1, GridUnitType.Star);

            Grid.SetRow(QueuePane, 0);
            Grid.SetColumn(QueuePane, 0);

            Grid.SetRow(BodySplitter, 0);
            Grid.SetColumn(BodySplitter, 1);

            Grid.SetRow(ResultsPane, 0);
            Grid.SetColumn(ResultsPane, 2);

            QueueListView.MaxHeight = double.PositiveInfinity;
        }
        else
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResizeWithGrip;

            // Switch to compact stacked right-sidebar layout
            LeftColDef.Width = new GridLength(1, GridUnitType.Star);
            SplitterColDef.Width = new GridLength(0);
            RightColDef.Width = new GridLength(0);

            QueueRowDef.Height = new GridLength(240, GridUnitType.Pixel);
            SplitterRowDef.Height = new GridLength(6);
            ResultsRowDef.Height = new GridLength(1, GridUnitType.Star);

            Grid.SetRow(QueuePane, 0);
            Grid.SetColumn(QueuePane, 0);

            Grid.SetRow(BodySplitter, 1);
            Grid.SetColumn(BodySplitter, 0);

            Grid.SetRow(ResultsPane, 2);
            Grid.SetColumn(ResultsPane, 0);

            QueueListView.MaxHeight = 260;
            _docking.SetDockedMode(true);
        }
    }

    private async void OnRenameSpeakerRequested(object? sender, TranscriptSegmentRow segRow)
    {
        var (existingSpeakers, profileNames) = _vm.GetSpeakerPickerOptions();
        var dlg = new SpeakerRenameDialog(segRow.SpeakerLabel, existingSpeakers, profileNames, _vm.UiScale)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
        {
            await _vm.ApplySpeakerRenameAsync(segRow, dlg.SpeakerName, dlg.ApplyToAllMatching, dlg.SaveAsVoiceProfile);
        }
    }

    private void OnSegmentContainerPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.ClickToPlayResults || sender is not FrameworkElement fe || fe.DataContext is not TranscriptSegmentRow row)
        {
            return;
        }

        var origin = e.OriginalSource as DependencyObject;
        if (FindVisualAncestor<Button>(origin) is not null)
        {
            return;
        }

        if (FindVisualAncestor<TextBox>(origin) is TextBox tb && tb.IsKeyboardFocusWithin)
        {
            return;
        }

        _vm.SeekToSegment(row);
    }

    private void OnSegmentTextPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        e.Handled = true;
        if (sender is TextBox tb && tb.DataContext is TranscriptSegmentRow row)
        {
            var newRow = _vm.SplitSegmentAt(row, tb.CaretIndex);
            if (newRow is not null)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    if (SegmentItemsControl.ItemContainerGenerator.ContainerFromItem(newRow) is DependencyObject container)
                    {
                        var nextTb = FindVisualChild<TextBox>(container);
                        if (nextTb is not null)
                        {
                            nextTb.Focus();
                            nextTb.CaretIndex = 0;
                        }
                    }
                }, DispatcherPriority.Loaded);
            }
        }
    }

    private static T? FindVisualAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var found = FindVisualChild<T>(child);
            if (found is not null) return found;
        }
        return null;
    }

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            _vm.IsPoppedOut = !_vm.IsPoppedOut;
            return;
        }

        if (_vm.IsPoppedOut && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            _vm.AddFiles(files, QueueItemSource.DragAndDrop, startImmediately: false);
        }
    }

    private void OnPreviewSliderDown(object sender, MouseButtonEventArgs e) => _vm.IsUserSeeking = true;

    private void OnPreviewSliderUp(object sender, MouseButtonEventArgs e)
    {
        _vm.IsUserSeeking = false;
        if (sender is Slider slider)
        {
            _vm.SeekPreview(slider.Value);
        }
    }
}
