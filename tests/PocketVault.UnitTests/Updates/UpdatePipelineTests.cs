// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using PocketVault.Application.Updates;
using PocketVault.Core.Persistence;
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class UpdatePipelineTests
{
    [Fact]
    public async Task SignedReleaseChecksDownloadsVerifiesAndStartsOnlyTheUpdateHelper()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var version = $"1.2.3+pipeline-{Guid.NewGuid():N}";
        var packageBytes = Enumerable.Range(0, 4096).Select(index => (byte)(index % 251)).ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(packageBytes)).ToLowerInvariant();
        var signed = UpdateTestFixture.CreateSignedManifest(key, version, packageLength: packageBytes.Length, sha256: hash);
        var ring = new UpdateSigningKeyRing([
            new UpdateSigningPublicKey(UpdateTestFixture.KeyId, key.ExportSubjectPublicKeyInfo())
        ]);
        var reader = new SignedUpdateManifestReader(ring);
        using var client = new HttpClient(new SyntheticHandler((request, _) => Task.FromResult(
            request.RequestUri!.AbsoluteUri switch
            {
                UpdateTestFixture.ManifestUrl => Bytes(signed.Manifest),
                UpdateTestFixture.SignatureUrl => Bytes(signed.Signature),
                UpdateTestFixture.PackageUrl => Bytes(packageBytes),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            }))) { Timeout = Timeout.InfiniteTimeSpan };
        var feed = new HttpUpdateFeed(client, reader);
        var updateService = new DesktopUpdateService(feed);
        var handoff = new SyntheticProcessHost();
        var exited = false;
        try
        {
            var check = await updateService.CheckAsync("1.0.0", CancellationToken.None);
            Assert.Equal(UpdateCheckState.Available, check.State);
            Assert.NotNull(check.Release);

            var downloaded = await new UpdatePackageDownloader(feed, reader).DownloadAndVerifyAsync(
                check.Release!, new InlineProgress(), CancellationToken.None);
            Assert.Equal(packageBytes, await File.ReadAllBytesAsync(downloaded.InstallerPath));

            await new UpdateInstallerHandoff(ring, handoff, () => { exited = true; return Task.CompletedTask; })
                .StartApplyAsync(downloaded, check.Release!, CancellationToken.None);

            Assert.True(handoff.Started);
            Assert.True(exited);
            var startInfo = Assert.IsType<ProcessStartInfo>(handoff.StartInfo);
            Assert.Equal(["--apply-update", version, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    startInfo.ArgumentList[3]],
                startInfo.ArgumentList);
            Assert.StartsWith("Local\\PocketVault.Update.Ready.", startInfo.ArgumentList[3]);
        }
        finally
        {
            var directory = AppDataVaultPaths.ResolveUnderRoot("updates", version);
            if (Directory.Exists(directory)) TestDirectory.Delete(directory);
        }
    }

    private static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private sealed class InlineProgress : IProgress<UpdateDownloadProgress>
    {
        public void Report(UpdateDownloadProgress value) { }
    }

    private sealed class SyntheticHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class SyntheticProcessHost : IUpdateProcessHost
    {
        public bool Started { get; private set; }
        public ProcessStartInfo? StartInfo { get; private set; }

        public Task<bool> StartHelperAndWaitReadyAsync(ProcessStartInfo startInfo, EventWaitHandle readySignal,
            TimeSpan timeout, CancellationToken cancellationToken)
        {
            Started = true;
            StartInfo = startInfo;
            return Task.FromResult(true);
        }

        public Task<ParentProcessExitResult> WaitForParentExitAsync(int processId, TimeSpan timeout,
            Action parentHandleAcquired, CancellationToken cancellationToken) =>
            Task.FromResult(new ParentProcessExitResult(true, Path.Combine(Path.GetTempPath(), "PocketVault.App.exe")));
        public Task<int> RunInstallerAsync(string installerPath, string installationDirectory, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("O teste nunca executa o instalador.");
        public bool Relaunch(string executablePath) => throw new InvalidOperationException("O teste nunca relança a aplicação.");
    }
}
