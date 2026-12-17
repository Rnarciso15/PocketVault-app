// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;

namespace PocketVault.WebBackup.Recovery;

/// <summary>Dados da verificação que entram na prova: idade do manifesto e da exportação SQL e impressão digital da base restaurada.</summary>
public sealed record RestoreProofEvidence(DateTimeOffset ManifestCreatedUtc, DateTimeOffset SqlExportSourceUtc, string DatabaseFingerprint);

/// <summary>
/// Escreve, ao lado do bundle, a prova mínima de que ESTE bundle foi restaurado e validado (<c>restore-check</c> com sucesso).
/// A migração Production lê-a (ProductionMigrationBackupGate, versão 2); não contém segredos nem nomes de servidores ou bases.
/// </summary>
public static class RestoreProofWriter
{
    public const string FileSuffix = ".restore-proof.json";

    public static async Task<string> HashBundleAsync(string bundlePath, CancellationToken cancellationToken)
    {
        var bundle = new FileInfo(bundlePath);
        if (!bundle.Exists || (bundle.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The backup bundle is unavailable or unsafe.");
        await using var stream = new FileStream(bundle.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    /// <param name="hashBeforeVerification">SHA-256 do bundle calculado ANTES da verificação; se o bundle mudou durante ela, não há prova.</param>
    public static async Task<string> WriteAsync(string bundlePath, DateTimeOffset verifiedUtc, RestoreProofEvidence evidence,
        string hashBeforeVerification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var hash = await HashBundleAsync(bundlePath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(hash, hashBeforeVerification, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The backup bundle changed while it was being verified; no proof was written.");
        var bundle = new FileInfo(bundlePath);
        var proof = new
        {
            proofVersion = 2,
            bundleFileName = bundle.Name,
            bundleSha256 = hash,
            bundleBytes = bundle.Length,
            verifiedUtc = verifiedUtc.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            recoveryValidated = true,
            manifestCreatedUtc = evidence.ManifestCreatedUtc.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            sqlExportSourceUtc = evidence.SqlExportSourceUtc.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            databaseFingerprint = evidence.DatabaseFingerprint
        };
        var destination = bundle.FullName + FileSuffix;
        var temporary = destination + ".part";
        await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(proof), cancellationToken).ConfigureAwait(false);
        File.Move(temporary, destination, overwrite: true);
        return destination;
    }
}
