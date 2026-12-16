using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ClearMyWindows.App.Accessibility;
using ClearMyWindows.App.Themes;
using ClearMyWindows.App.ViewModels;
using ClearMyWindows.Core.Models;

namespace ClearMyWindows.App.Controls;

public partial class MainShellControl : UserControl
{
    private const double SidebarRowStride = 44.0;

    public event Action? MinimizeRequested;
    public event Action? MaximizeRestoreRequested;
    public event Action? CloseRequested;
    public event Action? OpenExclusionsRequested;

    public MainShellControl()
    {
        InitializeComponent();
        Loaded += OnControlLoaded;
        Unloaded += (_, _) => SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnSystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
        {
            Dispatcher.BeginInvoke(new Action(StartAmbientAnimations));
        }
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel oldVm)
        {
            oldVm.SectionThemeChanged -= OnSectionThemeChanged;
        }

        if (e.NewValue is MainViewModel newVm)
        {
            newVm.SectionThemeChanged += OnSectionThemeChanged;
            ApplyImmediateTheme(newVm.CurrentDescriptor, newVm.SidebarSelectedIndex);
        }
    }

    private void OnControlLoaded(object sender, RoutedEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        StartAmbientAnimations();
        if (ViewModel is not null)
        {
            ApplyImmediateTheme(ViewModel.CurrentDescriptor, ViewModel.SidebarSelectedIndex);
        }
    }

    public void ApplyImmediateTheme(SectionVisualDescriptor descriptor, int sidebarIndex)
    {
        AuroraPrimaryCore.Color = descriptor.PrimaryAurora;
        AuroraPrimaryMid.Color = Color.FromArgb(0x38, descriptor.PrimaryAurora.R, descriptor.PrimaryAurora.G, descriptor.PrimaryAurora.B);

        AuroraSecondaryCore.Color = descriptor.SecondaryAurora;
        AuroraSecondaryMid.Color = Color.FromArgb(0x30, descriptor.SecondaryAurora.R, descriptor.SecondaryAurora.G, descriptor.SecondaryAurora.B);

        AuroraTertiaryCore.Color = descriptor.TertiaryAurora;
        AuroraTertiaryMid.Color = Color.FromArgb(0x26, descriptor.TertiaryAurora.R, descriptor.TertiaryAurora.G, descriptor.TertiaryAurora.B);

        if (sidebarIndex >= 0)
        {
            SidebarActivePill.Opacity = 1.0;
            SidebarActivePillTransform.Y = sidebarIndex * SidebarRowStride;
        }
        else
        {
            SidebarActivePill.Opacity = 0.0;
        }
    }

    private void OnSectionThemeChanged(SectionVisualDescriptor descriptor)
    {
        if (AccessibilityPreferences.ReduceMotion)
        {
            // Windows "Animation effects" is off: switch colors and the sidebar pill instantly.
            ApplyImmediateTheme(descriptor, ViewModel?.SidebarSelectedIndex ?? 0);
            return;
        }

        Duration colorDur = new(TimeSpan.FromMilliseconds(420));
        QuadraticEase ease = new() { EasingMode = EasingMode.EaseOut };

        AnimateGradientStop(AuroraPrimaryCore, descriptor.PrimaryAurora, colorDur, ease);
        AnimateGradientStop(AuroraPrimaryMid, Color.FromArgb(0x38, descriptor.PrimaryAurora.R, descriptor.PrimaryAurora.G, descriptor.PrimaryAurora.B), colorDur, ease);

        AnimateGradientStop(AuroraSecondaryCore, descriptor.SecondaryAurora, colorDur, ease);
        AnimateGradientStop(AuroraSecondaryMid, Color.FromArgb(0x30, descriptor.SecondaryAurora.R, descriptor.SecondaryAurora.G, descriptor.SecondaryAurora.B), colorDur, ease);

        AnimateGradientStop(AuroraTertiaryCore, descriptor.TertiaryAurora, colorDur, ease);
        AnimateGradientStop(AuroraTertiaryMid, Color.FromArgb(0x26, descriptor.TertiaryAurora.R, descriptor.TertiaryAurora.G, descriptor.TertiaryAurora.B), colorDur, ease);

        int index = ViewModel?.SidebarSelectedIndex ?? 0;
        if (index >= 0)
        {
            SidebarActivePill.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160)));
            DoubleAnimation slideAnim = new(index * SidebarRowStride, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            SidebarActivePillTransform.BeginAnimation(TranslateTransform.YProperty, slideAnim);
        }
        else
        {
            SidebarActivePill.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160)));
        }
    }

    private static void AnimateGradientStop(GradientStop stop, Color target, Duration duration, IEasingFunction ease)
    {
        ColorAnimation anim = new(target, duration)
        {
            EasingFunction = ease
        };
        stop.BeginAnimation(GradientStop.ColorProperty, anim);
    }

    private void StartAmbientAnimations()
    {
        // The drifting aurora is decorative: hide it under a contrast theme.
        AuroraBackdrop.Visibility = AccessibilityPreferences.HighContrast ? Visibility.Collapsed : Visibility.Visible;

        if (AccessibilityPreferences.ReduceMotion)
        {
            // Windows "Animation effects" is off: stop the ambient loops. The scan spinner
            // keeps turning because it is the only sign a long scan is still working.
            foreach (TranslateTransform drift in new[] { AuroraDrift1, AuroraDrift2, AuroraDrift3 })
            {
                drift.BeginAnimation(TranslateTransform.XProperty, null);
                drift.BeginAnimation(TranslateTransform.YProperty, null);
            }

            OrbHaloScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            OrbHaloScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            StartScanSpinner();
            return;
        }

        // Gentle drifting ambient aurora motion
        StartDrift(AuroraDrift1, 36, 24, TimeSpan.FromSeconds(11));
        StartDrift(AuroraDrift2, -32, 28, TimeSpan.FromSeconds(14));
        StartDrift(AuroraDrift3, 26, -20, TimeSpan.FromSeconds(13));

        // Subtle breathing Scan orb halo
        DoubleAnimation pulse = new(0.96, 1.09, TimeSpan.FromSeconds(1.8))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        OrbHaloScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        OrbHaloScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);

        StartScanSpinner();
    }

    private void StartScanSpinner()
    {
        // Continuous scanning spinner ring
        DoubleAnimation spin = new(0, 360, TimeSpan.FromSeconds(2.6))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        ScanSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, spin);
    }

    private static void StartDrift(TranslateTransform transform, double toX, double toY, TimeSpan period)
    {
        SineEase sine = new() { EasingMode = EasingMode.EaseInOut };
        DoubleAnimation animX = new(0, toX, period)
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = sine
        };
        DoubleAnimation animY = new(0, toY, period + TimeSpan.FromSeconds(2))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = sine
        };
        transform.BeginAnimation(TranslateTransform.XProperty, animX);
        transform.BeginAnimation(TranslateTransform.YProperty, animY);
    }

    private void OnSidebarSectionButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ToolSection section })
        {
            ViewModel?.SwitchSection(section);
        }
    }

    private void OnAssistantNavClick(object sender, RoutedEventArgs e) =>
        ViewModel?.SwitchSection(ToolSection.Assistant);

    private void OnOpenExclusionsClick(object sender, RoutedEventArgs e) =>
        OpenExclusionsRequested?.Invoke();

    private void OnBentoCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            ViewModel?.SelectCategoryFilterCommand.Execute(key);
        }
    }

    private void OnDrillSpaceLensClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SpaceLensRowViewModel row })
        {
            ViewModel?.DrillSpaceLensCommand.Execute(row);
        }
    }

    private void OnLaunchAppUninstallerClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InstalledAppRowViewModel appRow })
        {
            ViewModel?.LaunchUninstallerCommand.Execute(appRow);
        }
    }

    private void OnCopyWingetRowCommandClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WingetUpdateRowViewModel updateRow })
        {
            ViewModel?.CopyWingetCommand.Execute(updateRow);
        }
    }

    private void OnCompactVhdxButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: VhdxDiskRowViewModel vhdxRow })
        {
            ViewModel?.CompactVhdxDiskCommand.Execute(vhdxRow);
        }
    }

    private void OnContextRevealClick(object sender, RoutedEventArgs e)
    {
        string? path = ExtractContextMenuTargetPath(sender);
        if (!string.IsNullOrWhiteSpace(path))
        {
            ViewModel?.RevealInExplorerCommand.Execute(path);
        }
    }

    private void OnContextCopyPathClick(object sender, RoutedEventArgs e)
    {
        string? path = ExtractContextMenuTargetPath(sender);
        if (!string.IsNullOrWhiteSpace(path))
        {
            ViewModel?.CopyPathCommand.Execute(path);
        }
    }

    private void OnContextAddExclusionClick(object sender, RoutedEventArgs e)
    {
        string? path = ExtractContextMenuTargetPath(sender);
        if (!string.IsNullOrWhiteSpace(path))
        {
            ViewModel?.AddPathToExclusions(path);
        }
    }

    private static string? ExtractContextMenuTargetPath(object sender)
    {
        if (sender is MenuItem menuItem &&
            menuItem.Parent is ContextMenu ctx &&
            ctx.PlacementTarget is FrameworkElement target)
        {
            if (target.Tag is string tagPath)
            {
                return tagPath;
            }
        }

        return null;
    }

    private void OnMinimizeWindowClick(object sender, RoutedEventArgs e) => MinimizeRequested?.Invoke();
    private void OnMaximizeWindowClick(object sender, RoutedEventArgs e) => MaximizeRestoreRequested?.Invoke();
    private void OnCloseWindowClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}
