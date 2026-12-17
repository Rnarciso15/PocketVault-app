// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Privilégios mínimos do papel de runtime da Web sobre o schema de produção. A prontidão exige a presença de todos eles
/// com <c>requireLeastPrivilege</c>; o script <c>scripts/sql/Grant-RuntimePermissions.sql</c> e as matrizes dos testes
/// têm de coincidir com esta lista (<c>RuntimeGrantScriptDriftTests</c>). Nunca inclui DDL, nem <c>DELETE</c> em <c>accounts</c>, nem
/// <c>UPDATE</c>/<c>DELETE</c> nas auditorias. As tabelas <c>billing_*</c> (Sandbox) têm matriz própria.
/// </summary>
public static class SqlServerRuntimeGrantMatrix
{
    private static readonly (string Table, string Permissions)[] TableRows =
    [
        ("account_email_proofs", "SELECT, INSERT, DELETE"), ("account_email_tokens", "SELECT, INSERT, DELETE"),
        ("account_invites", "SELECT, INSERT"), ("account_login_challenges", "SELECT, INSERT, DELETE"),
        ("account_external_identities", "SELECT, INSERT, DELETE"), ("account_profile_photos", "SELECT, INSERT, DELETE"), ("account_share_blocks", "SELECT, INSERT, DELETE"), ("account_shares", "SELECT, INSERT, DELETE"), ("account_sharing_identities", "SELECT, INSERT, DELETE"),
        ("account_quota_locks", "SELECT, INSERT, DELETE"), ("account_recovery_codes", "SELECT, INSERT, DELETE"),
        ("accounts", "SELECT, INSERT"), ("beta_access_audit", "SELECT, INSERT"), ("beta_access_settings", "SELECT"),
        ("bootstrap_state", "SELECT"), ("cloud_quota_reservations", "SELECT, INSERT, DELETE"), ("cloud_storage_usage", "SELECT"),
        ("desktop_account_authorization_codes", "SELECT, INSERT, DELETE"), ("desktop_account_devices", "SELECT, INSERT, DELETE"),
        ("desktop_clients", "SELECT, INSERT, DELETE"), ("document_content_purges", "SELECT, INSERT, DELETE"),
        ("document_contents", "SELECT, INSERT, DELETE"), ("document_upload_leases", "SELECT, INSERT, DELETE"),
        ("encrypted_vault_records", "SELECT, INSERT, DELETE"), ("extension_access_tokens", "SELECT, INSERT, DELETE"),
        ("extension_auth_transactions", "SELECT, INSERT, DELETE"), ("extension_authorization_codes", "SELECT, INSERT, DELETE"),
        ("extension_grants", "SELECT, INSERT, DELETE"), ("passkey_credentials", "SELECT, INSERT, DELETE"),
        ("pending_account_registrations", "SELECT, INSERT, DELETE"), ("pro_cloud_demo_terms", "SELECT, INSERT, DELETE"),
        ("totp_credentials", "SELECT, INSERT, DELETE"), ("totp_enrollments", "SELECT, INSERT, DELETE"),
        ("transactional_email_outbox", "SELECT, INSERT, DELETE"), ("vault_changes", "SELECT, INSERT, DELETE"),
        ("vault_headers", "SELECT, INSERT, DELETE"), ("vault_memberships", "SELECT, INSERT, DELETE"),
        ("vault_state", "SELECT, INSERT, DELETE"), ("vault_sync_snapshot_records", "SELECT, INSERT"),
        ("vault_sync_snapshots", "SELECT, INSERT, DELETE"), ("vaults", "SELECT, INSERT, DELETE"),
        ("web_sessions", "SELECT, INSERT, DELETE"), ("webauthn_challenges", "SELECT, INSERT, DELETE"),
        ("write_idempotency", "SELECT, INSERT, DELETE"),
        // Administração, catálogo comercial e feedback: só o que os stores usam; auditorias só INSERT.
        ("admin_principals", "SELECT"), ("admin_sessions", "SELECT, INSERT"), ("admin_auth_audit", "INSERT"),
        ("commercial_catalog_versions", "SELECT, INSERT"), ("commercial_catalog_active", "SELECT"),
        ("commercial_catalog_drafts", "SELECT, INSERT, DELETE"), ("commercial_catalog_audit", "SELECT, INSERT"),
        ("feedback_submissions", "SELECT, INSERT, DELETE"), ("feedback_admin_audit", "INSERT"),
        ("academic_account_onboarding", "SELECT, INSERT, DELETE"), ("family_groups", "SELECT, INSERT"),
        ("family_memberships", "SELECT, INSERT"), ("family_invites", "SELECT, INSERT"),
        ("family_quota_locks", "SELECT, INSERT"), ("family_member_caps", "SELECT, INSERT, DELETE"), ("family_audit", "SELECT, INSERT"),
        // ADR-0086, adenda de 2026-11-24: único DELETE novo da família (dado pessoal que tem de desaparecer).
        ("family_member_avatars", "SELECT, INSERT, DELETE"),
        // ADR-0098: convite único ao feedback (DELETE só pela retenção de 365 dias).
        ("feedback_invitations", "SELECT, INSERT, DELETE")
    ];

