using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ClearMyWindows.App.ViewModels;
using ClearMyWindows.App.Windows;

namespace ClearMyWindows.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly DispatcherTimer _telemetryTimer;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
        ShellView.DataContext = _viewModel;

        ShellView.MinimizeRequested += () => WindowState = WindowState.Minimized;
        ShellView.MaximizeRestoreRequested += ToggleMaximizeRestore;
        ShellView.CloseRequested += Close;
        ShellView.OpenExclusionsRequested += OpenExclusionsDialog;

        PreviewKeyDown += OnWindowPreviewKeyDown;
        StateChanged += OnWindowStateChanged;

        _telemetryTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _telemetryTimer.Tick += (_, _) => _viewModel.RefreshSystemHealthPill();
        _telemetryTimer.Start();
        Closed += (_, _) => _telemetryTimer.Stop();
    }

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        OuterWindowFrame.Margin = WindowState == WindowState.Maximized
            ? new Thickness(7)
            : new Thickness(0);
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.OemComma && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            OpenExclusionsDialog();
        }
    }

    private void OpenExclusionsDialog()
    {
        ExclusionsWindow dialog = new(_viewModel.ExclusionStore)
        {
            Owner = this
        };
        dialog.ShowDialog();
        if (dialog.Changed)
        {
            _viewModel.RefreshAfterExclusionsEdited();
        }
    }
}
