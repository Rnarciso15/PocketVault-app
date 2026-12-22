// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Infrastructure.SqlServer;

public static partial class SqlServerSchemaContract
{
    private const string QuotaUploadCompatibilitySql = @"
SELECT CASE WHEN
    (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.cloud_quota_reservations'))=6
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND name IN(N'account_id',N'vault_id',N'reservation_id',N'reserved_bytes',N'created_utc',N'expires_utc'))=6
    AND NOT EXISTS(SELECT 1 FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND
        ((c.name IN(N'account_id',N'vault_id',N'reservation_id') AND (c.system_type_id<>36 OR c.is_nullable<>0)) OR
         (c.name=N'reserved_bytes' AND (c.system_type_id<>127 OR c.is_nullable<>0)) OR
         (c.name IN(N'created_utc',N'expires_utc') AND (c.system_type_id<>43 OR c.is_nullable<>0))))
    AND EXISTS(SELECT 1 FROM sys.key_constraints k JOIN sys.indexes i ON i.object_id=k.parent_object_id AND i.index_id=k.unique_index_id
        WHERE k.parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND k.type='PK' AND k.name=N'PK_cloud_quota_reservations'
          AND i.is_disabled=0 AND i.is_hypothetical=0
          AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=k.parent_object_id AND ic.index_id=k.unique_index_id AND ic.key_ordinal>0)=N'account_id,vault_id,reservation_id')
    AND (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations'))=2
    AND (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)=2
    AND (SELECT STRING_AGG(p.name+N'>'+OBJECT_NAME(f.referenced_object_id)+N'.'+r.name,N';') WITHIN GROUP(ORDER BY p.name)
         FROM sys.foreign_key_columns f JOIN sys.foreign_keys k ON k.object_id=f.constraint_object_id
         JOIN sys.columns p ON p.object_id=f.parent_object_id AND p.column_id=f.parent_column_id
         JOIN sys.columns r ON r.object_id=f.referenced_object_id AND r.column_id=f.referenced_column_id
         WHERE f.parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND k.is_disabled=0 AND k.is_not_trusted=0)=N'account_id>accounts.account_id;vault_id>vaults.vault_id'
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations'))=2
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND is_disabled=0 AND is_not_trusted=0)=2
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND name=N'CK_cloud_quota_reservations_bytes' AND is_disabled=0 AND is_not_trusted=0
        AND LOWER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(definition,N'[',N''),N']',N''),N' ',N''),N'(',N''),N')',N''),NCHAR(9),N''))=N'reserved_bytes>0')
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND name=N'CK_cloud_quota_reservations_expiry' AND is_disabled=0 AND is_not_trusted=0
        AND LOWER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(definition,N'[',N''),N']',N''),N' ',N''),N'(',N''),N')',N''),NCHAR(9),N''))=N'expires_utc>created_utc')
    AND EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND i.name=N'ix_cloud_quota_reservations_account_expiry' AND i.is_disabled=0 AND i.is_hypothetical=0 AND i.is_unique=0 AND i.has_filter=0
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'account_id,expires_utc'
        AND (SELECT COUNT(*) FROM sys.index_columns WHERE object_id=i.object_id AND index_id=i.index_id)=2)
    AND EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND i.name=N'ix_cloud_quota_reservations_vault_id' AND i.is_disabled=0 AND i.is_hypothetical=0 AND i.is_unique=0 AND i.has_filter=0
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'vault_id,reservation_id'
        AND (SELECT COUNT(*) FROM sys.index_columns WHERE object_id=i.object_id AND index_id=i.index_id)=2)
    AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'last_activity_utc' AND system_type_id=43 AND is_nullable=0)
    AND EXISTS(SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.document_contents') AND c.name=N'last_activity_utc')
    AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'document_record_id' AND system_type_id=36 AND is_nullable=1)
    AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'lifecycle_managed' AND system_type_id=104 AND is_nullable=0)
    AND EXISTS(SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.document_contents') AND c.name=N'lifecycle_managed')
    AND EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.document_contents') AND i.name=N'ux_document_contents_record' AND i.is_unique=1 AND i.has_filter=1 AND i.is_disabled=0 AND i.is_hypothetical=0
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'vault_id,document_record_id')
    AND EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.document_contents') AND i.name=N'ix_document_contents_upload_activity' AND i.is_disabled=0 AND i.is_hypothetical=0 AND i.is_unique=0 AND i.has_filter=0
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'state,last_activity_utc'
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY c.name) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.is_included_column=1)=N'cleanup_attempted_utc,content_id,vault_id'
        AND (SELECT COUNT(*) FROM sys.index_columns WHERE object_id=i.object_id AND index_id=i.index_id)=5)
