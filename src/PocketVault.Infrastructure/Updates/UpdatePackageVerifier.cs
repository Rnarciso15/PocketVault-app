// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Updates;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Updates;

internal static class UpdatePackageVerifier
{
    public static async Task<(UpdateRelease Release, DownloadedUpdatePackage Package, FileStream InstallerLock)> VerifyAsync(
        string version,
        SignedUpdateManifestReader reader,
        CancellationToken cancellationToken)
    {
        if (!SemanticVersion.TryParse(version, out var parsed) || parsed.IsPrerelease)
            throw new InvalidDataException("A versão do pacote não é válida.");

        _ = UpdatePathGuard.EnsureVersionDirectory(version, create: false);
        var installerPath = AppDataVaultPaths.ResolveUnderRoot("updates", version, "PocketVaultSetup.exe");
        var manifestPath = AppDataVaultPaths.ResolveUnderRoot("updates", version, "PocketVaultUpdate.json");
        var signaturePath = AppDataVaultPaths.ResolveUnderRoot("updates", version, "PocketVaultUpdate.json.sig");
        foreach (var path in new[] { installerPath, manifestPath, signaturePath })
        {
            AppDataVaultPaths.EnsureUnderRoot(path);
            UpdatePathGuard.EnsureRegularFile(path);
        }

        var manifest = await ReadLimitedFileAsync(manifestPath, SignedUpdateManifestReader.MaximumManifestBytes, cancellationToken).ConfigureAwait(false);
        var signature = await ReadLimitedFileAsync(signaturePath, SignedUpdateManifestReader.MaximumSignatureBytes, cancellationToken).ConfigureAwait(false);
        var release = reader.Read(manifest, signature);
        if (!string.Equals(version, release.Version, StringComparison.Ordinal)) throw new InvalidDataException("A versão assinada não corresponde ao caminho.");

        var info = new FileInfo(installerPath);
        if (info.Length != release.PackageLength || info.Length > SignedUpdateManifestReader.MaximumPackageBytes)
            throw new InvalidDataException("O tamanho do instalador não corresponde ao manifesto.");
        var stream = new FileStream(installerPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            80 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            if (!CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(release.Sha256)))
                throw new InvalidDataException("O hash do instalador não corresponde ao manifesto.");

            return (release, new DownloadedUpdatePackage(installerPath, manifestPath, signaturePath), stream);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<byte[]> ReadLimitedFileAsync(string path, int maximumBytes, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length is < 1 || info.Length > maximumBytes) throw new InvalidDataException("Um ficheiro de atualização não é válido.");
        return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
    }

}
