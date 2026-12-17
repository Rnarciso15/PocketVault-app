// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Data.SqlClient;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.WebBackup.Bundles;
using PocketVault.WebBackup.Configuration;
using PocketVault.WebBackup.Cryptography;
using PocketVault.WebBackup.Recovery;
using Xunit.Sdk;

namespace PocketVault.WebBackup.Tests.Recovery;

public sealed class SqlRestoreCycleTests
{
    private const string LocalDbConnectionString = "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;Initial Catalog=master;Encrypt=false;";

    [AgeSqlFact]
    public async Task Synthetic_SQL_and_encrypted_documents_restore_as_one_validated_recovery_set()
    {
        var root = Path.Combine(Path.GetTempPath(), "pv-sql-cycle-" + Guid.NewGuid().ToString("N"));
        var staging = Path.Combine(root, "stage");
        var archive = Path.Combine(root, "archive");
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(archive);
        var sourceDatabase = "PocketVaultTest_" + Guid.NewGuid().ToString("N");
        var sourceCreated = false;
        var vaultKey = RandomNumberGenerator.GetBytes(32);
        var unlockedVaultKey = Array.Empty<byte>();
        var documentPlaintext = RandomNumberGenerator.GetBytes(32_000);
        var entryPlaintext = "synthetic encrypted vault record"u8.ToArray();
        var crypto = new AesGcmCryptoService();
        var ageExecutable = Environment.GetEnvironmentVariable("POCKETVAULT_TEST_AGE_EXECUTABLE")!;
        var keygenExecutable = Path.Combine(Path.GetDirectoryName(ageExecutable)!, "age-keygen.exe");
        var identityPath = Path.Combine(root, "identity.txt");

        try
        {
            var recipient = GenerateAgeIdentity(keygenExecutable, identityPath);
            using var signer = CreateSigningCertificate();
            using var access = CreateSyntheticVaultAccess(vaultKey);
            unlockedVaultKey = access.VaultKey.ToArray();
            var vaultId = access.Header.VaultId;
            var accountId = Guid.NewGuid();
            var documentId = Guid.NewGuid();
            var documentIdentity = VaultDocumentIdentity.ForNewContent(vaultId, documentId, DocumentPolicy.ContentSchemaVersion);
            var sourceDocumentPath = Path.Combine(staging, "source.pvdoc");
            DocumentContentHeader documentHeader;
            await using (var plaintext = new MemoryStream(documentPlaintext, writable: false))
            await using (var encryptedDocument = new FileStream(sourceDocumentPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                documentHeader = await PvDocFormat.WriteAsync(plaintext, encryptedDocument, unlockedVaultKey, documentIdentity,
                    documentPlaintext.Length, crypto, cancellationToken: CancellationToken.None);
            }

            var contentFolder = Path.Combine(staging, "documents", vaultId.ToString("N"), documentIdentity.ContentId.ToString("N"));
            Directory.CreateDirectory(contentFolder);
            var encryptedHeader = Array.Empty<byte>();
            var documentCiphertextBytes = 0L;
            var documentChunks = 0;
            await using (var encryptedDocument = new FileStream(sourceDocumentPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                await PvDocFormat.StreamEncryptedHeaderAndChunksAsync(encryptedDocument, documentHeader.TotalChunks,
                    (header, _) =>
                    {
                        encryptedHeader = header.ToArray();
                        return Task.CompletedTask;
                    },
                    async (index, chunk, token) =>
                    {
                        var path = Path.Combine(contentFolder, index.ToString("D6") + ".pvchunk");
                        await File.WriteAllBytesAsync(path, chunk.ToArray(), token);
                        documentCiphertextBytes = checked(documentCiphertextBytes + chunk.Length);
                        documentChunks++;
                    }, CancellationToken.None);
            }
            Assert.Equal(documentHeader.TotalChunks, documentChunks);

            await CreateDatabaseAsync(sourceDatabase);
            sourceCreated = true;
            await CreateSyntheticSchemaAndDataAsync(sourceDatabase, accountId, vaultId, documentIdentity.ContentId,
                documentHeader.TotalChunks, documentPlaintext.LongLength, documentCiphertextBytes, encryptedHeader,
                unlockedVaultKey, crypto, entryPlaintext);

            var databaseBackup = Path.Combine(staging, "database", "pocketvault.bak");
            Directory.CreateDirectory(Path.GetDirectoryName(databaseBackup)!);
            await BackupDatabaseAsync(sourceDatabase, databaseBackup);
            var inputs = new List<BackupBundleInput>
            {
                new(databaseBackup, "database/pocketvault.bak", File.GetLastWriteTimeUtc(databaseBackup))
            };
            for (var index = 0; index < documentChunks; index++)
            {
                var chunkPath = Path.Combine(contentFolder, index.ToString("D6") + ".pvchunk");
                inputs.Add(new BackupBundleInput(chunkPath,
                    $"documents/{vaultId:N}/{documentIdentity.ContentId:N}/{index:D6}.pvchunk", File.GetLastWriteTimeUtc(chunkPath)));
            }

            var options = new BackupToolOptions(staging, archive, ageExecutable, [recipient], identityPath,
                signer.Thumbprint!, new HashSet<string>([signer.Thumbprint!], StringComparer.OrdinalIgnoreCase),
                null, LocalDbConnectionString, null, RetentionPolicy.Default);
            var bundleService = new BackupBundleService(new AgeCli(ageExecutable), (_, _) => new X509Certificate2(signer));
            var bundlePath = Path.Combine(archive, "synthetic-recovery.pvb.age");
            var created = await bundleService.CreateAsync(inputs, bundlePath, options, CancellationToken.None);
            Assert.False(created.RecoveryValidated);

            await DropDatabaseAsync(sourceDatabase);
            sourceCreated = false;
            File.Delete(sourceDocumentPath);
            File.Delete(databaseBackup);
            foreach (var chunk in Directory.EnumerateFiles(contentFolder)) File.Delete(chunk);

            var extractedPath = Path.Combine(staging, "verified-package");
            var verified = await bundleService.VerifyAsync(bundlePath, extractedPath, options, CancellationToken.None);
            Assert.False(verified.RecoveryValidated);
            Assert.NotNull(verified.Manifest);

            await using var target = await DisposableSqlTarget.CreateAsync(LocalDbConnectionString, staging, CancellationToken.None);
            var report = await new RecoveryValidator().ValidateAsync(verified.Path, verified.Manifest!, target, CancellationToken.None);

            Assert.True(report.IsRecoveryValidated,
                "The synthetic recovery set should pass SQL and document validation: "
                + string.Join(", ", report.Failures.Select(failure => failure.Code)));
            Assert.True(report.SchemaCompatible);
            Assert.True(report.OwnershipValid);
            Assert.Equal(1, report.CommittedContents);
            Assert.Equal(documentChunks, report.ValidatedChunks);
            Assert.Empty(report.Failures);

            var (restoredEntry, restoredRecordId) = await ReadEncryptedEntryAsync(target, vaultId, accountId);
            var parsedEntry = CryptoEnvelopeCodec.Deserialize(restoredEntry, vaultId);
            var entryContext = new EnvelopeContext(EnvelopePurpose.VaultEntry, restoredRecordId, 1, restoredRecordId, vaultId);
            Assert.Equal(entryContext, parsedEntry.Context);
            var decryptedEntry = crypto.Decrypt(parsedEntry, unlockedVaultKey);
            try
            {
                Assert.True(CryptographicOperations.FixedTimeEquals(entryPlaintext, decryptedEntry),
                    "The synthetic vault record did not decrypt after restore.");
            }
            finally { CryptographicOperations.ZeroMemory(decryptedEntry); }

            var restoredContentPath = Path.Combine(staging, "restored-document.pvdoc");
            var restoredChunksRoot = Path.Combine(verified.Path, "documents", vaultId.ToString("N"), documentIdentity.ContentId.ToString("N"));
            await using (var destination = new FileStream(restoredContentPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                await PvDocFormat.WriteEncryptedHeaderAndChunksAsync(destination, encryptedHeader, documentChunks,
                    (index, _) => File.ReadAllBytesAsync(Path.Combine(restoredChunksRoot, index.ToString("D6") + ".pvchunk"), CancellationToken.None),
                    CancellationToken.None);
            }
            await using var recoveredDocument = new FileStream(restoredContentPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var restoredHeader = await PvDocFormat.ReadHeaderAsync(recoveredDocument, unlockedVaultKey, documentIdentity, crypto);
            await using var plaintextOutput = new MemoryStream();
            await PvDocFormat.ReadContentAsync(recoveredDocument, plaintextOutput, unlockedVaultKey, documentIdentity, restoredHeader, crypto);
            Assert.True(CryptographicOperations.FixedTimeEquals(documentPlaintext, plaintextOutput.ToArray()),
                "The synthetic encrypted document did not decrypt after restore.");
        }
        finally
        {
            if (sourceCreated) await DropDatabaseAsync(sourceDatabase);
            CryptographicOperations.ZeroMemory(vaultKey);
            CryptographicOperations.ZeroMemory(unlockedVaultKey);
            CryptographicOperations.ZeroMemory(documentPlaintext);
            CryptographicOperations.ZeroMemory(entryPlaintext);
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static VaultAccess CreateSyntheticVaultAccess(byte[] vaultKey)
    {
        var header = new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
        return new VaultAccess(header, new SensitiveBuffer(vaultKey.ToArray()));
    }

    private static X509Certificate2 CreateSigningCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=synthetic-pocketvault-restore-test", key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static string GenerateAgeIdentity(string executable, string outputPath)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("--output");
        start.ArgumentList.Add(outputPath);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("The synthetic age key could not be generated.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(stdout, stderr);
        if (process.ExitCode != 0 || !File.Exists(outputPath)) throw new InvalidOperationException("The synthetic age key could not be generated.");
        return File.ReadLines(outputPath).First(line => line.StartsWith("# public key: age1", StringComparison.Ordinal)).Split(':', 2).Last().Trim();
    }

    private static async Task CreateDatabaseAsync(string name)
    {
        await using var connection = new SqlConnection(LocalDbConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand($"CREATE DATABASE {QuoteIdentifier(name)};", connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropDatabaseAsync(string name)
    {
        await using var connection = new SqlConnection(LocalDbConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand($"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE {QuoteIdentifier(name)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {QuoteIdentifier(name)}; END;", connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task CreateSyntheticSchemaAndDataAsync(string databaseName, Guid accountId, Guid vaultId,
        Guid contentId, int totalChunks, long plaintextBytes, long ciphertextBytes, byte[] encryptedHeader,
        byte[] vaultKey, AesGcmCryptoService crypto, byte[] encryptedEntryPlaintext)
    {
        var builder = new SqlConnectionStringBuilder(LocalDbConnectionString) { InitialCatalog = databaseName };
        await using var connection = new SqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        var requiredTables = new[]
        {
            "web_schema_migrations", "accounts", "vaults", "vault_memberships", "passkey_credentials", "web_sessions",
            "webauthn_challenges", "bootstrap_state", "encrypted_vault_records", "vault_state", "vault_changes",
            "totp_credentials", "totp_enrollments", "vault_headers", "document_contents", "write_idempotency",
            "extension_grants", "extension_auth_transactions", "extension_authorization_codes", "extension_access_tokens",
            "desktop_clients", "vault_sync_snapshots", "vault_sync_snapshot_records", "admin_principals", "admin_sessions",
            "admin_auth_audit", "commercial_catalog_versions", "commercial_catalog_active", "commercial_catalog_drafts",
            "commercial_catalog_audit", "pending_account_registrations", "account_login_challenges", "account_recovery_codes",
            "feedback_submissions", "feedback_admin_audit"
        };
        var schemaParts = new List<string>
        {
            "CREATE TABLE web_schema_migrations(migration_id nvarchar(200) NOT NULL PRIMARY KEY, applied_utc datetimeoffset NOT NULL);",
            "CREATE TABLE accounts(account_id uniqueidentifier NOT NULL PRIMARY KEY, display_name nvarchar(128) NOT NULL, email_normalized nvarchar(256) NOT NULL, password_hash nvarchar(512) NOT NULL);",
            "CREATE TABLE vaults(vault_id uniqueidentifier NOT NULL PRIMARY KEY);",
            "CREATE TABLE vault_memberships(account_id uniqueidentifier NOT NULL, vault_id uniqueidentifier NOT NULL, role smallint NOT NULL, PRIMARY KEY(account_id,vault_id), FOREIGN KEY(account_id) REFERENCES accounts(account_id), FOREIGN KEY(vault_id) REFERENCES vaults(vault_id));",
            "CREATE TABLE passkey_credentials(id int NULL, identity_passkey_json nvarchar(max) NULL);",
            "CREATE TABLE totp_enrollments(id int NULL, registration_id uniqueidentifier NULL);",
            "CREATE TABLE pending_account_registrations(id int NULL, registration_id uniqueidentifier NULL, account_id uniqueidentifier NULL, email_normalized nvarchar(256) NULL, password_hash nvarchar(512) NULL);",
            "CREATE TABLE account_login_challenges(challenge_id uniqueidentifier NULL, account_id uniqueidentifier NULL);",
            "CREATE TABLE encrypted_vault_records(vault_id uniqueidentifier NOT NULL, record_type smallint NOT NULL, record_id uniqueidentifier NOT NULL, revision bigint NOT NULL, envelope varbinary(max) NULL, is_deleted bit NOT NULL, updated_utc datetimeoffset NOT NULL, PRIMARY KEY(vault_id,record_type,record_id));",
            "CREATE TABLE vault_headers(vault_id uniqueidentifier NOT NULL PRIMARY KEY);",
            "CREATE TABLE document_contents(vault_id uniqueidentifier NOT NULL, content_id uniqueidentifier NOT NULL, state smallint NOT NULL, total_chunks int NOT NULL, total_plaintext_bytes bigint NOT NULL, ciphertext_bytes bigint NULL, header varbinary(1024) NULL, created_utc datetimeoffset NOT NULL, committed_utc datetimeoffset NULL, cleanup_attempted_utc datetimeoffset NULL, PRIMARY KEY(vault_id,content_id), FOREIGN KEY(vault_id) REFERENCES vaults(vault_id));"
        };
        var specificallyCreated = new HashSet<string>(StringComparer.Ordinal)
        {
            "web_schema_migrations", "accounts", "vaults", "vault_memberships", "passkey_credentials", "totp_enrollments",
            "pending_account_registrations", "account_login_challenges", "encrypted_vault_records", "vault_headers", "document_contents"
        };
        schemaParts.AddRange(requiredTables.Where(table => !specificallyCreated.Contains(table))
            .Select(table => $"CREATE TABLE {QuoteIdentifier(table)}(id int NULL);"));
        var schema = string.Join(Environment.NewLine, schemaParts);
        await using (var command = new SqlCommand(schema, connection)) await command.ExecuteNonQueryAsync();
        var migrationIds = new[]
        {
            "20260920_w2a_auth", "20260921_w2b_encrypted_records", "20261011_admin_identity", "20261019_web_runtime_tables",
            "20261019_commercial_catalog", "20261019_account_credentials", "20261019_passkey_identity_data",
            "20261021_account_recovery_codes", "20261023_feedback_support"
        };
        var migrationValues = string.Join(",", migrationIds.Select((_, index) => $"(@m{index},SYSDATETIMEOFFSET())"));
        await using (var migration = new SqlCommand($"INSERT INTO web_schema_migrations(migration_id,applied_utc) VALUES{migrationValues}; INSERT INTO accounts(account_id,display_name,email_normalized,password_hash) VALUES(@account,N'Synthetic account',N'synthetic@example.invalid',N'synthetic-hash'); INSERT INTO vaults(vault_id) VALUES(@vault); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);", connection))
        {
            for (var index = 0; index < migrationIds.Length; index++) migration.Parameters.AddWithValue($"@m{index}", migrationIds[index]);
            migration.Parameters.AddWithValue("@account", accountId);
            migration.Parameters.AddWithValue("@vault", vaultId);
            await migration.ExecuteNonQueryAsync();
        }

        var recordId = Guid.NewGuid();
        var context = new EnvelopeContext(EnvelopePurpose.VaultEntry, recordId, 1, recordId, vaultId);
        var envelope = crypto.Encrypt(encryptedEntryPlaintext, vaultKey, context);
        var encodedEnvelope = CryptoEnvelopeCodec.Serialize(envelope);
        await using (var insertEntry = new SqlCommand("INSERT INTO encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc) VALUES(@vault,1,@id,1,@envelope,0,SYSDATETIMEOFFSET());", connection))
        {
            insertEntry.Parameters.AddWithValue("@vault", vaultId);
            insertEntry.Parameters.AddWithValue("@id", recordId);
            insertEntry.Parameters.Add("@envelope", System.Data.SqlDbType.VarBinary, -1).Value = encodedEnvelope;
            await insertEntry.ExecuteNonQueryAsync();
        }
        CryptographicOperations.ZeroMemory(encodedEnvelope);

        await using var insertDocument = new SqlCommand("INSERT INTO document_contents(vault_id,content_id,state,total_chunks,total_plaintext_bytes,ciphertext_bytes,header,created_utc,committed_utc) VALUES(@vault,@content,2,@chunks,@plain,@cipher,@header,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET());", connection);
        insertDocument.Parameters.AddWithValue("@vault", vaultId);
        insertDocument.Parameters.AddWithValue("@content", contentId);
        insertDocument.Parameters.AddWithValue("@chunks", totalChunks);
        insertDocument.Parameters.AddWithValue("@plain", plaintextBytes);
        insertDocument.Parameters.AddWithValue("@cipher", ciphertextBytes);
        insertDocument.Parameters.Add("@header", System.Data.SqlDbType.VarBinary, 1024).Value = encryptedHeader;
        await insertDocument.ExecuteNonQueryAsync();
    }

    private static async Task BackupDatabaseAsync(string name, string path)
    {
        await using var connection = new SqlConnection(LocalDbConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand($"BACKUP DATABASE {QuoteIdentifier(name)} TO DISK={SqlLiteral(path)} WITH INIT,COPY_ONLY,CHECKSUM;", connection)
        {
            CommandTimeout = 600
        };
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<(byte[] Envelope, Guid RecordId)> ReadEncryptedEntryAsync(DisposableSqlTarget target, Guid vaultId, Guid accountId)
    {
        await using var connection = new SqlConnection(target.RestoredConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT r.envelope,r.record_id FROM encrypted_vault_records AS r JOIN vault_memberships AS m ON m.vault_id=r.vault_id WHERE r.vault_id=@vault AND m.account_id=@account AND r.record_type=1;", connection);
        command.Parameters.AddWithValue("@vault", vaultId);
        command.Parameters.AddWithValue("@account", accountId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) throw new InvalidDataException("The synthetic encrypted vault record was not restored.");
        return ((byte[])reader[0], reader.GetGuid(1));
    }

    private static string SqlLiteral(string value) => "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
    private static string QuoteIdentifier(string value) => "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private sealed class AgeSqlFactAttribute : FactAttribute
    {
        public AgeSqlFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("POCKETVAULT_TEST_AGE_EXECUTABLE")))
                Skip = "Set POCKETVAULT_TEST_AGE_EXECUTABLE to run the isolated age + SQL restore cycle.";
        }
    }
}
