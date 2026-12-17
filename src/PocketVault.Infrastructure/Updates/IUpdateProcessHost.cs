// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;

namespace PocketVault.Infrastructure.Updates;

/// <summary>Fronteira com processos Windows usada pelo handoff de atualização.</summary>
public interface IUpdateProcessHost
{
    Task<bool> StartHelperAndWaitReadyAsync(ProcessStartInfo startInfo, EventWaitHandle readySignal,
        TimeSpan timeout, CancellationToken cancellationToken);
    Task<ParentProcessExitResult> WaitForParentExitAsync(int processId, TimeSpan timeout,
        Action parentHandleAcquired, CancellationToken cancellationToken);
    Task<int> RunInstallerAsync(string installerPath, string installationDirectory, CancellationToken cancellationToken);
    bool Relaunch(string executablePath);
}

public sealed record ParentProcessExitResult(bool Exited, string? ExecutablePath, bool TimedOut = false);
