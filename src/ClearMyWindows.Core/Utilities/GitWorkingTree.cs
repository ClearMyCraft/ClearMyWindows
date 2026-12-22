using System.Diagnostics;

namespace ClearMyWindows.Core.Utilities;

/// <summary>
/// Answers one question before a folder is offered for removal: could unsaved work be lost?
/// Every doubt counts as yes. If Git is missing, fails, or takes too long, the folder is treated as
/// having changes, so it is shown but never selected.
/// </summary>
public static class GitWorkingTree
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public static Task<bool> MayHaveUncommittedChangesAsync(string directory, CancellationToken cancellationToken) =>
        MayHaveUncommittedChangesAsync(directory, SystemTools.Git, DefaultTimeout, cancellationToken);

    public static async Task<bool> MayHaveUncommittedChangesAsync(
        string directory,
        string? gitPath,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (FindRepositoryRoot(directory) is null)
        {
            return false;
        }

        if (gitPath is null)
        {
            return true;
        }

        ProcessStartInfo psi = new()
        {
            FileName = gitPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        // A repository can name a program to run as its file system monitor. Never start it.
        foreach (string argument in new[] { "-c", "core.fsmonitor=false", "-C", directory, "status", "--porcelain", "--untracked-files=normal", "--", "." })
        {
            psi.ArgumentList.Add(argument);
        }
        foreach (string name in psi.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            psi.Environment.Remove(name);
        }
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";

        using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        Process? process = null;
        try
        {
            process = Process.Start(psi);
            if (process is null)
            {
                return true;
            }

            process.BeginErrorReadLine();
            // One character is enough to know, and reading before waiting keeps a long list of
            // changes from filling the pipe and blocking Git for ever.
            char[] first = new char[1];
            if (await process.StandardOutput.ReadAsync(first.AsMemory(), timeoutSource.Token) > 0)
            {
                return true;
            }

            await process.WaitForExitAsync(timeoutSource.Token);
            return process.ExitCode != 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return true;
        }
        finally
        {
            Stop(process);
        }
    }

    /// <summary>
    /// Looks for ".git" in the folder and every parent. It is a folder in a normal checkout and a
    /// file in a linked worktree or submodule.
    /// </summary>
    public static string? FindRepositoryRoot(string directory)
    {
        for (DirectoryInfo? current = new(directory); current is not null; current = current.Parent)
        {
            if (Path.Exists(Path.Combine(current.FullName, ".git")))
            {
                return current.FullName;
            }
        }

        return null;
    }

    private static void Stop(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // It ended between the check and the call.
        }
        finally
        {
            process.Dispose();
        }
    }
}
