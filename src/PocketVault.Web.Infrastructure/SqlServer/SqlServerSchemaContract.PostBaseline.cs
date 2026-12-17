// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Verificações estruturais que o histórico (legado e EF) não prova sozinho (ADR-0076): triggers de imutabilidade da
/// auditoria/histórico comercial e o formato da tabela de leases. Leituras de catálogo apenas; nenhuma altera o schema.
/// </summary>
public static partial class SqlServerSchemaContract
{
    private const string ImmutabilityTriggersSql = @"
SELECT COUNT(*) FROM (VALUES
    (N'trg_admin_auth_audit_immutable', N'dbo.admin_auth_audit'),
    (N'trg_commercial_versions_immutable', N'dbo.commercial_catalog_versions'),
    (N'trg_commercial_audit_immutable', N'dbo.commercial_catalog_audit')) AS expected(trigger_name, table_name)
JOIN sys.triggers t ON t.name=expected.trigger_name AND t.parent_id=OBJECT_ID(expected.table_name)
WHERE t.is_disabled=0 AND t.is_instead_of_trigger=0
  AND (SELECT COUNT(*) FROM sys.trigger_events e WHERE e.object_id=t.object_id AND e.type_desc IN (N'UPDATE',N'DELETE'))=2
  AND OBJECT_DEFINITION(t.object_id) LIKE N'%ROLLBACK TRANSACTION%';";

    private const string DocumentUploadLeaseSql = @"
SELECT CASE WHEN
    (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.document_upload_leases'))=8
    AND (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.document_upload_leases') AND c.is_nullable=0 AND (
        (c.name IN (N'vault_id',N'content_id',N'lease_id',N'owner_id') AND c.system_type_id=36)
        OR (c.name IN (N'acquired_utc',N'renewed_utc',N'expires_utc') AND c.system_type_id=43)
        OR (c.name=N'version' AND c.system_type_id=127)))=8
    AND EXISTS(SELECT 1 FROM sys.key_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.document_upload_leases') AND k.type='PK'
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
             WHERE ic.object_id=k.parent_object_id AND ic.index_id=k.unique_index_id AND ic.key_ordinal>0)=N'vault_id,content_id')
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.document_upload_leases') AND is_disabled=0 AND is_not_trusted=0
        AND name IN (N'CK_document_upload_leases_window',N'CK_document_upload_leases_version'))=2
    AND EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.document_upload_leases') AND i.name=N'ix_document_upload_leases_expiry'
        AND i.is_disabled=0 AND i.is_hypothetical=0 AND i.has_filter=0
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
             WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'expires_utc')
THEN 1 ELSE 0 END;";

    private const string AccountDeletionSql = @"
