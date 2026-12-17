// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PocketVault.Web.Infrastructure.Auth;

/// <summary>Rejeição do gate com um código estável e não sensível (sem caminhos, hashes nem nomes).</summary>
public sealed class ProductionMigrationBackupGateException(string reasonCode)
    : InvalidOperationException("The Production migration backup proof was rejected: " + reasonCode + ".")
{
    public string ReasonCode { get; } = reasonCode;
}

/// <summary>
/// Exige, antes de uma migração sobre uma base existente, a prova recente de que o último bundle de backup foi restaurado e
/// validado (<c>PocketVault.WebBackup restore-check</c> escreve <c>&lt;bundle&gt;.restore-proof.json</c>, versão 2). A prova liga-se
/// aos bytes do bundle (SHA-256), à idade do manifesto e da exportação SQL, e à impressão digital da base alvo (histórico de
/// migrations). Só lê ficheiros e a base alvo: não executa backup, restauro nem migração.
/// É um interlock processual contra o erro do operador, não um controlo contra um operador hostil (quem controla o disco e a
/// base pode forjar a prova).
/// </summary>
public static class ProductionMigrationBackupGate
{
    public static readonly TimeSpan MaximumAge = TimeSpan.FromHours(24);
    private const string InvalidProof = "proof-invalid";
    private const int MaximumProofBytes = 16 * 1024;
    private static readonly Regex BundleName = new(@"^web-backup-(\d{8}T\d{9}Z)\.pvb\.age$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    public static void Validate(string? proofPath, DateTimeOffset now, string? targetFingerprint)
    {
        if (string.IsNullOrWhiteSpace(proofPath)) throw new ProductionMigrationBackupGateException("proof-missing");
        if (!Path.IsPathFullyQualified(proofPath) || !proofPath.EndsWith(".pvb.age.restore-proof.json", StringComparison.Ordinal))
            throw new ProductionMigrationBackupGateException("unsafe-path");
        FileInfo proofFile;
        try { proofFile = new FileInfo(Path.GetFullPath(proofPath)); }
        catch (Exception) { throw new ProductionMigrationBackupGateException("unsafe-path"); }
        RejectUnsafe(proofFile, "proof-missing");

        RestoreProof proof;
        try
        {
            if (proofFile.Length is <= 0 or > MaximumProofBytes) throw new ProductionMigrationBackupGateException(InvalidProof);
            proof = JsonSerializer.Deserialize<RestoreProof>(File.ReadAllBytes(proofFile.FullName), JsonOptions)
                ?? throw new ProductionMigrationBackupGateException(InvalidProof);
        }
        catch (ProductionMigrationBackupGateException) { throw; }
        catch (Exception) { throw new ProductionMigrationBackupGateException(InvalidProof); }

        if (proof.ProofVersion != 2 || !proof.RecoveryValidated || proof.BundleBytes <= 0 || !IsHash(proof.BundleSha256)
            || !IsHash(proof.DatabaseFingerprint) || proof.BundleFileName is null)
            throw new ProductionMigrationBackupGateException(InvalidProof);
        var name = BundleName.Match(proof.BundleFileName);
        if (!name.Success || !string.Equals(proof.BundleFileName + ".restore-proof.json", proofFile.Name, StringComparison.Ordinal))
            throw new ProductionMigrationBackupGateException("unsafe-path");
        var parse = System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal;
        if (!DateTimeOffset.TryParseExact(name.Groups[1].Value, "yyyyMMdd'T'HHmmssfff'Z'", System.Globalization.CultureInfo.InvariantCulture, parse, out var packaged)
            || !DateTimeOffset.TryParse(proof.VerifiedUtc, System.Globalization.CultureInfo.InvariantCulture, parse, out var verified)
            || !DateTimeOffset.TryParse(proof.ManifestCreatedUtc, System.Globalization.CultureInfo.InvariantCulture, parse, out var manifestCreated)
            || !DateTimeOffset.TryParse(proof.SqlExportSourceUtc, System.Globalization.CultureInfo.InvariantCulture, parse, out var exportedAt))
            throw new ProductionMigrationBackupGateException(InvalidProof);

        // Idade imposta sobre a verificação, o pacote, o manifesto e a própria exportação SQL; a ordem tem de ser coerente.
        var oldest = now - MaximumAge;
        if (verified > now.AddMinutes(5) || verified < oldest || packaged < oldest || manifestCreated < oldest || exportedAt < oldest)
            throw new ProductionMigrationBackupGateException("proof-stale");
        if (exportedAt > manifestCreated.AddMinutes(5) || manifestCreated > packaged.AddMinutes(5) || packaged > verified)
            throw new ProductionMigrationBackupGateException(InvalidProof);

        var bundle = new FileInfo(Path.Combine(proofFile.DirectoryName!, proof.BundleFileName));
        RejectUnsafe(bundle, "bundle-mismatch");
        if (bundle.Length != proof.BundleBytes) throw new ProductionMigrationBackupGateException("bundle-mismatch");
        byte[] actual;
        try
        {
            using var stream = new FileStream(bundle.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            actual = SHA256.HashData(stream);
        }
        catch (Exception) { throw new ProductionMigrationBackupGateException("bundle-mismatch"); }
        if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(proof.BundleSha256!), actual))
            throw new ProductionMigrationBackupGateException("bundle-mismatch");

        if (!IsHash(targetFingerprint) || !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(proof.DatabaseFingerprint!), Convert.FromHexString(targetFingerprint!)))
            throw new ProductionMigrationBackupGateException("database-mismatch");
    }

    private static void RejectUnsafe(FileInfo file, string missingCode)
    {
        if (!file.Exists) throw new ProductionMigrationBackupGateException(missingCode);
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0) throw new ProductionMigrationBackupGateException("unsafe-path");
        for (var directory = file.Directory; directory is not null; directory = directory.Parent)
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) throw new ProductionMigrationBackupGateException("unsafe-path");
    }

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private sealed record RestoreProof(int ProofVersion, string? BundleFileName, string? BundleSha256, long BundleBytes,
        string? VerifiedUtc, bool RecoveryValidated, string? ManifestCreatedUtc, string? SqlExportSourceUtc, string? DatabaseFingerprint);
}
