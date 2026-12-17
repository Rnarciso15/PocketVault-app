// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography.X509Certificates;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;
using PocketVault.E2EFixtures.Manifest;
using PocketVault.E2EFixtures.Signing;
using PocketVault.E2EFixtures.Verification;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.E2EFixtures.Generation;

public sealed record E2EFixturePackageGenerationResult(Guid FixtureId, Guid VaultId, string PackageDirectory,
    string BackupPath, string ManifestPath, string SignaturePath, string PublicCertificatePath, Manifest.E2EFixtureManifest Manifest);

public sealed class E2EFixtureGenerationException : Exception
{
    public E2EFixtureGenerationException() : base("Não foi possível gerar o fixture sintético E2E.") { }
}

public static class E2EFixturePackageGenerator
{
    private const string SyntheticUsername = "e2e-user@pocketvault.test";
    private const string SyntheticLoginPassword = "PocketVault-synthetic-login-password-only";
    private const string SyntheticUrl = "https://login.pocketvault.test/";

    public static Task<E2EFixturePackageGenerationResult> GenerateAsync(string outputDirectory, X509Certificate2 signerCertificate,
        Func<CancellationToken, ValueTask<byte[]>> masterPasswordProvider, CancellationToken cancellationToken = default)
        => GenerateCoreAsync(outputDirectory, signerCertificate, masterPasswordProvider, requireDedicatedSigner: true, cancellationToken);

    internal static Task<E2EFixturePackageGenerationResult> GenerateForTestingAsync(string outputDirectory, X509Certificate2 signerCertificate,
        Func<CancellationToken, ValueTask<byte[]>> masterPasswordProvider, CancellationToken cancellationToken = default)
        => GenerateCoreAsync(outputDirectory, signerCertificate, masterPasswordProvider, requireDedicatedSigner: false, cancellationToken);

    private static async Task<E2EFixturePackageGenerationResult> GenerateCoreAsync(string outputDirectory, X509Certificate2 signerCertificate,
        Func<CancellationToken, ValueTask<byte[]>> masterPasswordProvider, bool requireDedicatedSigner, CancellationToken cancellationToken)
    {
        string? workDirectory = null;
        string? stagingDirectory = null;
        byte[]? masterPassword = null;
        try
        {
            ArgumentNullException.ThrowIfNull(signerCertificate);
            ArgumentNullException.ThrowIfNull(masterPasswordProvider);
            var target = ValidateOutputPath(outputDirectory);
            using var signingKey = signerCertificate.GetRSAPrivateKey();
            if (!signerCertificate.HasPrivateKey || signingKey is not { KeySize: >= 3072 }
                || signerCertificate.Extensions.OfType<X509KeyUsageExtension>().SingleOrDefault() is not { KeyUsages: var usages }
                || !usages.HasFlag(X509KeyUsageFlags.DigitalSignature)
                || (requireDedicatedSigner && !E2EFixtureCmsSigner.IsDedicatedNonExportableSigner(signerCertificate))
                || signerCertificate.NotBefore.ToUniversalTime() > DateTimeOffset.UtcNow
                || signerCertificate.NotAfter.ToUniversalTime() <= DateTimeOffset.UtcNow)
                throw new E2EFixtureGenerationException();

            cancellationToken.ThrowIfCancellationRequested();
            masterPassword = await masterPasswordProvider(cancellationToken).ConfigureAwait(false);
            if (masterPassword.Length is < 12 or > 1024) throw new E2EFixtureGenerationException();
            cancellationToken.ThrowIfCancellationRequested();

            workDirectory = CreatePrivateWorkDirectory();
            var databaseDirectory = Path.Combine(workDirectory, "vault");
            var databasePath = Path.Combine(databaseDirectory, "vault.db");
            Directory.CreateDirectory(databaseDirectory);
            var repository = new SqliteVaultRepository(databasePath);
            var vault = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await vault.CreateAsync(masterPassword, cancellationToken).ConfigureAwait(false);
            using (var access = await vault.OpenAsync(masterPassword, cancellationToken).ConfigureAwait(false))
            {
                await vault.CreateEntryAsync(access, new LoginEntry(Guid.Empty, "PocketVault E2E synthetic login", SyntheticUsername,
                    SyntheticLoginPassword, SyntheticUrl, "Synthetic fixture for isolated E2E validation.", "Test",
                    ["e2e", "synthetic"], false, 0), cancellationToken).ConfigureAwait(false);
            }

            var header = await repository.ReadHeaderAsync(cancellationToken).ConfigureAwait(false);
            var backupDirectory = Path.Combine(workDirectory, "backups");
            var backup = await new SqliteBackupService(databasePath, backupDirectory).CreateAsync(cancellationToken).ConfigureAwait(false);
            var fixtureId = CreateRandomGuid();
            var backupPath = Path.Combine(backupDirectory, backup.FileName);
            var recordHash = await ComputeEncryptedRecordHashAsync(backupPath, cancellationToken).ConfigureAwait(false);
            var backupHash = await HashFileAsync(backupPath, E2EFixturePackageVerifier.MaximumBackupBytes, cancellationToken).ConfigureAwait(false);
            var manifest = new E2EFixtureManifest(E2EFixtureManifestCodec.CurrentManifestVersion, fixtureId,
                E2EFixtureManifestCodec.GeneratorSource, true, DateTimeOffset.UtcNow, E2EFixtureManifestCodec.SqliteSnapshotKind,
                "fixture.pvbak", backupHash, header.VaultId, header.FormatVersion, header.SchemaVersion,
                Convert.ToHexString(SHA256.HashData(header.WrappedVaultKey)).ToLowerInvariant(), recordHash);
            var manifestBytes = E2EFixtureManifestCodec.SerializeCanonical(manifest);
            var signature = E2EFixtureCmsSigner.SignManifest(manifest, signerCertificate);
            var publicCertificate = signerCertificate.Export(X509ContentType.Cert);

            stagingDirectory = Path.Combine(Path.GetDirectoryName(target)!, $".pvfixture-{CreateRandomGuid():N}.tmp");
            Directory.CreateDirectory(stagingDirectory);
            if ((File.GetAttributes(stagingDirectory) & FileAttributes.ReparsePoint) != 0) throw new E2EFixtureGenerationException();
            await CopyNewFileAsync(backupPath, Path.Combine(stagingDirectory, "fixture.pvbak"), cancellationToken).ConfigureAwait(false);
            WriteNew(Path.Combine(stagingDirectory, "manifest.json"), manifestBytes);
            WriteNew(Path.Combine(stagingDirectory, "manifest.p7s"), signature);
            WriteNew(Path.Combine(stagingDirectory, "fixture-public.cer"), publicCertificate);
            var verificationRequest = new E2EFixtureVerificationRequest(Path.Combine(stagingDirectory, "manifest.json"),
                Path.Combine(stagingDirectory, "manifest.p7s"), Path.Combine(stagingDirectory, "fixture-public.cer"),
                Path.Combine(stagingDirectory, "fixture.pvbak"), fixtureId, header.VaultId,
                E2EFixtureCmsSigner.GetCertificateSha256(signerCertificate));
            await using (var verified = await E2EFixturePackageVerifier.VerifyAsync(verificationRequest, cancellationToken).ConfigureAwait(false))
            {
                if (verified.EntryCount != 1 || verified.NoteCount != 0) throw new E2EFixtureGenerationException();
            }
            cancellationToken.ThrowIfCancellationRequested();
            _ = ValidateOutputPath(target);
            if (Directory.Exists(target) || File.Exists(target)) throw new E2EFixtureGenerationException();
            Directory.Move(stagingDirectory, target);
            stagingDirectory = null;
            return new E2EFixturePackageGenerationResult(fixtureId, header.VaultId, target,
                Path.Combine(target, "fixture.pvbak"), Path.Combine(target, "manifest.json"),
                Path.Combine(target, "manifest.p7s"), Path.Combine(target, "fixture-public.cer"), manifest);
        }
        catch (E2EFixtureGenerationException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            throw new E2EFixtureGenerationException();
        }
        finally
        {
            if (masterPassword is not null) CryptographicOperations.ZeroMemory(masterPassword);
            if (workDirectory is not null) TryDeleteDirectory(workDirectory);
            if (stagingDirectory is not null) TryDeleteDirectory(stagingDirectory);
        }
    }