SELECT CASE WHEN
    EXISTS(SELECT 1 FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.accounts') AND c.name=N'deleted_utc' AND c.is_nullable=1 AND c.system_type_id=43)
    AND EXISTS(SELECT 1 FROM sys.check_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.accounts') AND k.name=N'CK_accounts_deleted_tombstone'
        AND k.is_disabled=0 AND k.is_not_trusted=0 AND k.definition LIKE N'%deleted_utc%' AND k.definition LIKE N'%status%')
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.document_content_purges'))=5
    AND (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.document_content_purges') AND (
        (c.name IN (N'vault_id',N'content_id') AND c.is_nullable=0 AND c.system_type_id=36)
        OR (c.name=N'requested_utc' AND c.is_nullable=0 AND c.system_type_id=43)
        OR (c.name=N'attempts' AND c.is_nullable=0 AND c.system_type_id=56)
        OR (c.name=N'last_attempt_utc' AND c.is_nullable=1 AND c.system_type_id=43)))=5
    AND EXISTS(SELECT 1 FROM sys.key_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.document_content_purges') AND k.type='PK'
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
             WHERE ic.object_id=k.parent_object_id AND ic.index_id=k.unique_index_id AND ic.key_ordinal>0)=N'vault_id,content_id')
    AND EXISTS(SELECT 1 FROM sys.check_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.document_content_purges') AND k.name=N'CK_document_content_purges_attempts' AND k.is_disabled=0 AND k.is_not_trusted=0)
    AND EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.document_content_purges') AND i.name=N'ix_document_content_purges_requested' AND i.is_disabled=0 AND i.has_filter=0)
THEN 1 ELSE 0 END;";

    private const string BetaAccessSql = @"
SELECT CASE WHEN
    (SELECT COUNT(*) FROM dbo.beta_access_settings)=1
    AND EXISTS(SELECT 1 FROM sys.triggers t WHERE t.name=N'trg_beta_access_audit_immutable' AND t.parent_id=OBJECT_ID(N'dbo.beta_access_audit')
        AND t.is_disabled=0 AND t.is_instead_of_trigger=0
        AND (SELECT COUNT(*) FROM sys.trigger_events e WHERE e.object_id=t.object_id AND e.type_desc IN (N'UPDATE',N'DELETE'))=2
        AND OBJECT_DEFINITION(t.object_id) LIKE N'%ROLLBACK TRANSACTION%')
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.account_invites'))=10
    AND (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.account_invites') AND (
        (c.name IN (N'invite_id',N'created_by_admin_id') AND c.system_type_id=36 AND c.is_nullable=0)
        OR (c.name=N'code_hash' AND c.system_type_id=165 AND c.max_length=32 AND c.is_nullable=0)
        OR (c.name=N'label' AND c.system_type_id=231 AND c.max_length=128 AND c.is_nullable=1)
        OR (c.name IN (N'created_utc',N'expires_utc') AND c.system_type_id=43 AND c.is_nullable=0)
        OR (c.name IN (N'used_utc',N'revoked_utc') AND c.system_type_id=43 AND c.is_nullable=1)
        OR (c.name IN (N'used_by_account_id',N'revoked_by_admin_id') AND c.system_type_id=36 AND c.is_nullable=1)))=10
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.account_invites') AND is_disabled=0 AND is_not_trusted=0
        AND name IN (N'CK_account_invites_window',N'CK_account_invites_terminal',N'CK_account_invites_used_pair',N'CK_account_invites_revoked_pair',N'CK_account_invites_label',N'CK_account_invites_hash'))=6
    AND EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.account_invites') AND name=N'ux_account_invites_code_hash' AND is_unique=1 AND is_disabled=0)
    AND EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.pending_account_registrations') AND name=N'FK_pending_account_registrations_invite'
        AND referenced_object_id=OBJECT_ID(N'dbo.account_invites') AND is_disabled=0 AND is_not_trusted=0)
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.beta_access_settings'))=6
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.beta_access_settings') AND is_disabled=0 AND is_not_trusted=0
        AND name IN (N'CK_beta_access_settings_singleton',N'CK_beta_access_settings_accounts',N'CK_beta_access_settings_storage'))=3
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.beta_access_settings')
        AND name=N'CK_beta_access_settings_accounts' AND is_disabled=0 AND is_not_trusted=0
        AND REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(definition,N'[',N''),N']',N''),N'(',N''),N')',N''),N' ',N''),NCHAR(9),N'')=N'max_active_accounts>=1ANDmax_active_accounts<=25')
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.beta_access_settings')
        AND name=N'CK_beta_access_settings_storage' AND is_disabled=0 AND is_not_trusted=0
        AND REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(definition,N'[',N''),N']',N''),N'(',N''),N')',N''),N' ',N''),NCHAR(9),N'')=N'max_storage_bytes>0ANDmax_storage_bytes<=15000000000.')
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.beta_access_audit'))=7
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.beta_access_audit') AND is_disabled=0 AND is_not_trusted=0
        AND name=N'CK_beta_access_audit_action')=1
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.pro_cloud_demo_terms'))=6
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.pro_cloud_demo_terms') AND is_disabled=0 AND is_not_trusted=0
        AND name IN (N'CK_pro_cloud_demo_terms_window',N'CK_pro_cloud_demo_terms_renewals'))=2
    AND EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.pro_cloud_demo_terms') AND referenced_object_id=OBJECT_ID(N'dbo.accounts') AND is_disabled=0 AND is_not_trusted=0)
THEN 1 ELSE 0 END;";

    /// <summary>Os três triggers append-only existem, estão ativos e cobrem UPDATE e DELETE com rollback.</summary>
    public static async Task EnsureImmutabilityTriggersAsync(SqlConnection connection, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = new SqlCommand(ImmutabilityTriggersSql, connection, transaction);
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 3)
            throw new InvalidOperationException("The SQL Server audit immutability triggers are missing or disabled.");
    }

    /// <summary>Contrato das migrations EF posteriores ao baseline (leases dos uploads, eliminação de conta e controlo de acesso do beta).</summary>
    public static async Task EnsurePostBaselineContractAsync(SqlConnection connection, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = new SqlCommand(DocumentUploadLeaseSql, connection, transaction);
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server document upload lease schema is incompatible with this Server version.");
        await using var deletion = new SqlCommand(AccountDeletionSql, connection, transaction);
        if (Convert.ToInt32(await deletion.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server account deletion schema is incompatible with this Server version.");
        await EnsureAcademicContractAsync(connection, cancellationToken, transaction).ConfigureAwait(false);
        await using var beta = new SqlCommand(BetaAccessSql, connection, transaction);
        if (Convert.ToInt32(await beta.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server beta access schema is incompatible with this Server version.");
        await EnsureCloudStorageUsageContractAsync(connection, cancellationToken, transaction).ConfigureAwait(false);
        await EnsureAccountCreatedContractAsync(connection, cancellationToken, transaction).ConfigureAwait(false);
        await EnsureFamilyFeedbackContractAsync(connection, cancellationToken, transaction).ConfigureAwait(false);
    }
}
