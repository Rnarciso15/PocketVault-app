// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http;
using System.Security.Cryptography;
using PocketVault.Application.Updates;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Updates;

public sealed class UpdatePackageDownloader
    (HttpUpdateFeed feed, SignedUpdateManifestReader manifestReader, TimeSpan? timeout = null) : IUpdatePackageDownloader
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(15);
    private readonly HttpUpdateFeed _feed = feed ?? throw new ArgumentNullException(nameof(feed));
    private readonly SignedUpdateManifestReader _manifestReader = manifestReader ?? throw new ArgumentNullException(nameof(manifestReader));
    private readonly TimeSpan _timeout = ValidateTimeout(timeout ?? DefaultTimeout);

    public async Task<DownloadedUpdatePackage> DownloadAndVerifyAsync(
        UpdateRelease release,
        IProgress<UpdateDownloadProgress> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(progress);
        if (!IsSafeRelease(release)) throw new UpdateFeedUnavailableException();

        string? installerPath = null;
        string? manifestPath = null;
        string? signaturePath = null;
        string? installerPartialPath = null;
        string? manifestPartialPath = null;
        string? signaturePartialPath = null;
        try
        {
            using var timeout = new CancellationTokenSource(_timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            var metadata = await _feed.ReadSignedMetadataAsync(linked.Token).ConfigureAwait(false);
            var currentRelease = _manifestReader.Read(metadata.Manifest, metadata.Signature);
            if (!SameRelease(release, currentRelease)) throw new InvalidDataException("A versão selecionada já não corresponde ao feed.");

            _ = UpdatePathGuard.EnsureVersionDirectory(release.Version, create: true);
            installerPath = AppDataVaultPaths.ResolveUnderRoot("updates", release.Version, "PocketVaultSetup.exe");
            manifestPath = AppDataVaultPaths.ResolveUnderRoot("updates", release.Version, "PocketVaultUpdate.json");
            signaturePath = AppDataVaultPaths.ResolveUnderRoot("updates", release.Version, "PocketVaultUpdate.json.sig");
            installerPartialPath = installerPath + ".partial";
            manifestPartialPath = manifestPath + ".partial";
            signaturePartialPath = signaturePath + ".partial";
            foreach (var path in new[] { installerPath, manifestPath, signaturePath, installerPartialPath, manifestPartialPath, signaturePartialPath })
                UpdatePathGuard.EnsureRegularFile(path);
            foreach (var path in new[] { installerPath, manifestPath, signaturePath, installerPartialPath, manifestPartialPath, signaturePartialPath })
                if (File.Exists(path)) File.Delete(path);
            progress.Report(new UpdateDownloadProgress(0, release.PackageLength));

            using var response = await _feed.SendPackageRequestAsync(release.PackageUri, linked.Token).ConfigureAwait(false);
            var declaredLength = response.Content.Headers.ContentLength;
            if (declaredLength is long contentLength && contentLength != release.PackageLength)
                throw new InvalidDataException("O tamanho do pacote não corresponde ao manifesto.");
            if (declaredLength is long tooLarge && tooLarge > SignedUpdateManifestReader.MaximumPackageBytes)
                throw new InvalidDataException("O pacote excede o limite configurado.");

            var digest = await DownloadToPartialAsync(response, installerPartialPath, release, progress, linked.Token)
                .ConfigureAwait(false);
            var expectedDigest = Convert.FromHexString(release.Sha256);
            if (!CryptographicOperations.FixedTimeEquals(digest, expectedDigest))
                throw new InvalidDataException("O hash do pacote não corresponde ao manifesto.");

            await WriteNewFileAsync(manifestPartialPath, metadata.Manifest, linked.Token).ConfigureAwait(false);
            await WriteNewFileAsync(signaturePartialPath, metadata.Signature, linked.Token).ConfigureAwait(false);
            File.Move(manifestPartialPath, manifestPath);
            File.Move(signaturePartialPath, signaturePath);
            File.Move(installerPartialPath, installerPath);

            return new DownloadedUpdatePackage(installerPath, manifestPath, signaturePath);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Cleanup(release.Version, installerPartialPath, manifestPartialPath, signaturePartialPath);
            throw;
        }
        catch (Exception)
        {
            Cleanup(release.Version, installerPartialPath, manifestPartialPath, signaturePartialPath);
            Cleanup(release.Version, installerPath, manifestPath, signaturePath);
            throw new UpdateFeedUnavailableException();
        }
    }

    private static async Task<byte[]> DownloadToPartialAsync(
        HttpResponseMessage response,
        string partialPath,
        UpdateRelease release,
        IProgress<UpdateDownloadProgress> progress,
        CancellationToken cancellationToken)
    {
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = new FileStream(partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            80 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[80 * 1024];
        long received = 0;
        while (true)
        {
            var count = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (count == 0) break;
            received += count;
            if (received > release.PackageLength || received > SignedUpdateManifestReader.MaximumPackageBytes)
                throw new InvalidDataException("O pacote excede o tamanho assinado.");
            hash.AppendData(buffer.AsSpan(0, count));
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            progress.Report(new UpdateDownloadProgress(received, release.PackageLength));
        }
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        if (received != release.PackageLength) throw new InvalidDataException("A transferência do pacote foi truncada.");
        return hash.GetHashAndReset();
    }

    private static async Task WriteNewFileAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        UpdatePathGuard.EnsureRegularFile(path);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await output.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool SameRelease(UpdateRelease selected, UpdateRelease current) =>
        string.Equals(selected.Version, current.Version, StringComparison.Ordinal)
        && string.Equals(selected.Channel, current.Channel, StringComparison.Ordinal)
        && string.Equals(selected.Architecture, current.Architecture, StringComparison.Ordinal)
        && Uri.Compare(selected.PackageUri, current.PackageUri, UriComponents.AbsoluteUri, UriFormat.UriEscaped, StringComparison.Ordinal) == 0
        && selected.PackageLength == current.PackageLength
        && string.Equals(selected.Sha256, current.Sha256, StringComparison.Ordinal)
        && string.Equals(selected.ReleaseNotes, current.ReleaseNotes, StringComparison.Ordinal);

    private static bool IsSafeRelease(UpdateRelease release) =>
        SemanticVersion.TryParse(release.Version, out var version) && !version.IsPrerelease
        && release.Channel == "stable" && release.Architecture == "win-x64"
        && release.PackageUri is not null && UpdateHttpTransport.IsApprovedUri(release.PackageUri)
        && release.PackageLength is > 0 and <= SignedUpdateManifestReader.MaximumPackageBytes
        && release.Sha256 is { Length: 64 } sha256
        && sha256.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f');

    private static void Cleanup(string version, params string?[] paths)
    {
        try { _ = UpdatePathGuard.EnsureVersionDirectory(version, create: false); }
        catch (Exception) { return; }
        foreach (var path in paths)
        {
            if (path is null) continue;
            try
            {
                UpdatePathGuard.EnsureRegularFile(path);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception) { }
        }
    }

    private static TimeSpan ValidateTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        return timeout;
    }
}