    private static readonly (string Table, string Columns)[] ColumnRows =
    [
        ("family_member_caps", "cap_bytes"),
        ("family_member_avatars", "avatar_id,image,image_sha256,updated_utc"),
        ("family_quota_locks", "touched_utc"),
        ("family_invites", "accepted_utc,revoked_utc"),
        ("family_groups", "dissolved,dissolved_reason,revision"),
        ("academic_account_onboarding", "mfa_confirmed,email_confirmed,checkout_attempt_id,provider_session_id,payment_confirmed,activated_utc,revision,checkout_generation"),
        ("family_memberships", "is_active,ended_utc,ended_reason"),
        ("account_email_proofs", "email_normalized,verification_event_id,method,confirmed_utc"),
        ("account_email_tokens", "consumed_utc"),
        ("account_invites", "used_utc,used_by_account_id,revoked_utc,revoked_by_admin_id"),
        ("account_login_challenges", "consumed_utc"), ("account_profile_photos", "photo_data"),
        ("account_shares", "state,revoked_utc,payload,accepted_utc"), ("account_sharing_identities", "signing_public,encapsulation_public,key_version,self_signature,created_utc,wrapped_private"),
        ("account_quota_locks", "touched_utc"),
        ("account_recovery_codes", "consumed_utc"),
        ("accounts", "email_normalized,password_hash,email_verified,auth_revoked_utc,display_name,status,deleted_utc"),
        ("beta_access_settings", "max_active_accounts,max_storage_bytes,emergency_stop,updated_utc,updated_by_admin_id"),
        ("bootstrap_state", "consumed_utc"), ("cloud_quota_reservations", "expires_utc"), ("cloud_storage_usage", "used_bytes"),
        ("desktop_account_authorization_codes", "consumed_utc"),
        ("desktop_account_devices", "device_name,scope,token_hash,created_utc,expires_utc,revoked_utc"),
        ("desktop_clients", "revoked_utc"), ("document_content_purges", "attempts,last_attempt_utc"),
        ("document_contents", "state,header,ciphertext_bytes,committed_utc,document_record_id,last_activity_utc,cleanup_attempted_utc"),
        ("document_upload_leases", "lease_id,owner_id,acquired_utc,renewed_utc,expires_utc,version"),
        ("encrypted_vault_records", "revision,envelope,updated_utc,is_deleted"),
        ("extension_access_tokens", "revoked_utc"), ("extension_auth_transactions", "account_id,consumed_utc"),
        ("extension_authorization_codes", "consumed_utc"), ("extension_grants", "revoked_utc"),
        ("passkey_credentials", "public_key,user_handle,sign_count,credential_type,identity_passkey_json"),
        ("pending_account_registrations", "consumed_utc"),
        ("pro_cloud_demo_terms", "expires_utc,renewals,updated_utc,updated_by_admin_id"),
        ("totp_credentials", "secret_protected,confirmed_utc,last_step,failed_attempts,locked_until"),
        ("totp_enrollments", "consumed_utc"),
        ("transactional_email_outbox", "payload,state,attempts,next_attempt_utc,lease_id,lease_until_utc,completed_utc,failure_code"),
        ("vault_headers", "format_version"), ("vault_state", "store_version,min_cursor"), ("web_sessions", "revoked_utc"), ("webauthn_challenges", "consumed_utc"),
        ("write_idempotency", "response_status,response_body"),
        ("admin_principals", "last_totp_step,failed_attempts,locked_until_utc,updated_utc"),
        ("admin_sessions", "last_seen_utc,mfa_utc,revoked_utc"),
        ("commercial_catalog_active", "revision,version"),
        ("commercial_catalog_drafts", "revision,payload,administrator_id,updated_utc,published_version"),
        ("feedback_submissions", "status,published,consent_publish,consent_name,withdrawn_utc,forward_state"),
        ("feedback_invitations", "state,declined_utc")
    ];

    /// <summary>Tabelas de histórico que a prontidão lê (apenas <c>SELECT</c>).</summary>
    public static IReadOnlyList<string> HistoryTables { get; } = ["web_schema_migrations", "__EFMigrationsHistory"];

    public static IReadOnlyList<(string Table, string Permission)> TablePermissions { get; } = TableRows
        .SelectMany(row => row.Permissions.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(permission => (row.Table, permission)))
        .ToArray();

    public static IReadOnlyList<(string Table, string Column)> UpdateColumns { get; } = ColumnRows
        .SelectMany(row => row.Columns.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(column => (row.Table, column)))
        .ToArray();
}
