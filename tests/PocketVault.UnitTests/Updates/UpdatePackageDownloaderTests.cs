// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using PocketVault.Application.Updates;
using PocketVault.Core.Persistence;
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class UpdatePackageDownloaderTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public UpdatePackageDownloaderTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task DownloadAndVerifyAsync_WritesVerifiedPackageAndReportsProgressUnderAppData()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var package = Enumerable.Range(0, 32_768).Select(index => (byte)(index % 251)).ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        var signed = UpdateTestFixture.CreateSignedManifest(key, version: UniqueVersion(), packageLength: package.Length, sha256: digest);
        var release = Reader(key).Read(signed.Manifest, signed.Signature);
        var progress = new InlineProgress<UpdateDownloadProgress>();
        using var client = Client(async (request, _) =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (url == UpdateTestFixture.ManifestUrl) return Bytes(signed.Manifest);
            if (url == UpdateTestFixture.SignatureUrl) return Bytes(signed.Signature);
            if (url == release.PackageUri.AbsoluteUri) return Bytes(package);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var downloader = new UpdatePackageDownloader(Feed(client, key), Reader(key));

        var result = await downloader.DownloadAndVerifyAsync(release, progress, CancellationToken.None);

        Assert.StartsWith(AppDataVaultPaths.Root, result.InstallerPath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(package, await File.ReadAllBytesAsync(result.InstallerPath));
        Assert.Equal(signed.Manifest, await File.ReadAllBytesAsync(result.ManifestPath));
        Assert.Equal(signed.Signature, await File.ReadAllBytesAsync(result.SignaturePath));
        Assert.NotEmpty(progress.Values);
        Assert.Equal(package.Length, progress.Values[^1].BytesReceived);
        Assert.Equal(package.Length, progress.Values[^1].TotalBytes);
        DeleteUpdateDirectory(release.Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadAndVerifyAsync_RejectsWrongHashOrTruncatedPayloadAndCleansPartial(bool truncate)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var package = Enumerable.Range(0, 8192).Select(index => (byte)(index % 239)).ToArray();
        var expectedLength = truncate ? package.Length + 5 : package.Length;
        var digest = truncate ? Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant() : new string('0', 64);
        var version = UniqueVersion();
        var signed = UpdateTestFixture.CreateSignedManifest(key, version, packageLength: expectedLength, sha256: digest);
        var release = Reader(key).Read(signed.Manifest, signed.Signature);
        using var client = Client((request, _) => Task.FromResult(request.RequestUri!.AbsoluteUri switch
        {
            UpdateTestFixture.ManifestUrl => Bytes(signed.Manifest),
            UpdateTestFixture.SignatureUrl => Bytes(signed.Signature),
            _ => Bytes(package)
        }));
        var directory = AppDataVaultPaths.ResolveUnderRoot("updates", release.Version);

        await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() =>
            new UpdatePackageDownloader(Feed(client, key), Reader(key)).DownloadAndVerifyAsync(release, new InlineProgress<UpdateDownloadProgress>(), CancellationToken.None));

        Assert.False(File.Exists(Path.Combine(directory, "PocketVaultSetup.exe")));
        Assert.False(File.Exists(Path.Combine(directory, "PocketVaultSetup.exe.partial")));
        DeleteUpdateDirectory(release.Version);
    }

    [Fact]
    public async Task DownloadAndVerifyAsync_RejectsManifestChangedAfterUserSelectedVersion()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var selected = UpdateTestFixture.CreateSignedManifest(key, version: "1.2.3");
        var changed = UpdateTestFixture.CreateSignedManifest(key, version: "1.2.4");
        var release = Reader(key).Read(selected.Manifest, selected.Signature);
        using var client = Client((request, _) => Task.FromResult(request.RequestUri!.AbsoluteUri == UpdateTestFixture.ManifestUrl
            ? Bytes(changed.Manifest) : Bytes(changed.Signature)));

        await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() =>
            new UpdatePackageDownloader(Feed(client, key), Reader(key)).DownloadAndVerifyAsync(release, new InlineProgress<UpdateDownloadProgress>(), CancellationToken.None));
    }

    [Fact]
    public async Task DownloadAndVerifyAsync_PropagatesCallerCancellation()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signed = UpdateTestFixture.CreateSignedManifest(key);
        var release = Reader(key).Read(signed.Manifest, signed.Signature);
        using var client = Client(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var cancellation = new CancellationTokenSource(30);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new UpdatePackageDownloader(Feed(client, key), Reader(key)).DownloadAndVerifyAsync(release, new InlineProgress<UpdateDownloadProgress>(), cancellation.Token));
    }

    [Fact]
    public async Task DownloadAndVerifyAsync_RejectsReparsePointBeforeWritingOutsideAppData()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var version = UniqueVersion();
        var signed = UpdateTestFixture.CreateSignedManifest(key, version);
        var release = Reader(key).Read(signed.Manifest, signed.Signature);
        var updatesDirectory = AppDataVaultPaths.ResolveUnderRoot("updates");
        Directory.CreateDirectory(updatesDirectory);
        var linkPath = AppDataVaultPaths.ResolveUnderRoot("updates", version);
        var targetPath = Path.Combine(Path.GetTempPath(), $"PocketVault-update-reparse-{Guid.NewGuid():N}");
        Directory.CreateDirectory(targetPath);
        try
        {
            try { Directory.CreateSymbolicLink(linkPath, targetPath); }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
            {
                _output.WriteLine("SKIP INTERNO: o runner não permite criar o symlink necessário; o percurso através de reparse point não foi exercitado.");
                return;
            }

            using var client = Client((request, _) => Task.FromResult(request.RequestUri!.AbsoluteUri switch
            {
                UpdateTestFixture.ManifestUrl => Bytes(signed.Manifest),
                UpdateTestFixture.SignatureUrl => Bytes(signed.Signature),
                _ => Bytes(new byte[1024])
            }));

            await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() =>
                new UpdatePackageDownloader(Feed(client, key), Reader(key)).DownloadAndVerifyAsync(
                    release, new InlineProgress<UpdateDownloadProgress>(), CancellationToken.None));
            Assert.Empty(Directory.GetFileSystemEntries(targetPath));
        }
        finally
        {
            if (Directory.Exists(linkPath) || File.Exists(linkPath)) Directory.Delete(linkPath, recursive: false);
            if (Directory.Exists(targetPath)) TestDirectory.Delete(targetPath);
        }
    }

    private static SignedUpdateManifestReader Reader(ECDsa key) => new(new UpdateSigningKeyRing(
        [new UpdateSigningPublicKey(UpdateTestFixture.KeyId, key.ExportSubjectPublicKeyInfo())]));

    private static HttpUpdateFeed Feed(HttpClient client, ECDsa key) => new(client, Reader(key));

    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new DelegateHandler(send));

    private static HttpResponseMessage Bytes(byte[] content) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };

    private static string UniqueVersion() => "1.2.3+test-" + Guid.NewGuid().ToString("N");

    private static void DeleteUpdateDirectory(string version)
    {
        var directory = AppDataVaultPaths.ResolveUnderRoot("updates", version);
        if (Directory.Exists(directory)) TestDirectory.Delete(directory);
    }

    private sealed class InlineProgress<T> : IProgress<T>
    {
        public List<T> Values { get; } = [];
        public void Report(T value) => Values.Add(value);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
