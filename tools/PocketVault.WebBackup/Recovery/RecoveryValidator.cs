// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using PocketVault.WebBackup.Bundles;

namespace PocketVault.WebBackup.Recovery;

public sealed record RecoveryValidationReport(string DatabaseName, bool SchemaCompatible, bool OwnershipValid,
    int RequiredTablesFound, int CommittedContents, int UploadingContents, int AbortedContents, int ValidatedChunks,
    IReadOnlyList<RecoveryFinding> Failures, IReadOnlyList<RecoveryFinding> Warnings)
{
    public bool IsRecoveryValidated => SchemaCompatible && OwnershipValid && Failures.Count == 0;
}

public sealed class RecoveryValidator(SqlBackupRestorer? restorer = null)
{
    private static readonly string[] RequiredTables =
    [
        "web_schema_migrations", "accounts", "vaults", "vault_memberships", "passkey_credentials", "web_sessions",
        "webauthn_challenges", "bootstrap_state", "encrypted_vault_records", "vault_state", "vault_changes",
        "totp_credentials", "totp_enrollments", "vault_headers", "document_contents", "write_idempotency",
        "extension_grants", "extension_auth_transactions", "extension_authorization_codes", "extension_access_tokens",
        "desktop_clients", "vault_sync_snapshots", "vault_sync_snapshot_records", "admin_principals", "admin_sessions",
        "admin_auth_audit", "commercial_catalog_versions", "commercial_catalog_active", "commercial_catalog_drafts",
        "commercial_catalog_audit", "pending_account_registrations", "account_login_challenges", "account_recovery_codes"
    ];

    /// <summary>Tabelas criadas pelo passo legado <c>20261023_feedback_support</c>; ausentes do esquema de produção anterior a ele (ADR-0099).</summary>
    private static readonly string[] FeedbackTables = ["feedback_submissions", "feedback_admin_audit"];
    private const string FeedbackMigration = "20261023_feedback_support";

    private static readonly (string Table, string Column)[] RequiredColumns =
    [
        ("accounts", "email_normalized"), ("accounts", "password_hash"), ("totp_enrollments", "registration_id"),
        ("pending_account_registrations", "registration_id"), ("pending_account_registrations", "account_id"),
        ("pending_account_registrations", "email_normalized"), ("pending_account_registrations", "password_hash"),
        ("account_login_challenges", "challenge_id"), ("account_login_challenges", "account_id"),
        ("passkey_credentials", "identity_passkey_json")
    ];

    private static readonly string[] RequiredMigrations =
    [
        "20260920_w2a_auth", "20260921_w2b_encrypted_records", "20261019_web_runtime_tables"
        , "20261011_admin_identity", "20261019_commercial_catalog", "20261019_account_credentials",
        "20261019_passkey_identity_data", "20261021_account_recovery_codes"
    ];

    private readonly SqlBackupRestorer _restorer = restorer ?? new SqlBackupRestorer();

