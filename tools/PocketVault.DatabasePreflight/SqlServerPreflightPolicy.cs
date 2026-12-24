// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.DatabasePreflight;

public sealed record SqlServerPreflightIdentity(
    string ServerName,
    string DatabaseName,
    string PrincipalName,
    int CompatibilityLevel,
    IReadOnlyCollection<string> MigrationIds,
    IReadOnlyCollection<string> TableNames,
    IReadOnlyCollection<string>? EfMigrationIds = null);

public static class SqlServerPreflightPolicy
{
    private static readonly string[] ExpectedMigrationIds =
    [
        "20260920_w2a_auth", "20260921_w2b_encrypted_records", "20261011_admin_identity",
        "20261019_web_runtime_tables", "20261019_commercial_catalog", "20261019_account_credentials",
        "20261019_passkey_identity_data", "20261021_account_recovery_codes", "20261023_feedback_support",
        "20261025_snapshot_record_cascade", "20261023_cloud_quota_reservations", "20261024_document_upload_activity",
        "20261102_account_email_tokens", "20261102_transactional_email_outbox", "20261103_desktop_account_auth",
        "20261104_account_email_verification_contract", "20261105_account_email_verification_proofs",
        "20261105_authentication_revocation_epoch",
        "20261102_document_content_lifecycle",
        "20261110_account_quota_locks"
    ];

    // ADR-0076: migrations EF (baseline + posteriores) registadas em dbo.__EFMigrationsHistory.
    private static readonly string[] ExpectedEfMigrationIds =
    [
        "20261111000000_LegacySchemaBaseline",
        "20261111000100_DocumentUploadLeases",
        "20261111000200_BetaInvitesAndLimits",
        "20261111020000_AccountDeletion",
        "20261114000100_AcademicAccountOnboarding",
        "20261114000200_AcademicFamilyGroups",
        "20261114000300_ExtensionEntryWrites",
        "20261115000100_AcademicCloudStorageCapacity",
        "20261116000100_CloudStorageUsage",
        "20261116010000_AccountProfilePhoto",
        "20261117000100_AccountCreatedUtc",
        "20261124000100_FamilyAvatarsAndRegistrationNames",
        "20261124000200_FeedbackEvaluationAndInvitations",
        "20261203000100_EndHistoricFamilyGroups",
        "20261204000100_AccountSharing",
        "20261204000200_AccountShareAcceptance",
        "20261204000300_SharingIdentityWrappedPrivate",
        "20261204000400_ShareEnvelopeFormat2",
        "20261204000500_ShareSenderBlocks",
        "20261212000100_FeedbackQuestionnaireOptions",
        "20261216000100_VaultChangesRetention",
        "20261216000200_ExternalIdentities",
        "20261218000100_FeedbackExtendedQuestions"
    ];

    private static readonly HashSet<string> ExpectedTableNames = new(StringComparer.Ordinal)
    {
        "web_schema_migrations", "accounts", "vaults", "vault_memberships", "passkey_credentials", "web_sessions",
        "webauthn_challenges", "bootstrap_state", "encrypted_vault_records", "vault_state", "vault_changes",
        "totp_credentials", "totp_enrollments", "vault_headers", "document_contents", "write_idempotency",
        "extension_grants", "extension_auth_transactions", "extension_authorization_codes", "extension_access_tokens",
        "desktop_clients", "vault_sync_snapshots", "vault_sync_snapshot_records", "admin_principals", "admin_sessions",
        "admin_auth_audit", "commercial_catalog_versions", "commercial_catalog_active", "commercial_catalog_drafts",
        "commercial_catalog_audit", "pending_account_registrations", "account_login_challenges", "account_recovery_codes",
        "feedback_submissions", "feedback_admin_audit", "cloud_quota_reservations", "desktop_account_devices",
        "desktop_account_authorization_codes", "account_email_tokens", "transactional_email_outbox", "account_email_proofs",
        "account_quota_locks", "__EFMigrationsHistory", "document_upload_leases", "document_content_purges",
        "account_invites", "beta_access_settings", "beta_access_audit", "pro_cloud_demo_terms", "cloud_storage_usage",
        "academic_account_onboarding", "family_groups", "family_memberships", "family_invites",
        "family_quota_locks", "family_member_caps", "family_audit", "account_profile_photos", "family_member_avatars",
        "feedback_invitations", "account_sharing_identities", "account_shares", "account_share_blocks",
        "account_external_identities"
    };

    /// <summary>
    /// Tabelas do esquema Sandbox de billing (<c>--apply-billing-sandbox-schema</c>): só entram no conjunto esperado quando o
    /// operador declara explicitamente que a base de produção as tem (composição Academic com Billing:Sandbox ligado).
    /// </summary>
    private static readonly string[] BillingSandboxTableNames =
    [
        "billing_checkout_attempts", "billing_webhook_inbox", "billing_entitlements", "billing_subscription_state", "billing_lifetime_grants",
        "billing_review_cases", "billing_review_case_audit", "billing_dispute_holds", "billing_family_subscription_state"
    ];

    public static void Validate(SqlConnectionStringBuilder connection, string expectedDataSource, string expectedServerName,
        string expectedDatabase, string expectedPrincipal, SqlServerPreflightIdentity actual, bool billingSandboxExpected = false)
    {
        var expectedTables = billingSandboxExpected ? new HashSet<string>(ExpectedTableNames.Concat(BillingSandboxTableNames), StringComparer.Ordinal) : ExpectedTableNames;
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(actual);
        if (string.IsNullOrWhiteSpace(expectedDataSource)
            || string.IsNullOrWhiteSpace(expectedServerName)
            || string.IsNullOrWhiteSpace(expectedDatabase)
            || string.IsNullOrWhiteSpace(expectedPrincipal)
            || !string.Equals(connection.DataSource, expectedDataSource, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(connection.InitialCatalog, expectedDatabase, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actual.ServerName, expectedServerName, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actual.DatabaseName, expectedDatabase, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actual.PrincipalName, expectedPrincipal, StringComparison.OrdinalIgnoreCase)
            || actual.CompatibilityLevel != 170
            || !actual.MigrationIds.ToHashSet(StringComparer.Ordinal).SetEquals(ExpectedMigrationIds)
            || !actual.TableNames.ToHashSet(StringComparer.Ordinal).SetEquals(expectedTables)
            || actual.EfMigrationIds is null
            || !actual.EfMigrationIds.ToHashSet(StringComparer.Ordinal).SetEquals(ExpectedEfMigrationIds))
            throw new InvalidOperationException("The SQL Server target identity or schema does not match the expected deployment.");
    }
}
