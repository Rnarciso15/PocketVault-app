// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using PocketVault.Application.Updates;
using PocketVault.Core.Persistence;
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class UpdateInstallerHandoffTests
{
    [Fact]
    public async Task StartApplyAsync_VerifiesPackageStartsHelperWithOnlyVersionAndParentPidThenExits()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost();
        var exited = false;
        try
        {
            await new UpdateInstallerHandoff(Ring(key), process, () => { exited = true; return Task.CompletedTask; })
                .StartApplyAsync(fixture.Package, fixture.Release, CancellationToken.None);

            Assert.True(process.HelperStarted);
            Assert.True(exited);
            Assert.Equal("--apply-update", process.StartInfo!.ArgumentList[0]);
            Assert.Equal(fixture.Release.Version, process.StartInfo.ArgumentList[1]);
            Assert.Equal(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), process.StartInfo.ArgumentList[2]);
            Assert.StartsWith("Local\\PocketVault.Update.Ready.", process.StartInfo.ArgumentList[3]);
            Assert.Equal(4, process.StartInfo.ArgumentList.Count);
            Assert.False(process.StartInfo.UseShellExecute);
            Assert.NotEqual(Path.GetFullPath(Environment.ProcessPath!), Path.GetFullPath(process.StartInfo.FileName));
            Assert.StartsWith(AppDataVaultPaths.ResolveUnderRoot("updates", fixture.Release.Version),
                Path.GetFullPath(process.StartInfo.FileName), StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(process.StartInfo.FileName));
            Assert.Equal(await File.ReadAllBytesAsync(Environment.ProcessPath!), await File.ReadAllBytesAsync(process.StartInfo.FileName));
        }
        finally { DeleteUpdateDirectory(fixture.Release.Version); }
    }

    [Fact]
    public async Task StartApplyAsync_InvokesExitCallbackOnCallingWpfDispatcherAfterAsyncReadiness()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost
        {
            ReadyTask = Task.Run(async () =>
            {
                await Task.Delay(25);
                return true;
            })
        };
        var callbackUsedDispatcher = false;
        try
        {
            WpfTestHost.Run(() =>
            {
                var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                var handoff = new UpdateInstallerHandoff(Ring(key), process, () =>
                {
                    callbackUsedDispatcher = dispatcher.CheckAccess();
                    return Task.CompletedTask;
                });

                WpfTestHost.Pump(handoff.StartApplyAsync(fixture.Package, fixture.Release, CancellationToken.None));
            });

            Assert.True(callbackUsedDispatcher);
        }
        finally { DeleteUpdateDirectory(fixture.Release.Version); }
    }

    [Fact]
    public async Task StartApplyAsync_RejectsArbitraryPathBeforeStartingHelper()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost();
        try
        {
            var outside = fixture.Package with { InstallerPath = Path.Combine(Path.GetTempPath(), "PocketVault-outside-update.exe") };
            await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() =>
                new UpdateInstallerHandoff(Ring(key), process, () => Task.CompletedTask)
                    .StartApplyAsync(outside, fixture.Release, CancellationToken.None));
            Assert.False(process.HelperStarted);
        }
        finally
        {
            DeleteUpdateDirectory(fixture.Release.Version);
        }
    }

    [Fact]
    public async Task StartApplyAsync_CleansStagedHelperWhenReadinessWaitThrows()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost { StartFailure = new InvalidOperationException("synthetic failure") };
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new UpdateInstallerHandoff(Ring(key), process, () => Task.CompletedTask)
                    .StartApplyAsync(fixture.Package, fixture.Release, CancellationToken.None));

            Assert.NotNull(process.StartInfo);
            Assert.False(File.Exists(process.StartInfo!.FileName));
        }
        finally { DeleteUpdateDirectory(fixture.Release.Version); }
    }

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, false)]
    [InlineData(false, 0, false)]
    public async Task Helper_RunsOnlyAfterParentExitAndRelaunchesOnlyAfterInstallerSuccess(
        bool parentExited, int setupExitCode, bool expectedRelaunch)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost { ParentExited = parentExited, SetupExitCode = setupExitCode };
        try
        {
            var result = await RunHelperAsync(new UpdateInstallerHelper(Ring(key), process),
                ["--apply-update", fixture.Release.Version, "12345", ReadyEventName()]);

            Assert.Equal(parentExited && setupExitCode == 0, result.Installed);
            Assert.Equal(parentExited, process.SetupStarted);
            Assert.Equal(expectedRelaunch, process.RelaunchedPath is not null);
            if (parentExited)
            {
                Assert.Equal(12345, process.WaitedForPid);
                Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), process.InstallationDirectory);
            }
            else
            {
                Assert.Equal(TimeSpan.FromMinutes(10), process.ParentWaitTimeout);
                Assert.False(Directory.Exists(AppDataVaultPaths.ResolveUnderRoot("updates", fixture.Release.Version)));
            }
        }
        finally { DeleteUpdateDirectory(fixture.Release.Version); }
    }

    [Fact]
    public async Task Helper_RevalidatesPackageBeforeRunningSetup()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost();
        try
        {
            var bytes = await File.ReadAllBytesAsync(fixture.Package.InstallerPath);
            bytes[0] ^= 1;
            await File.WriteAllBytesAsync(fixture.Package.InstallerPath, bytes);

            var result = await RunHelperAsync(new UpdateInstallerHelper(Ring(key), process),
                ["--apply-update", fixture.Release.Version, "12345", ReadyEventName()]);

            Assert.False(result.Installed);
            Assert.False(process.SetupStarted);
            Assert.Null(process.RelaunchedPath);
        }
        finally { DeleteUpdateDirectory(fixture.Release.Version); }
    }

    [Fact]
    public async Task Helper_DoesNotReportInstalledWhenRelaunchFails()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost { RelaunchSucceeded = false };
        try
        {
            var result = await RunHelperAsync(new UpdateInstallerHelper(Ring(key), process),
                ["--apply-update", fixture.Release.Version, "12345", ReadyEventName()]);

            Assert.False(result.Installed);
            Assert.True(process.SetupStarted);
            Assert.Null(process.RelaunchedPath);
        }
        finally { DeleteUpdateDirectory(fixture.Release.Version); }
    }

    [Fact]
    public async Task Helper_WhenParentDoesNotExit_ReturnsRetryableTimeoutWithoutRunningInstaller()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost { ParentExited = false, ParentTimedOut = true };
        try
        {
            var result = await RunHelperAsync(new UpdateInstallerHelper(Ring(key), process),
                ["--apply-update", fixture.Release.Version, "12345", ReadyEventName()]);

            Assert.False(result.Installed);
            Assert.Equal(UpdateInstallFailureReason.ParentDidNotExit, result.FailureReason);
            Assert.False(process.SetupStarted);
            Assert.Null(process.RelaunchedPath);
        }
        finally { DeleteUpdateDirectory(fixture.Release.Version); }
    }

    [Fact]
    public async Task Helper_CancellationWhileWaitingForParentFailsClosedAndCleansPackage()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fixture = await CreatePackageAsync(key);
        var process = new FakeUpdateProcessHost { CancelParentWait = true };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            var result = await RunHelperAsync(new UpdateInstallerHelper(Ring(key), process),
                ["--apply-update", fixture.Release.Version, "12345", ReadyEventName()], cancellation.Token);

            Assert.False(result.Installed);
            Assert.False(process.SetupStarted);
            Assert.Null(process.RelaunchedPath);
            Assert.False(Directory.Exists(AppDataVaultPaths.ResolveUnderRoot("updates", fixture.Release.Version)));
        }
        finally { DeleteUpdateDirectory(fixture.Release.Version); }
    }

    [Fact]
    public async Task Helper_CanApplyANewVerifiedPackageAfterATimedOutAttempt()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var timedOutFixture = await CreatePackageAsync(key);
        var timeoutProcess = new FakeUpdateProcessHost { ParentExited = false, ParentTimedOut = true };
        var recoveredFixture = await CreatePackageAsync(key);
        var recoveredProcess = new FakeUpdateProcessHost();
        try
        {
            var timedOut = await RunHelperAsync(new UpdateInstallerHelper(Ring(key), timeoutProcess),
                ["--apply-update", timedOutFixture.Release.Version, "12345", ReadyEventName()]);
            var recovered = await RunHelperAsync(new UpdateInstallerHelper(Ring(key), recoveredProcess),
                ["--apply-update", recoveredFixture.Release.Version, "12345", ReadyEventName()]);

            Assert.Equal(UpdateInstallFailureReason.ParentDidNotExit, timedOut.FailureReason);
            Assert.False(timeoutProcess.SetupStarted);
            Assert.True(recovered.Installed);
            Assert.True(recoveredProcess.SetupStarted);
            Assert.NotNull(recoveredProcess.RelaunchedPath);
        }
        finally
        {
            DeleteUpdateDirectory(timedOutFixture.Release.Version);
            DeleteUpdateDirectory(recoveredFixture.Release.Version);
        }
    }

    [Fact]
    public async Task Helper_RejectsInvalidArgumentsAndMissingParent()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var process = new FakeUpdateProcessHost();
        var helper = new UpdateInstallerHelper(Ring(key), process);

        var invalid = await helper.RunAsync(["--apply-update", "../bad", "0"], CancellationToken.None);
        Assert.False(invalid.Installed);
        Assert.False(process.SetupStarted);
    }

    private static async Task<(UpdateRelease Release, DownloadedUpdatePackage Package)> CreatePackageAsync(ECDsa key)
    {
        byte[] setup = [0x50, 0x56, 0x53, 0x45, 0x54, 0x55, 0x50, 0x01];
        var version = "1.2.3+test-" + Guid.NewGuid().ToString("N");
        var signed = UpdateTestFixture.CreateSignedManifest(key, version, packageLength: setup.Length,
            sha256: Convert.ToHexString(SHA256.HashData(setup)).ToLowerInvariant());
        var release = new SignedUpdateManifestReader(Ring(key)).Read(signed.Manifest, signed.Signature);
        var directory = AppDataVaultPaths.ResolveUnderRoot("updates", release.Version);
        Directory.CreateDirectory(directory);
        var package = new DownloadedUpdatePackage(
            Path.Combine(directory, "PocketVaultSetup.exe"),
            Path.Combine(directory, "PocketVaultUpdate.json"),
            Path.Combine(directory, "PocketVaultUpdate.json.sig"));
        await File.WriteAllBytesAsync(package.InstallerPath, setup);
        await File.WriteAllBytesAsync(package.ManifestPath, signed.Manifest);
        await File.WriteAllBytesAsync(package.SignaturePath, signed.Signature);
        return (release, package);
    }

    private static UpdateSigningKeyRing Ring(ECDsa key) => new(
        [new UpdateSigningPublicKey(UpdateTestFixture.KeyId, key.ExportSubjectPublicKeyInfo())]);

    private static string ReadyEventName() => $"Local\\PocketVault.Update.Ready.{Guid.NewGuid():N}";

    private static async Task<UpdateInstallResult> RunHelperAsync(UpdateInstallerHelper helper, string[] arguments,
        CancellationToken cancellationToken = default)
    {
        using var readySignal = new EventWaitHandle(false, EventResetMode.ManualReset, arguments[3]);
        return await helper.RunAsync(arguments, cancellationToken);
    }

    private static void DeleteUpdateDirectory(string version)
    {
        var directory = AppDataVaultPaths.ResolveUnderRoot("updates", version);
        if (Directory.Exists(directory)) TestDirectory.Delete(directory);
    }

    private sealed class FakeUpdateProcessHost : IUpdateProcessHost
    {
        public bool HelperStarted { get; private set; }
        public ProcessStartInfo? StartInfo { get; private set; }
        public bool ParentExited { get; init; } = true;
        public bool ParentTimedOut { get; init; }
        public int SetupExitCode { get; init; }
        public bool SetupStarted { get; private set; }
        public int? WaitedForPid { get; private set; }
        public TimeSpan? ParentWaitTimeout { get; private set; }
        public string? RelaunchedPath { get; private set; }
        public bool RelaunchSucceeded { get; init; } = true;
        public bool Ready { get; init; } = true;
        public Exception? StartFailure { get; init; }
        public bool CancelParentWait { get; init; }
        public Task<bool>? ReadyTask { get; init; }
        public string? InstallationDirectory { get; private set; }

        public Task<bool> StartHelperAndWaitReadyAsync(ProcessStartInfo startInfo, EventWaitHandle readySignal,
            TimeSpan timeout, CancellationToken cancellationToken)
        { HelperStarted = true; StartInfo = startInfo; if (StartFailure is not null) throw StartFailure; return ReadyTask ?? Task.FromResult(Ready); }
        public Task<ParentProcessExitResult> WaitForParentExitAsync(int processId, TimeSpan timeout,
            Action parentHandleAcquired, CancellationToken cancellationToken)
        {
            WaitedForPid = processId;
            ParentWaitTimeout = timeout;
            if (CancelParentWait) return Task.FromCanceled<ParentProcessExitResult>(cancellationToken);
            if (!ParentExited) return Task.FromResult(new ParentProcessExitResult(false, null, ParentTimedOut));
            parentHandleAcquired();
            return Task.FromResult(new ParentProcessExitResult(true, Path.Combine(Path.GetTempPath(), "PocketVault.App.exe")));
        }
        public Task<int> RunInstallerAsync(string installerPath, string installationDirectory, CancellationToken cancellationToken)
        { SetupStarted = true; InstallationDirectory = installationDirectory; return Task.FromResult(SetupExitCode); }
        public bool Relaunch(string executablePath)
        { if (RelaunchSucceeded) RelaunchedPath = executablePath; return RelaunchSucceeded; }
    }
}