    private static string ValidateOutputPath(string outputDirectory)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory)) throw new E2EFixtureGenerationException();
        var target = Path.GetFullPath(outputDirectory);
        var parent = Path.GetDirectoryName(target);
        if (parent is null || !Directory.Exists(parent) || Directory.Exists(target) || File.Exists(target)) throw new E2EFixtureGenerationException();
        for (var current = new DirectoryInfo(parent); current is not null; current = current.Parent)
        {
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) throw new E2EFixtureGenerationException();
            if (File.Exists(Path.Combine(current.FullName, ".git")) || Directory.Exists(Path.Combine(current.FullName, ".git")))
                throw new E2EFixtureGenerationException();
        }
        return target;
    }

    private static string CreatePrivateWorkDirectory()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".e2e-fixture-generation"));
        Directory.CreateDirectory(root);
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new E2EFixtureGenerationException();
        var directory = Path.Combine(root, CreateRandomGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static Guid CreateRandomGuid()
    {
        var bytes = RandomNumberGenerator.GetBytes(16);
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static async Task CopyNewFileAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (source.Length is <= 0 or > E2EFixturePackageVerifier.MaximumBackupBytes) throw new E2EFixtureGenerationException();
        await using var destination = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.WriteThrough | FileOptions.SequentialScan);
        var buffer = new byte[64 * 1024];
        long copied = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            copied = checked(copied + read);
            if (copied > E2EFixturePackageVerifier.MaximumBackupBytes) throw new E2EFixtureGenerationException();
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
        if (copied != source.Length) throw new E2EFixtureGenerationException();
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        destination.Flush(flushToDisk: true);
    }

    private static async Task<string> HashFileAsync(string path, long limit, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length <= 0 || stream.Length > limit) throw new E2EFixtureGenerationException();
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task<string> ComputeEncryptedRecordHashAsync(string backupPath, CancellationToken cancellationToken)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = backupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT entry_id, revision, envelope FROM entries ORDER BY entry_id;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var revisionBytes = new byte[sizeof(long)];
        var lengthBytes = new byte[sizeof(uint)];
        var count = 0;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (++count > 10_000) throw new E2EFixtureGenerationException();
            var id = (byte[])reader[0];
            var revision = reader.GetInt64(1);
            var envelope = (byte[])reader[2];
            if (id.Length != 16 || revision < 1 || envelope.Length == 0 || envelope.Length > 1024 * 1024 + 128)
                throw new E2EFixtureGenerationException();
            hash.AppendData([1]);
            hash.AppendData(id);
            BinaryPrimitives.WriteInt64LittleEndian(revisionBytes, revision);
            hash.AppendData(revisionBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(lengthBytes, checked((uint)envelope.Length));
            hash.AppendData(lengthBytes);
            hash.AppendData(envelope);
        }
        if (count != 1) throw new E2EFixtureGenerationException();
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
