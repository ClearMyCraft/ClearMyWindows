using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClearMyWindows.App.Controls;
using ClearMyWindows.App.ViewModels;
using ClearMyWindows.Core.Cli;

namespace ClearMyWindows.App;

public partial class App : Application
{
    private const int ATTACH_PARENT_PROCESS = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int dwProcessId);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        CliOptionsParsed headlessCli = CliOptionsParsed.Parse(e.Args);
        if (headlessCli.IsCli)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
            {
                try { AttachConsole(ATTACH_PARENT_PROCESS); } catch { }
            }

            CliRunner runner = new();
            int cliExit = runner.RunAsync(e.Args, Console.Out, Console.Error).GetAwaiter().GetResult();
            Shutdown(cliExit);
            return;
        }

        CliOptions cli = CliOptions.Parse(e.Args);

        if (!string.IsNullOrWhiteSpace(cli.SnapshotOutputPath))
        {
            int exitCode = RenderHeadlessSnapshot(cli);
            Shutdown(exitCode);
            return;
        }

        Accessibility.AccessibilityPreferences.ApplyContrastTheme(Resources);

        MainViewModel viewModel = new(isDemoMode: cli.IsDemo);
        if (!string.IsNullOrWhiteSpace(headlessCli.SpaceLensTargetDir))
        {
            _ = viewModel.OpenCustomSpaceLensFolderAsync(headlessCli.SpaceLensTargetDir);
        }
        else if (cli.IsDemo && !string.IsNullOrWhiteSpace(cli.DemoSection))
        {
            viewModel.HydrateInstantDemoSnapshot(cli.DemoSection, cli.DemoStage);
        }

        MainWindow window = new(viewModel);
        MainWindow = window;
        window.Show();
    }

    private static int RenderHeadlessSnapshot(CliOptions cli)
    {
        try
        {
            const int canvasWidth = 1600;
            const int canvasHeight = 1040;
            const int shellMarginX = 48;
            const int shellMarginY = 44;

            MainViewModel vm = new(isDemoMode: true);
            vm.HydrateInstantDemoSnapshot(cli.DemoSection ?? "smartCare", cli.DemoStage ?? "results");

            MainShellControl shell = new()
            {
                DataContext = vm
            };
            shell.ApplyImmediateTheme(vm.CurrentDescriptor, vm.SidebarSelectedIndex);

            // Outer ambient showcase frame (1600x1040) with rounded dark glass window & soft drop shadow
            Grid outerStage = new()
            {
                Width = canvasWidth,
                Height = canvasHeight,
                Background = BuildStudioBackdropBrush(vm.CurrentDescriptor.PrimaryAurora, vm.CurrentDescriptor.SecondaryAurora)
            };

            Border windowCard = new()
            {
                Margin = new Thickness(shellMarginX, shellMarginY, shellMarginX, shellMarginY),
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromRgb(10, 12, 22)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(72, 255, 255, 255)),
                BorderThickness = new Thickness(1.2),
                ClipToBounds = true,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 46,
                    ShadowDepth = 16,
                    Opacity = 0.68,
                    Direction = 270
                },
                Child = shell
            };

            outerStage.Children.Add(windowCard);

            // Force synchronous WPF layout pass & pump loaded events on the STA dispatcher
            Size targetSize = new(canvasWidth, canvasHeight);
            outerStage.Measure(targetSize);
            outerStage.Arrange(new Rect(0, 0, canvasWidth, canvasHeight));
            outerStage.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render);
            outerStage.UpdateLayout();

            RenderTargetBitmap rtb = new(canvasWidth, canvasHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(outerStage);

            string fullOutput = Path.GetFullPath(cli.SnapshotOutputPath!);
            string? parentDir = Path.GetDirectoryName(fullOutput);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using FileStream fs = new(fullOutput, FileMode.Create, FileAccess.Write, FileShare.Read);
            encoder.Save(fs);
            fs.Flush();

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Snapshot render error: {ex}");
            return 1;
        }
    }

    private static Brush BuildStudioBackdropBrush(Color primary, Color secondary)
    {
        LinearGradientBrush brush = new()
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(8, 10, 20), 0.0));
        brush.GradientStops.Add(new GradientStop(
            Color.FromRgb(
                (byte)(10 + primary.R / 10),
                (byte)(12 + primary.G / 11),
                (byte)(24 + primary.B / 8)),
            0.5));
        brush.GradientStops.Add(new GradientStop(
            Color.FromRgb(
                (byte)(9 + secondary.R / 11),
                (byte)(10 + secondary.G / 12),
                (byte)(22 + secondary.B / 9)),
            1.0));
        brush.Freeze();
        return brush;
    }

    private sealed record CliOptions(
        bool IsDemo,
        string? DemoSection,
        string? DemoStage,
        string? SnapshotOutputPath)
    {
        public static CliOptions Parse(string[] args)
        {
            bool isDemo = false;
            string? section = null;
            string? stage = null;
            string? snapshot = null;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--demo", StringComparison.OrdinalIgnoreCase))
                {
                    isDemo = true;
                }
                else if (arg.StartsWith("--demo-section=", StringComparison.OrdinalIgnoreCase))
                {
                    section = arg["--demo-section=".Length..].Trim('"');
                }
                else if (string.Equals(arg, "--demo-section", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    section = args[++i].Trim('"');
                }
                else if (arg.StartsWith("--demo-stage=", StringComparison.OrdinalIgnoreCase))
                {
                    stage = arg["--demo-stage=".Length..].Trim('"');
                }
                else if (string.Equals(arg, "--demo-stage", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    stage = args[++i].Trim('"');
                }
                else if (arg.StartsWith("--demo-snapshot=", StringComparison.OrdinalIgnoreCase))
                {
                    snapshot = arg["--demo-snapshot=".Length..].Trim('"');
                    isDemo = true;
                }
                else if (string.Equals(arg, "--demo-snapshot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    snapshot = args[++i].Trim('"');
                    isDemo = true;
                }
            }

            return new CliOptions(isDemo, section, stage, snapshot);
        }
    }
}
