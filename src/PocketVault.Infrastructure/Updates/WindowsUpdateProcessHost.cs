// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;

namespace PocketVault.Infrastructure.Updates;

public sealed class WindowsUpdateProcessHost : IUpdateProcessHost
{
    public async Task<bool> StartHelperAndWaitReadyAsync(ProcessStartInfo startInfo, EventWaitHandle readySignal,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var process = Process.Start(startInfo);
        if (process is null) return false;
        try
        {
            var elapsed = Stopwatch.StartNew();
            while (!readySignal.WaitOne(0) && elapsed.Elapsed < timeout)
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
            if (readySignal.WaitOne(0)) return true;
            await StopStartedHelperAsync(process).ConfigureAwait(false);
            return false;
        }
        catch
        {
            await StopStartedHelperAsync(process).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<ParentProcessExitResult> WaitForParentExitAsync(int processId, TimeSpan timeout,
        Action parentHandleAcquired, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parentHandleAcquired);
        if (processId <= 0 || timeout <= TimeSpan.Zero) return new(false, null);
        Process process;
        try { process = Process.GetProcessById(processId); }
        catch (ArgumentException) { return new(false, null); }
        catch (InvalidOperationException) { return new(false, null); }

        using (process)
        using (var timeoutSource = new CancellationTokenSource(timeout))
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token))
        {
            try
            {
                var executablePath = process.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(executablePath)) return new(false, null);
                executablePath = Path.GetFullPath(executablePath);
                parentHandleAcquired();
                await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
                return new(true, executablePath);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new(false, null, TimedOut: true);
            }
        }
    }

    public async Task<int> RunInstallerAsync(string installerPath, string installationDirectory, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(installerPath)
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            WindowStyle = ProcessWindowStyle.Normal,
            WorkingDirectory = installationDirectory
        };
        start.ArgumentList.Add("/SILENT");
        start.ArgumentList.Add("/NORESTART");
        start.ArgumentList.Add("/DIR=" + installationDirectory);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível iniciar o instalador.");
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode;
    }

    public bool Relaunch(string executablePath)
    {
        var fullPath = Path.GetFullPath(executablePath);
        using var process = Process.Start(new ProcessStartInfo(fullPath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory
        });
        return process is not null;
    }

    private static async Task StopStartedHelperAsync(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: false);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