    public async Task<RecoveryValidationReport> ValidateAsync(string bundleRoot, BackupManifest manifest,
        DisposableSqlTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(target);
        var failures = new List<RecoveryFinding>();
        var warnings = new List<RecoveryFinding>();
        SqlRestoreResult restore;
        try
        {
            restore = await _restorer.RestoreAsync(bundleRoot, manifest, target, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            failures.Add(new RecoveryFinding("SQL_RESTORE_FAILED", "O backup SQL não pôde ser restaurado e verificado no destino descartável."));
            return FailureReport(target.DatabaseName, failures, warnings);
        }

        try
        {
            await using var connection = await target.OpenRestoredConnectionAsync(cancellationToken).ConfigureAwait(false);
            var schema = await ValidateSchemaAsync(connection, cancellationToken).ConfigureAwait(false);
            if (!schema.Compatible)
            {
                failures.Add(new RecoveryFinding("SQL_SCHEMA_INCOMPATIBLE", "O esquema restaurado não corresponde ao contrato de tabelas, colunas, migrações e ownership atual."));
                return new RecoveryValidationReport(target.DatabaseName, false, false, schema.TablesFound,
                    0, 0, 0, 0, failures.AsReadOnly(), warnings.AsReadOnly());
            }

            var inventory = await DocumentInventoryReader.ReadAsync(connection, cancellationToken).ConfigureAwait(false);
            var documentResult = await DocumentInventoryReader.ValidateAsync(inventory, bundleRoot, manifest, cancellationToken).ConfigureAwait(false);
            failures.AddRange(documentResult.Failures);
            warnings.AddRange(documentResult.Warnings);
            var ownershipValid = documentResult.Failures.All(finding => finding.Code != "DOCUMENT_OWNERSHIP_INVALID");
            return new RecoveryValidationReport(target.DatabaseName, true, ownershipValid, schema.TablesFound,
                documentResult.CommittedContents, documentResult.UploadingContents, documentResult.AbortedContents,
                documentResult.ValidatedChunks, failures.AsReadOnly(), warnings.AsReadOnly());
        }
        catch (OperationCanceledException) { throw; }
        catch (SqlException)
        {
            failures.Add(new RecoveryFinding("SQL_VALIDATION_FAILED", "Não foi possível consultar o esquema restaurado de forma só de leitura."));
            return FailureReport(target.DatabaseName, failures, warnings);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or CryptographicException)
        {
            failures.Add(new RecoveryFinding("DOCUMENT_VALIDATION_FAILED", "O pacote ou o inventário de documentos não passou a validação estrutural."));
            return FailureReport(target.DatabaseName, failures, warnings);
        }
    }

    private static async Task<SchemaValidation> ValidateSchemaAsync(SqlConnection connection,
        CancellationToken cancellationToken)
    {
        // ADR-0099: o esquema é o da produção anterior ao passo de feedback (33 tabelas) OU o atual (35); a presença das tabelas
        // de feedback e do respetivo passo legado tem de ser coerente, nunca um estado intermédio.
        await using var feedbackCommand = new SqlCommand(
            "SELECT CASE WHEN OBJECT_ID(N'dbo.web_schema_migrations') IS NULL THEN 0 WHEN EXISTS (SELECT 1 FROM dbo.web_schema_migrations WHERE migration_id=@feedback) THEN 1 ELSE 0 END;", connection)
        {
            CommandTimeout = 30
        };
        feedbackCommand.Parameters.Add("@feedback", System.Data.SqlDbType.NVarChar, 200).Value = FeedbackMigration;
        var hasFeedbackMigration = Convert.ToInt32(await feedbackCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture) == 1;
        var requiredTables = hasFeedbackMigration ? RequiredTables.Concat(FeedbackTables).ToArray() : RequiredTables;
        if (!hasFeedbackMigration)
        {
            var feedbackNames = string.Join(",", FeedbackTables.Select(name => "N'" + name + "'"));
            await using var strayCommand = new SqlCommand($"SELECT COUNT_BIG(*) FROM sys.tables WHERE name IN ({feedbackNames});", connection) { CommandTimeout = 30 };
            if (Convert.ToInt64(await strayCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                    System.Globalization.CultureInfo.InvariantCulture) != 0)
                return new SchemaValidation(false, 0);
        }

        var names = string.Join(",", requiredTables.Select(name => "(N'" + name.Replace("'", "''", StringComparison.Ordinal) + "')"));
        await using var tablesCommand = new SqlCommand($"SELECT COUNT_BIG(*) FROM (VALUES {names}) AS required(name) JOIN sys.tables AS actual ON actual.name=required.name;", connection)
        {
            CommandTimeout = 30
        };
        var tablesFound = Convert.ToInt32(await tablesCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture);
        if (tablesFound != requiredTables.Length) return new SchemaValidation(false, tablesFound);

        var columnsValues = string.Join(",", RequiredColumns.Select((column, index) =>
            $"(@table{index},@column{index})"));
        await using var columnsCommand = new SqlCommand($"SELECT COUNT_BIG(*) FROM (VALUES {columnsValues}) AS required(table_name,column_name) JOIN sys.tables AS t ON t.name=required.table_name JOIN sys.columns AS c ON c.object_id=t.object_id AND c.name=required.column_name;", connection)
        {
            CommandTimeout = 30
        };
        for (var index = 0; index < RequiredColumns.Length; index++)
        {
            columnsCommand.Parameters.Add($"@table{index}", System.Data.SqlDbType.NVarChar, 128).Value = RequiredColumns[index].Table;
            columnsCommand.Parameters.Add($"@column{index}", System.Data.SqlDbType.NVarChar, 128).Value = RequiredColumns[index].Column;
        }
        var columnsFound = Convert.ToInt32(await columnsCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture);
        if (columnsFound != RequiredColumns.Length) return new SchemaValidation(false, tablesFound);

        var requiredMigrations = hasFeedbackMigration ? RequiredMigrations.Append(FeedbackMigration).ToArray() : RequiredMigrations;
        var migrationParameters = string.Join(",", requiredMigrations.Select((_, index) => $"@m{index}"));
        var migrationSql = $"SELECT COUNT_BIG(*) FROM web_schema_migrations WHERE migration_id IN ({migrationParameters});";
        await using var migrationCommand = new SqlCommand(migrationSql, connection) { CommandTimeout = 30 };
        for (var index = 0; index < requiredMigrations.Length; index++)
            migrationCommand.Parameters.Add($"@m{index}", System.Data.SqlDbType.NVarChar, 200).Value = requiredMigrations[index];
        var migrationsFound = Convert.ToInt32(await migrationCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture);
        if (migrationsFound != requiredMigrations.Length) return new SchemaValidation(false, tablesFound);

        const string foreignKeySql = "SELECT COUNT_BIG(*) FROM sys.foreign_keys AS fk JOIN sys.foreign_key_columns AS fkc ON fkc.constraint_object_id=fk.object_id JOIN sys.columns AS parent_column ON parent_column.object_id=fkc.parent_object_id AND parent_column.column_id=fkc.parent_column_id JOIN sys.columns AS referenced_column ON referenced_column.object_id=fkc.referenced_object_id AND referenced_column.column_id=fkc.referenced_column_id WHERE fk.parent_object_id=OBJECT_ID(N'document_contents') AND fk.referenced_object_id=OBJECT_ID(N'vaults') AND parent_column.name=N'vault_id' AND referenced_column.name=N'vault_id' AND fk.is_disabled=0 AND fk.is_not_trusted=0;";
        await using var keyCommand = new SqlCommand(foreignKeySql, connection) { CommandTimeout = 30 };
        var trustedOwnershipKey = Convert.ToInt64(await keyCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture) > 0;
        return new SchemaValidation(trustedOwnershipKey, tablesFound);
    }

    private static RecoveryValidationReport FailureReport(string databaseName, IReadOnlyList<RecoveryFinding> failures,
        IReadOnlyList<RecoveryFinding> warnings) => new(databaseName, false, false, 0, 0, 0, 0, 0, failures, warnings);

    private sealed record SchemaValidation(bool Compatible, int TablesFound);
}