THEN 1 ELSE 0 END;";

    public static IReadOnlySet<string> RequiredTableNames { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "web_schema_migrations", "accounts", "vaults", "vault_memberships", "passkey_credentials", "web_sessions",
        "webauthn_challenges", "bootstrap_state", "encrypted_vault_records", "vault_state", "vault_changes",
        "totp_credentials", "totp_enrollments", "vault_headers", "document_contents", "write_idempotency",
        "extension_grants", "extension_auth_transactions", "extension_authorization_codes", "extension_access_tokens",
        "desktop_clients", "vault_sync_snapshots", "vault_sync_snapshot_records", "admin_principals", "admin_sessions",
        "admin_auth_audit", "commercial_catalog_versions", "commercial_catalog_active", "commercial_catalog_drafts",
        "commercial_catalog_audit", "pending_account_registrations", "account_login_challenges",
        "account_recovery_codes", "feedback_submissions", "feedback_admin_audit", "cloud_quota_reservations",
        "desktop_account_devices", "desktop_account_authorization_codes", "account_email_tokens",
        "account_profile_photos", "account_external_identities",
        // ADR-0100: partilha direta entre contas.
        "account_sharing_identities", "account_shares", "account_share_blocks",
        "transactional_email_outbox", "account_email_proofs", "account_quota_locks",
        // ADR-0076: histórico das migrations EF e primeira tabela posterior ao baseline.
        "__EFMigrationsHistory", "document_upload_leases", "document_content_purges",
        // ADR-0078: convites, limites, auditoria e prazo da demonstracao.
        "account_invites", "beta_access_settings", "beta_access_audit", "pro_cloud_demo_terms", "cloud_storage_usage",
        "academic_account_onboarding", "family_groups", "family_memberships", "family_invites", "family_quota_locks", "family_member_caps", "family_audit",
        // ADR-0086, adenda de 2026-11-24: avatar de família.
        "family_member_avatars",
        // ADR-0098: convite único ao feedback.
        "feedback_invitations"
    };

    public static IReadOnlySet<string> RequiredColumnNames { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "accounts.email_normalized", "accounts.password_hash", "totp_enrollments.registration_id",
        "pending_account_registrations.registration_id", "pending_account_registrations.account_id",
        "pending_account_registrations.email_normalized", "pending_account_registrations.password_hash",
        "account_login_challenges.challenge_id", "account_login_challenges.account_id",
        "passkey_credentials.identity_passkey_json", "cloud_quota_reservations.account_id",
        "cloud_quota_reservations.vault_id", "cloud_quota_reservations.reservation_id",
        "cloud_quota_reservations.reserved_bytes", "cloud_quota_reservations.created_utc",
        "cloud_quota_reservations.expires_utc", "document_contents.last_activity_utc",
        "accounts.email_verified", "desktop_account_devices.account_id", "desktop_account_devices.device_id",
        "desktop_account_devices.token_hash", "desktop_account_devices.expires_utc",
        "desktop_account_devices.scope", "desktop_account_authorization_codes.scope",
        "account_profile_photos.account_id", "account_profile_photos.photo_data",
        "account_external_identities.account_id", "account_external_identities.provider", "account_external_identities.subject",
        "desktop_clients.account_device_id",
        "desktop_account_authorization_codes.code_hash", "desktop_account_authorization_codes.challenge",
        "desktop_account_authorization_codes.expires_utc", "desktop_account_authorization_codes.consumed_utc",
        "account_email_tokens.token_hash", "account_email_tokens.account_id", "account_email_tokens.purpose",
        "account_email_tokens.email_at_issue", "account_email_tokens.target_email", "account_email_tokens.created_utc",
        "account_email_tokens.expires_utc", "account_email_tokens.consumed_utc",
        "transactional_email_outbox.message_id", "transactional_email_outbox.account_id", "transactional_email_outbox.payload",
        "transactional_email_outbox.state", "transactional_email_outbox.attempts", "transactional_email_outbox.created_utc",
        "transactional_email_outbox.expires_utc", "transactional_email_outbox.next_attempt_utc",
        "transactional_email_outbox.lease_id", "transactional_email_outbox.lease_until_utc",
        "transactional_email_outbox.completed_utc", "transactional_email_outbox.failure_code",
        "account_email_proofs.account_id", "account_email_proofs.email_normalized",
        "account_email_proofs.verification_event_id", "account_email_proofs.method", "account_email_proofs.confirmed_utc",
        "accounts.auth_revoked_utc", "webauthn_challenges.created_utc",
        "document_contents.document_record_id", "document_contents.lifecycle_managed",
        "document_upload_leases.vault_id", "document_upload_leases.content_id", "document_upload_leases.lease_id",
        "document_upload_leases.owner_id", "document_upload_leases.acquired_utc", "document_upload_leases.renewed_utc",
        "document_upload_leases.expires_utc", "document_upload_leases.version",
        "accounts.deleted_utc", "accounts.created_utc","document_content_purges.vault_id", "document_content_purges.content_id",
        "document_content_purges.requested_utc", "document_content_purges.attempts", "document_content_purges.last_attempt_utc",
        "pending_account_registrations.invite_id",
        "account_invites.invite_id", "account_invites.code_hash", "account_invites.label", "account_invites.created_by_admin_id",
        "account_invites.created_utc", "account_invites.expires_utc", "account_invites.used_utc", "account_invites.used_by_account_id",
        "account_invites.revoked_utc", "account_invites.revoked_by_admin_id",
        "beta_access_settings.singleton", "beta_access_settings.max_active_accounts", "beta_access_settings.max_storage_bytes",
        "beta_access_settings.emergency_stop", "beta_access_settings.updated_utc", "beta_access_settings.updated_by_admin_id",
        "cloud_storage_usage.singleton", "cloud_storage_usage.used_bytes",
        "beta_access_audit.audit_id", "beta_access_audit.at_utc", "beta_access_audit.administrator_id", "beta_access_audit.action",
        "beta_access_audit.invite_id", "beta_access_audit.detail", "beta_access_audit.correlation_id",
        "pro_cloud_demo_terms.account_id", "pro_cloud_demo_terms.started_utc", "pro_cloud_demo_terms.expires_utc",
        "pro_cloud_demo_terms.renewals", "pro_cloud_demo_terms.updated_utc", "pro_cloud_demo_terms.updated_by_admin_id",
        "family_member_caps.group_id", "family_member_caps.account_id", "family_member_caps.cap_bytes", "academic_account_onboarding.account_id", "academic_account_onboarding.plan", "academic_account_onboarding.mfa_confirmed", "academic_account_onboarding.email_confirmed", "academic_account_onboarding.checkout_attempt_id", "academic_account_onboarding.provider_session_id", "academic_account_onboarding.payment_confirmed", "academic_account_onboarding.activated_utc", "academic_account_onboarding.revision", "academic_account_onboarding.checkout_generation", "family_groups.group_id", "family_groups.holder_account_id", "family_groups.seats", "family_groups.pool_quota_bytes", "family_groups.dissolved", "family_groups.dissolved_reason", "family_groups.revision", "family_quota_locks.group_id", "family_quota_locks.touched_utc", "pending_account_registrations.academic_plan", "family_audit.audit_id", "family_audit.group_id", "family_audit.action", "family_audit.actor_account_id", "family_audit.created_utc", "family_memberships.membership_id", "family_memberships.group_id", "family_memberships.account_id", "family_memberships.role", "family_memberships.is_active", "family_memberships.ended_utc", "family_memberships.ended_reason", "family_invites.invite_id", "family_invites.group_id", "family_invites.code_hash", "family_invites.created_utc", "family_invites.expires_utc", "family_invites.accepted_utc", "family_invites.revoked_utc",
        "family_member_avatars.membership_id", "family_member_avatars.avatar_id", "family_member_avatars.image",
        "family_member_avatars.image_sha256", "family_member_avatars.updated_utc", "pending_account_registrations.display_name",
        "feedback_submissions.answer_insecure", "feedback_submissions.answer_twofactor", "feedback_submissions.answer_twofactor_why",
        "feedback_submissions.answer_language", "feedback_submissions.answer_language_why",
        "feedback_submissions.submission_key_hash", "feedback_submissions.forward_state",
        "feedback_submissions.usage_context", "feedback_submissions.guidance_needed", "feedback_submissions.improvement_priority",
        "feedback_submissions.area_ease", "feedback_submissions.pain_points", "feedback_submissions.usage_duration",
        "feedback_invitations.account_id", "feedback_invitations.token_hash", "feedback_invitations.state",
        "feedback_invitations.created_utc", "feedback_invitations.declined_utc"
    };

    public static IReadOnlySet<string> RequiredIndexNames { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "cloud_quota_reservations.ix_cloud_quota_reservations_account_expiry",
        "cloud_quota_reservations.ix_cloud_quota_reservations_vault_id",
        "document_contents.ix_document_contents_upload_activity",
        "account_email_tokens.ix_account_email_tokens_cooldown", "account_email_tokens.ix_account_email_tokens_expiry",
        "transactional_email_outbox.ix_transactional_email_outbox_due", "transactional_email_outbox.ix_transactional_email_outbox_retention",
        "account_email_proofs.UQ_account_email_proofs_event",
        "document_contents.ux_document_contents_record",
        "document_upload_leases.ix_document_upload_leases_expiry", "document_content_purges.ix_document_content_purges_requested",
        "account_invites.ux_account_invites_code_hash", "account_invites.ix_account_invites_created",
        "beta_access_audit.ix_beta_access_audit_at"
    };

    public static async Task EnsureQuotaUploadContractAsync(SqlConnection connection, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = new SqlCommand(QuotaUploadCompatibilitySql, connection, transaction);
        var compatible = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 1;
        if (!compatible)
            throw new InvalidOperationException("The SQL Server quota or document upload schema is incompatible with this Server version.");
    }

    public static async Task EnsureEmailVerificationContractAsync(SqlConnection connection, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = new SqlCommand(@"
SELECT CASE WHEN
    (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.accounts') AND name=N'email_verified' AND system_type_id=104 AND is_nullable=0)=1
    AND (SELECT COUNT(*) FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
        WHERE d.parent_object_id=OBJECT_ID(N'dbo.accounts') AND c.name=N'email_verified')=1
    AND EXISTS(SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
        WHERE d.parent_object_id=OBJECT_ID(N'dbo.accounts') AND c.name=N'email_verified'
          AND d.name=N'DF_accounts_email_verified'
          AND REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(d.definition,N'(',N''),N')',N''),N' ',N''),NCHAR(9),N''),N'[',N'')=N'0')
THEN 1 ELSE 0 END;", connection, transaction);
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw EmailVerificationSchemaError();
    }

    public static async Task EnsureAuthRevocationContractAsync(SqlConnection connection, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = new SqlCommand(@"
SELECT CASE WHEN
    (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.accounts') AND name=N'auth_revoked_utc' AND system_type_id=43 AND is_nullable=1)=1
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.webauthn_challenges') AND name=N'created_utc' AND system_type_id=43 AND is_nullable=0)=1
THEN 1 ELSE 0 END;", connection, transaction);
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server authentication revocation schema is incompatible; expected accounts.auth_revoked_utc nullable and webauthn_challenges.created_utc required.");
    }

    private static InvalidOperationException EmailVerificationSchemaError() =>
        new("The SQL Server email verification schema is incompatible; expected accounts.email_verified bit NOT NULL DEFAULT(0).");
}
