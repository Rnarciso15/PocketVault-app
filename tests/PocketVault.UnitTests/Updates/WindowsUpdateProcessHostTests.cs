// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using PocketVault.Application.Updates;
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class WindowsUpdateProcessHostTests
{
    [Fact]
    public async Task StartHelperAndWaitReadyAsync_ObservesNamedWindowsEventFromChildProcess()
    {
        var eventName = EventName();
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);
        var command = $"$e=[System.Threading.EventWaitHandle]::OpenExisting('{eventName}'); $e.Set(); $e.Dispose()";
        var start = PowerShell(command);

        var started = await new WindowsUpdateProcessHost().StartHelperAndWaitReadyAsync(
            start, ready, TimeSpan.FromSeconds(15), CancellationToken.None);

        Assert.True(started);
        Assert.True(ready.WaitOne(0));
    }

    [Fact]
    public async Task WaitForParentExitAsync_CapturesProcessPathAndWaitsForNaturalExit()
    {
        var releaseName = EventName();
        var childReadyName = EventName();
        using var release = new EventWaitHandle(false, EventResetMode.ManualReset, releaseName);
        using var childReady = new EventWaitHandle(false, EventResetMode.ManualReset, childReadyName);
        using var parent = Process.Start(PowerShell(
            $"$e=[System.Threading.EventWaitHandle]::OpenExisting('{releaseName}'); $s=[System.Threading.EventWaitHandle]::OpenExisting('{childReadyName}'); $s.Set(); [void]$e.WaitOne(15000); $e.Dispose(); $s.Dispose()"))!;
        if (!childReady.WaitOne(TimeSpan.FromSeconds(10)))
        {
            if (!parent.HasExited) parent.Kill(entireProcessTree: false);
            parent.WaitForExit();
            Assert.Fail($"O processo de teste não abriu os eventos. ExitCode={parent.ExitCode}; stderr={parent.StandardError.ReadToEnd()}");
        }
        var handleAcquired = false;

        var timedOut = await new WindowsUpdateProcessHost().WaitForParentExitAsync(
            parent.Id, TimeSpan.FromMilliseconds(50), () => { handleAcquired = true; }, CancellationToken.None);

        Assert.False(timedOut.Exited);
        Assert.True(timedOut.TimedOut);
        Assert.True(handleAcquired);
        Assert.False(parent.HasExited, "O timeout do helper não pode terminar a aplicação pai.");

        handleAcquired = false;
        var result = await new WindowsUpdateProcessHost().WaitForParentExitAsync(
            parent.Id, TimeSpan.FromSeconds(15), () => { handleAcquired = true; release.Set(); }, CancellationToken.None);

        Assert.True(handleAcquired);
        Assert.True(result.Exited);
        Assert.Equal(Path.GetFullPath(parent.StartInfo.FileName!), Path.GetFullPath(result.ExecutablePath!));
        Assert.True(parent.HasExited);
    }

    [Fact]
    public async Task WaitForParentExitAsync_TimeoutReportsAbortWithoutTerminatingParent()
    {
        var releaseName = EventName();
        var childReadyName = EventName();
        using var release = new EventWaitHandle(false, EventResetMode.ManualReset, releaseName);
        using var childReady = new EventWaitHandle(false, EventResetMode.ManualReset, childReadyName);
        using var parent = Process.Start(PowerShell(
            $"$e=[System.Threading.EventWaitHandle]::OpenExisting('{releaseName}'); $s=[System.Threading.EventWaitHandle]::OpenExisting('{childReadyName}'); $s.Set(); [void]$e.WaitOne(15000); $e.Dispose(); $s.Dispose()"))!;
        if (!childReady.WaitOne(TimeSpan.FromSeconds(10)))
        {
            if (!parent.HasExited) parent.Kill(entireProcessTree: false);
            parent.WaitForExit();
            Assert.Fail($"O processo de teste não abriu os eventos. ExitCode={parent.ExitCode}; stderr={parent.StandardError.ReadToEnd()}");
        }

        var result = await new WindowsUpdateProcessHost().WaitForParentExitAsync(
            parent.Id, TimeSpan.FromMilliseconds(200), () => { }, CancellationToken.None);

        Assert.False(result.Exited);
        Assert.True(result.TimedOut);
        Assert.False(parent.HasExited);
        release.Set();
        Assert.True(parent.WaitForExit(5000));
    }

    [Fact]
    public async Task UpdateInstallerHelper_UsesRealEventAndWaitsForNaturalParentExitBeforeRejectingWrongImage()
    {
        var readyName = $"Local\\PocketVault.Update.Ready.{Guid.NewGuid():N}";
        var childReadyName = EventName();
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, readyName);
        using var childReady = new EventWaitHandle(false, EventResetMode.ManualReset, childReadyName);
        using var parent = Process.Start(PowerShell(
            $"$e=[System.Threading.EventWaitHandle]::OpenExisting('{readyName}'); $s=[System.Threading.EventWaitHandle]::OpenExisting('{childReadyName}'); $s.Set(); [void]$e.WaitOne(15000); $e.Dispose(); $s.Dispose()"))!;
        if (!childReady.WaitOne(TimeSpan.FromSeconds(10)))
        {
            if (!parent.HasExited) parent.Kill(entireProcessTree: false);
            parent.WaitForExit();
            Assert.Fail($"O processo de teste não abriu os eventos. ExitCode={parent.ExitCode}; stderr={parent.StandardError.ReadToEnd()}");
        }

        var helper = new UpdateInstallerHelper(new UpdateSigningKeyRing([]), new WindowsUpdateProcessHost());
        var version = "1.2.3+test-" + Guid.NewGuid().ToString("N");
        var result = await helper.RunAsync(
            ["--apply-update", version, parent.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), readyName],
            CancellationToken.None);

        Assert.False(result.Installed);
        Assert.True(parent.HasExited);
    }

    private static string EventName() => $"Local\\PocketVault.Test.Update.{Guid.NewGuid():N}";

    private static ProcessStartInfo PowerShell(string command)
    {
        var executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(command);
        return start;
    }
}
