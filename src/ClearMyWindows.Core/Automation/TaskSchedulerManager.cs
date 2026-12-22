using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Automation;

public enum PreviewScheduleFrequency
{
    Off,
    Daily,
    Weekly
}

public sealed record PreviewScheduleSettings(
    PreviewScheduleFrequency Frequency = PreviewScheduleFrequency.Off,
    int LowStorageThresholdGb = 20);

/// <summary>
/// Manages a user-level Windows Task Scheduler task ('ClearMyWindows_PreviewScan') via schtasks.exe
/// running 'ClearMyWindows.exe --cli --dry-run --notify --low-storage-gb <N>'.
/// Scheduled runs strictly perform read-only preview scans and notifications — never unattended deletions.
/// </summary>
public sealed class TaskSchedulerManager
{
    public const string ScheduledTaskName = "ClearMyWindows_PreviewScan";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _settingsFilePath;
    private readonly Func<IReadOnlyList<string>, (int ExitCode, string Output)> _schtasksExecutor;

    public TaskSchedulerManager(
        EnvironmentPaths? paths = null,
        string? settingsFilePath = null,
        Func<IReadOnlyList<string>, (int ExitCode, string Output)>? schtasksExecutorOverride = null)
    {
        EnvironmentPaths env = paths ?? new EnvironmentPaths();
        _settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? Path.Combine(env.LocalAppData, "ClearMyWindows", "scheduler-settings.json")
            : settingsFilePath;
        _schtasksExecutor = schtasksExecutorOverride ?? ExecuteSchtasksWindows;
    }

    public PreviewScheduleSettings LoadSettings()
    {
        if (!File.Exists(_settingsFilePath))
        {
            return new PreviewScheduleSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<PreviewScheduleSettings>(
                       File.ReadAllText(_settingsFilePath),
                       JsonOpts)
                   ?? new PreviewScheduleSettings();
        }
        catch
        {
            return new PreviewScheduleSettings();
        }
    }

    public (bool Succeeded, string Message) ApplySchedule(
        PreviewScheduleFrequency frequency,
        int lowStorageThresholdGb,
        string executablePath,
        bool isDemoMode = false)
    {
        int normalizedThreshold = lowStorageThresholdGb switch
        {
            <= 10 => 10,
            <= 25 => 20,
            _ => 40
        };

        PreviewScheduleSettings updated = new(frequency, normalizedThreshold);
        SaveSettings(updated);

        if (isDemoMode)
        {
            return (true, frequency == PreviewScheduleFrequency.Off
                ? "Demo Mode: Simulated disabling scheduled preview task."
                : $"Demo Mode: Simulated scheduling {frequency} read-only preview scan (low-storage alert at {normalizedThreshold} GB).");
        }

        if (frequency == PreviewScheduleFrequency.Off)
        {
            (int code, _) = _schtasksExecutor(["/Delete", "/F", "/TN", ScheduledTaskName]);
            return (true, code == 0
                ? "Removed scheduled preview scan from Windows Task Scheduler."
                : "Scheduled preview scan is turned off.");
        }

        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return (false, "Executable path is required to register scheduled preview task.");
        }

        string actionCommand = BuildSafePreviewTaskCommand(executablePath, normalizedThreshold);
        List<string> args =
        [
            "/Create",
            "/F",
            "/TN",
            ScheduledTaskName,
            "/SC",
            frequency == PreviewScheduleFrequency.Weekly ? "WEEKLY" : "DAILY"
        ];

        if (frequency == PreviewScheduleFrequency.Weekly)
        {
            args.Add("/D");
            args.Add("MON");
        }

        args.Add("/ST");
        args.Add("10:00");
        args.Add("/TR");
        args.Add(actionCommand);

        (int exitCode, string output) = _schtasksExecutor(args);
        return exitCode == 0
            ? (true, $"Scheduled {frequency.ToString().ToLowerInvariant()} preview-only scan (low-storage alert < {normalizedThreshold} GB).")
            : (false, $"Task Scheduler returned exit code {exitCode}: {output.Trim()}");
    }

    public static string BuildSafePreviewTaskCommand(string executablePath, int lowStorageThresholdGb)
    {
        string fullExe = Path.GetFullPath(executablePath);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"\"{fullExe}\" --cli --dry-run --notify --low-storage-gb {lowStorageThresholdGb}");
    }

    private void SaveSettings(PreviewScheduleSettings settings)
    {
        string? dir = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(_settingsFilePath, JsonSerializer.Serialize(settings, JsonOpts));
    }

    private static (int ExitCode, string Output) ExecuteSchtasksWindows(IReadOnlyList<string> arguments)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return (1, "Windows Task Scheduler requires Windows.");
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.InSystem32("schtasks.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string arg in arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return (1, "Unable to launch schtasks.exe.");
            }

            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            return (proc.ExitCode, string.IsNullOrWhiteSpace(stderr) ? stdout : stderr);
        }
        catch (Exception ex)
        {
            return (1, ex.Message);
        }
    }
}
