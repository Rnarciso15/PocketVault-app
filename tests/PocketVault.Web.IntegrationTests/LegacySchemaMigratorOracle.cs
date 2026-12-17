// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;

using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Cópia congelada do migrator escrito à mão (master 38198439), mantida só como oráculo de compatibilidade do baseline
/// EF (ADR-0076). Não é usada pelo produto. Remover quando o baseline deixar de precisar de prova contra o DDL antigo.
/// </summary>

internal sealed class LegacySchemaMigratorOracle
{
    private readonly SqlServerConnectionProvider _provider;

    public LegacySchemaMigratorOracle(SqlServerConnectionProvider provider) => _provider = provider ?? throw new ArgumentNullException(nameof(provider));

    private sealed record SqlServerSchemaMigration(string Id, string Script);

    private const string EmailVerificationContractMigrationId = "20261104_account_email_verification_contract";
    private static readonly HashSet<string> CompatiblePhase5MigrationIds = new(StringComparer.Ordinal)
    {
        "20261102_account_email_tokens",
        "20261102_transactional_email_outbox"
    };

    private static readonly SqlServerSchemaMigration[] Migrations =
    {
        new("20260920_w2a_auth", @"
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'web_schema_migrations')
BEGIN
    CREATE TABLE web_schema_migrations (migration_id nvarchar(200) PRIMARY KEY, applied_utc datetimeoffset NOT NULL);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'accounts')
BEGIN
    CREATE TABLE accounts (account_id uniqueidentifier PRIMARY KEY, display_name nvarchar(128) NOT NULL CHECK(LEN(display_name) BETWEEN 1 AND 128), status smallint NOT NULL CHECK(status IN (1,2)));
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'vaults')
BEGIN
    CREATE TABLE vaults (vault_id uniqueidentifier PRIMARY KEY);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'vault_memberships')
BEGIN
    CREATE TABLE vault_memberships (account_id uniqueidentifier NOT NULL, vault_id uniqueidentifier NOT NULL, role smallint NOT NULL CHECK(role IN (1,2)), CONSTRAINT PK_vault_memberships PRIMARY KEY(account_id, vault_id));
    ALTER TABLE vault_memberships ADD CONSTRAINT FK_vault_memberships_accounts FOREIGN KEY(account_id) REFERENCES accounts(account_id);
    ALTER TABLE vault_memberships ADD CONSTRAINT FK_vault_memberships_vaults FOREIGN KEY(vault_id) REFERENCES vaults(vault_id);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'web_sessions')
BEGIN
    CREATE TABLE web_sessions (token_hash varbinary(32) PRIMARY KEY CHECK(DATALENGTH(token_hash)=32), account_id uniqueidentifier NOT NULL, created_utc datetimeoffset NOT NULL, expires_utc datetimeoffset NOT NULL, revoked_utc datetimeoffset NULL, CHECK(expires_utc>created_utc));
    CREATE INDEX ix_web_sessions_account ON web_sessions(account_id);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'bootstrap_state')
BEGIN
    CREATE TABLE bootstrap_state (singleton bit PRIMARY KEY DEFAULT 1 CHECK(singleton=1), consumed_utc datetimeoffset NULL);
    IF NOT EXISTS (SELECT 1 FROM bootstrap_state WHERE singleton = 1)
        INSERT INTO bootstrap_state(singleton) VALUES (1);
END
" ),
        new("20260921_w2b_encrypted_records", @"
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'encrypted_vault_records')
BEGIN
    CREATE TABLE encrypted_vault_records (
        vault_id uniqueidentifier NOT NULL,
        record_type smallint NOT NULL,
        record_id uniqueidentifier NOT NULL,
        revision bigint NOT NULL,
        envelope varbinary(max) NULL,
        is_deleted bit NOT NULL DEFAULT 0,
        updated_utc datetimeoffset NOT NULL,
        CONSTRAINT PK_encrypted_vault_records PRIMARY KEY (vault_id, record_type, record_id),
        CHECK(record_type IN (1,2,3)), CHECK(revision BETWEEN 1 AND 4611686018427387904),
        CHECK((is_deleted=1 AND envelope IS NULL) OR (is_deleted=0 AND envelope IS NOT NULL AND DATALENGTH(envelope) BETWEEN 1 AND 1048704))
    );
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'vault_state')
BEGIN
    CREATE TABLE vault_state (vault_id uniqueidentifier PRIMARY KEY, store_version bigint NOT NULL CHECK(store_version>=0));
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'vault_changes')
BEGIN
    CREATE TABLE vault_changes (
        vault_id uniqueidentifier NOT NULL,
        store_version bigint NOT NULL CHECK(store_version BETWEEN 1 AND 4611686018427387904),
        record_type smallint NOT NULL CHECK(record_type IN (1,2,3)),
        record_id uniqueidentifier NOT NULL,
        revision bigint NOT NULL CHECK(revision BETWEEN 1 AND 4611686018427387904),
        is_deleted bit NOT NULL,
        envelope varbinary(max) NULL
    );
    CREATE INDEX ix_vault_changes_store ON vault_changes(vault_id, store_version);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'vault_sync_snapshots')
BEGIN
    CREATE TABLE vault_sync_snapshots (snapshot_id uniqueidentifier PRIMARY KEY, vault_id uniqueidentifier NOT NULL, store_version bigint NOT NULL, expires_utc datetimeoffset NOT NULL);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'vault_sync_snapshot_records')
BEGIN
    CREATE TABLE vault_sync_snapshot_records (snapshot_id uniqueidentifier NOT NULL, record_type smallint NOT NULL, record_id uniqueidentifier NOT NULL, revision bigint NOT NULL, envelope varbinary(max) NULL);
    CREATE INDEX ix_vault_sync_snapshot_records ON vault_sync_snapshot_records(snapshot_id, record_type, record_id);
END
" ),
        new("20261011_admin_identity", @"
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'admin_principals')
BEGIN
    CREATE TABLE admin_principals (
      administrator_id uniqueidentifier PRIMARY KEY,
      login_normalized nvarchar(128) NOT NULL UNIQUE,
      password_hash nvarchar(2048) NOT NULL,
      totp_secret_protected varbinary(max) NOT NULL,
      permissions int NOT NULL,
      last_totp_step bigint NOT NULL DEFAULT -1,
      failed_attempts int NOT NULL DEFAULT 0,
      locked_until_utc datetimeoffset NULL,
      created_utc datetimeoffset NOT NULL,
      updated_utc datetimeoffset NOT NULL
    );
    ALTER TABLE admin_principals ADD CONSTRAINT chk_login_len CHECK (LEN(login_normalized) BETWEEN 3 AND 128);
    ALTER TABLE admin_principals ADD CONSTRAINT chk_password_hash_len CHECK (LEN(password_hash) BETWEEN 20 AND 2048);
    ALTER TABLE admin_principals ADD CONSTRAINT chk_permissions_range CHECK (permissions BETWEEN 1 AND 63);
    ALTER TABLE admin_principals ADD CONSTRAINT chk_failed_attempts CHECK (failed_attempts BETWEEN 0 AND 5);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'admin_sessions')
BEGIN
    CREATE TABLE admin_sessions (
      token_hash varbinary(32) PRIMARY KEY,
      administrator_id uniqueidentifier NOT NULL,
      created_utc datetimeoffset NOT NULL,
      last_seen_utc datetimeoffset NOT NULL,
      expires_utc datetimeoffset NOT NULL,
      mfa_utc datetimeoffset NOT NULL,
      revoked_utc datetimeoffset NULL,
      CONSTRAINT FK_admin_sessions_principal FOREIGN KEY(administrator_id) REFERENCES admin_principals(administrator_id)
    );
    CREATE INDEX ix_admin_sessions_principal ON admin_sessions(administrator_id);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'admin_auth_audit')
BEGIN
    CREATE TABLE admin_auth_audit (
      audit_id uniqueidentifier PRIMARY KEY,
      administrator_id uniqueidentifier NULL,
      event_type nvarchar(200) NOT NULL,
      at_utc datetimeoffset NOT NULL,
      correlation_id uniqueidentifier NOT NULL DEFAULT NEWID(),
      operator_hash varbinary(32) NULL,
      reason_hash varbinary(32) NULL
    );
    ALTER TABLE admin_auth_audit ADD CONSTRAINT FK_admin_auth_audit_principal FOREIGN KEY(administrator_id) REFERENCES admin_principals(administrator_id);
    CREATE INDEX ix_admin_auth_audit_principal ON admin_auth_audit(administrator_id, at_utc);
    EXEC('CREATE TRIGGER trg_admin_auth_audit_immutable ON admin_auth_audit AFTER UPDATE, DELETE AS BEGIN RAISERROR(''Administrative authentication audit is immutable'',16,1); ROLLBACK TRANSACTION; END');
END
" )
        ,new("20261019_web_runtime_tables", @"
CREATE TABLE passkey_credentials (credential_id varbinary(1024) PRIMARY KEY CHECK(DATALENGTH(credential_id) BETWEEN 1 AND 1024), account_id uniqueidentifier NOT NULL REFERENCES accounts(account_id), public_key varbinary(max) NOT NULL CHECK(DATALENGTH(public_key) BETWEEN 1 AND 65536), user_handle varbinary(128) NOT NULL CHECK(DATALENGTH(user_handle) BETWEEN 1 AND 128), sign_count bigint NOT NULL CHECK(sign_count >= 0), credential_type nvarchar(64) NOT NULL, created_utc datetimeoffset NOT NULL);
CREATE TABLE webauthn_challenges (challenge_id uniqueidentifier PRIMARY KEY, challenge varbinary(1024) NOT NULL UNIQUE CHECK(DATALENGTH(challenge) BETWEEN 1 AND 1024), purpose smallint NOT NULL CHECK(purpose IN (1,2,3)), options_json nvarchar(max) NOT NULL CHECK(ISJSON(options_json)=1), account_id uniqueidentifier NULL REFERENCES accounts(account_id), expires_utc datetimeoffset NOT NULL, consumed_utc datetimeoffset NULL);
CREATE INDEX ix_challenges_expiry ON webauthn_challenges(expires_utc);
CREATE TABLE totp_credentials (account_id uniqueidentifier PRIMARY KEY REFERENCES accounts(account_id), secret_protected varbinary(1024) NOT NULL CHECK(DATALENGTH(secret_protected) BETWEEN 1 AND 1024), confirmed_utc datetimeoffset NOT NULL, last_step bigint NOT NULL CHECK(last_step>=0), failed_attempts int NOT NULL DEFAULT 0 CHECK(failed_attempts>=0), locked_until datetimeoffset NULL);
CREATE TABLE totp_enrollments (enrollment_id uniqueidentifier PRIMARY KEY, account_id uniqueidentifier NULL REFERENCES accounts(account_id), secret_protected varbinary(1024) NOT NULL CHECK(DATALENGTH(secret_protected) BETWEEN 1 AND 1024), expires_utc datetimeoffset NOT NULL, consumed_utc datetimeoffset NULL);
CREATE INDEX ix_totp_enrollments_account ON totp_enrollments(account_id, expires_utc);
CREATE TABLE vault_headers (vault_id uniqueidentifier PRIMARY KEY REFERENCES vaults(vault_id), format_version smallint NOT NULL CHECK(format_version BETWEEN 1 AND 255), schema_version bigint NOT NULL CHECK(schema_version BETWEEN 1 AND 4294967295), kdf_algorithm smallint NOT NULL CHECK(kdf_algorithm BETWEEN 1 AND 255), kdf_memory_kib int NOT NULL CHECK(kdf_memory_kib>=1), kdf_iterations int NOT NULL CHECK(kdf_iterations>=1), kdf_parallelism int NOT NULL CHECK(kdf_parallelism>=1), salt varbinary(16) NOT NULL CHECK(DATALENGTH(salt)=16), vault_key_id uniqueidentifier NOT NULL, wrapped_vault_key varbinary(1024) NOT NULL CHECK(DATALENGTH(wrapped_vault_key) BETWEEN 1 AND 1024), created_utc datetimeoffset NOT NULL);
CREATE TABLE document_contents (vault_id uniqueidentifier NOT NULL REFERENCES vaults(vault_id), content_id uniqueidentifier NOT NULL, state smallint NOT NULL CHECK(state IN (1,2,3)), total_chunks int NOT NULL CHECK(total_chunks BETWEEN 1 AND 250), total_plaintext_bytes bigint NOT NULL CHECK(total_plaintext_bytes BETWEEN 1 AND 262144000), ciphertext_bytes bigint NULL CHECK(ciphertext_bytes IS NULL OR ciphertext_bytes >= 1), header varbinary(1024) NULL CHECK(header IS NULL OR DATALENGTH(header) BETWEEN 1 AND 1024), created_utc datetimeoffset NOT NULL, committed_utc datetimeoffset NULL, cleanup_attempted_utc datetimeoffset NULL, CONSTRAINT PK_document_contents PRIMARY KEY(vault_id,content_id), CHECK((state<>2 OR (header IS NOT NULL AND committed_utc IS NOT NULL AND ciphertext_bytes IS NOT NULL)) AND (state=2 OR (header IS NULL AND committed_utc IS NULL AND ciphertext_bytes IS NULL))));
CREATE INDEX ix_document_contents_state ON document_contents(state, created_utc);
CREATE TABLE write_idempotency (vault_id uniqueidentifier NOT NULL REFERENCES vaults(vault_id), idempotency_key uniqueidentifier NOT NULL, request_hash varbinary(32) NOT NULL CHECK(DATALENGTH(request_hash)=32), response_status smallint NOT NULL CHECK(response_status=0 OR response_status BETWEEN 100 AND 599), response_body varbinary(4096) NULL, created_utc datetimeoffset NOT NULL, CONSTRAINT PK_write_idempotency PRIMARY KEY(vault_id,idempotency_key));
CREATE INDEX ix_write_idempotency_created ON write_idempotency(created_utc);
CREATE TABLE extension_grants (grant_id uniqueidentifier PRIMARY KEY, account_id uniqueidentifier NOT NULL REFERENCES accounts(account_id), client_id nvarchar(128) NOT NULL, scope nvarchar(512) NOT NULL CHECK(scope=N'vault.read'), created_utc datetimeoffset NOT NULL, revoked_utc datetimeoffset NULL, incarnation uniqueidentifier NOT NULL DEFAULT NEWID());
CREATE UNIQUE INDEX ux_extension_grants_active_account_client_scope ON extension_grants(account_id,client_id,scope) WHERE revoked_utc IS NULL;
CREATE TABLE extension_auth_transactions (transaction_id uniqueidentifier PRIMARY KEY, client_id nvarchar(128) NOT NULL, redirect_uri nvarchar(2048) NOT NULL, state nvarchar(512) NOT NULL, challenge nvarchar(256) NOT NULL, scope nvarchar(512) NOT NULL CHECK(scope=N'vault.read'), account_id uniqueidentifier NULL REFERENCES accounts(account_id), expires_utc datetimeoffset NOT NULL, consumed_utc datetimeoffset NULL);
CREATE INDEX ix_extension_transactions_expiry ON extension_auth_transactions(expires_utc);
CREATE TABLE extension_authorization_codes (code_hash varbinary(32) PRIMARY KEY CHECK(DATALENGTH(code_hash)=32), grant_id uniqueidentifier NOT NULL REFERENCES extension_grants(grant_id), client_id nvarchar(128) NOT NULL, redirect_uri nvarchar(2048) NOT NULL, challenge nvarchar(256) NOT NULL, scope nvarchar(512) NOT NULL CHECK(scope=N'vault.read'), expires_utc datetimeoffset NOT NULL, consumed_utc datetimeoffset NULL, incarnation uniqueidentifier NOT NULL);
CREATE TABLE extension_access_tokens (token_hash varbinary(32) PRIMARY KEY CHECK(DATALENGTH(token_hash)=32), grant_id uniqueidentifier NOT NULL REFERENCES extension_grants(grant_id), expires_utc datetimeoffset NOT NULL, revoked_utc datetimeoffset NULL, created_utc datetimeoffset NOT NULL, incarnation uniqueidentifier NOT NULL);
CREATE TABLE desktop_clients (client_id uniqueidentifier PRIMARY KEY, account_id uniqueidentifier NOT NULL REFERENCES accounts(account_id), vault_id uniqueidentifier NOT NULL REFERENCES vaults(vault_id), display_name nvarchar(128) NOT NULL CHECK(LEN(display_name) BETWEEN 1 AND 128), token_hash varbinary(32) NOT NULL UNIQUE CHECK(DATALENGTH(token_hash)=32), created_utc datetimeoffset NOT NULL, expires_utc datetimeoffset NOT NULL, revoked_utc datetimeoffset NULL, CHECK(expires_utc>created_utc));
CREATE INDEX ix_desktop_clients_account ON desktop_clients(account_id,revoked_utc);
" )
        ,new("20261019_commercial_catalog", @"
CREATE TABLE commercial_catalog_versions (version bigint PRIMARY KEY CHECK(version>0), payload nvarchar(max) NOT NULL CHECK(ISJSON(payload)=1), administrator_id uniqueidentifier NOT NULL, published_utc datetimeoffset NOT NULL, reason nvarchar(2048) NOT NULL);
ALTER TABLE commercial_catalog_versions ADD CONSTRAINT CK_commercial_catalog_payload_version CHECK(JSON_VALUE(payload,'$.Version') IS NOT NULL AND TRY_CONVERT(bigint,JSON_VALUE(payload,'$.Version'))=version);
CREATE TABLE commercial_catalog_active (singleton bit PRIMARY KEY CHECK(singleton=1), revision bigint NOT NULL CHECK(revision>=0), version bigint NULL REFERENCES commercial_catalog_versions(version));
INSERT INTO commercial_catalog_active(singleton,revision,version) VALUES(1,0,NULL);
CREATE TABLE commercial_catalog_drafts (id uniqueidentifier PRIMARY KEY, revision bigint NOT NULL CHECK(revision>0), base_version bigint NULL REFERENCES commercial_catalog_versions(version), payload nvarchar(max) NOT NULL CHECK(ISJSON(payload)=1), administrator_id uniqueidentifier NOT NULL, updated_utc datetimeoffset NOT NULL, published_version bigint NULL REFERENCES commercial_catalog_versions(version));
CREATE TABLE commercial_catalog_audit (id uniqueidentifier PRIMARY KEY, operation nvarchar(128) NOT NULL, administrator_id uniqueidentifier NOT NULL, at_utc datetimeoffset NOT NULL, previous_version bigint NULL, new_version bigint NULL, before_payload nvarchar(max) NULL CHECK(before_payload IS NULL OR ISJSON(before_payload)=1), after_payload nvarchar(max) NULL CHECK(after_payload IS NULL OR ISJSON(after_payload)=1), reason nvarchar(2048) NOT NULL, correlation_id uniqueidentifier NOT NULL, operation_id uniqueidentifier NOT NULL, result nvarchar(32) NOT NULL, request_hash nvarchar(128) NOT NULL, result_payload nvarchar(max) NULL CHECK(result_payload IS NULL OR ISJSON(result_payload)=1));
CREATE UNIQUE INDEX commercial_operation_success ON commercial_catalog_audit(operation_id) WHERE result=N'Success';
CREATE INDEX commercial_audit_history ON commercial_catalog_audit(at_utc,id);
EXEC('CREATE TRIGGER trg_commercial_versions_immutable ON commercial_catalog_versions AFTER UPDATE, DELETE AS BEGIN RAISERROR(''Published commercial history is immutable'',16,1); ROLLBACK TRANSACTION; END');
EXEC('CREATE TRIGGER trg_commercial_audit_immutable ON commercial_catalog_audit AFTER UPDATE, DELETE AS BEGIN RAISERROR(''Commercial audit history is immutable'',16,1); ROLLBACK TRANSACTION; END');
" )
        ,new("20261019_account_credentials", @"
ALTER TABLE accounts ADD email_normalized nvarchar(320) NULL, password_hash nvarchar(2048) NULL;
EXEC(N'ALTER TABLE accounts ADD CONSTRAINT CK_accounts_credentials_pair CHECK((email_normalized IS NULL AND password_hash IS NULL) OR (email_normalized IS NOT NULL AND password_hash IS NOT NULL))');
EXEC(N'CREATE UNIQUE INDEX ux_accounts_email_normalized ON accounts(email_normalized) WHERE email_normalized IS NOT NULL');
ALTER TABLE totp_enrollments ADD registration_id uniqueidentifier NULL;
CREATE TABLE pending_account_registrations (
    registration_id uniqueidentifier PRIMARY KEY,
    account_id uniqueidentifier NOT NULL UNIQUE,
    email_normalized nvarchar(320) NOT NULL CHECK(LEN(email_normalized) BETWEEN 3 AND 320),
    password_hash nvarchar(2048) NOT NULL CHECK(LEN(password_hash) BETWEEN 20 AND 2048),
    created_utc datetimeoffset NOT NULL,
    expires_utc datetimeoffset NOT NULL,
    consumed_utc datetimeoffset NULL,
    CHECK(expires_utc>created_utc)
);
EXEC(N'CREATE UNIQUE INDEX ux_pending_account_email_active ON pending_account_registrations(email_normalized) WHERE consumed_utc IS NULL');
EXEC(N'ALTER TABLE totp_enrollments ADD CONSTRAINT FK_totp_enrollments_pending_registration FOREIGN KEY(registration_id) REFERENCES pending_account_registrations(registration_id)');
EXEC(N'CREATE UNIQUE INDEX ux_totp_enrollments_registration ON totp_enrollments(registration_id) WHERE registration_id IS NOT NULL');
CREATE TABLE account_login_challenges (
    challenge_id uniqueidentifier PRIMARY KEY,
    account_id uniqueidentifier NOT NULL REFERENCES accounts(account_id),
    created_utc datetimeoffset NOT NULL,
    expires_utc datetimeoffset NOT NULL,
    consumed_utc datetimeoffset NULL,
    CHECK(expires_utc>created_utc)
);
CREATE INDEX ix_account_login_challenges_expiry ON account_login_challenges(expires_utc);
" )
        ,new("20261019_passkey_identity_data", @"
ALTER TABLE passkey_credentials ADD identity_passkey_json nvarchar(max) NULL;
EXEC(N'ALTER TABLE passkey_credentials ADD CONSTRAINT CK_passkey_identity_json CHECK(identity_passkey_json IS NULL OR ISJSON(identity_passkey_json)=1)');
" )
        ,new("20261021_account_recovery_codes", @"
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'account_recovery_codes')
BEGIN
    CREATE TABLE account_recovery_codes (
        account_id uniqueidentifier NOT NULL REFERENCES accounts(account_id),
        code_hash varbinary(32) NOT NULL CHECK(DATALENGTH(code_hash)=32),
        created_utc datetimeoffset NOT NULL,
        consumed_utc datetimeoffset NULL,
        CONSTRAINT PK_account_recovery_codes PRIMARY KEY(account_id, code_hash)
    );
    CREATE INDEX ix_account_recovery_codes_active ON account_recovery_codes(account_id, consumed_utc);
END
" ),
        new("20261023_feedback_support", @"
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name='feedback_submissions')
BEGIN
    CREATE TABLE feedback_submissions (
        id uniqueidentifier PRIMARY KEY,
        kind nvarchar(16) NOT NULL CHECK(kind IN ('feedback','support')),
        category nvarchar(16) NOT NULL CHECK(category IN ('problem','suggestion','experience','technical','account','privacy','other')),
        status nvarchar(16) NOT NULL CHECK(status IN ('new','reviewing','resolved')),
        created_utc datetimeoffset NOT NULL,
        comment nvarchar(4000) NOT NULL CHECK(LEN(comment) BETWEEN 1 AND 4000),
        rating int NULL CHECK(rating BETWEEN 1 AND 5),
        display_name nvarchar(80) NULL,
        email nvarchar(254) NULL,
        subject nvarchar(160) NULL,
        consent_publish bit NOT NULL DEFAULT 0,
        consent_name bit NOT NULL DEFAULT 0,
        published bit NOT NULL DEFAULT 0,
        usability int NULL CHECK(usability BETWEEN 1 AND 5),
        performance int NULL CHECK(performance BETWEEN 1 AND 5),
        design int NULL CHECK(design BETWEEN 1 AND 5),
        features int NULL CHECK(features BETWEEN 1 AND 5),
        value_rating int NULL CHECK(value_rating BETWEEN 1 AND 5),
        support_rating int NULL CHECK(support_rating BETWEEN 1 AND 5),
        recommendation int NULL CHECK(recommendation BETWEEN 0 AND 10),
        used_support bit NOT NULL,
        value_context nvarchar(16) NOT NULL CHECK(value_context IN ('free','paid','not-applicable')),
        plan_name nvarchar(20) NULL CHECK(plan_name IN ('free','lifetime-local','pro-cloud')),
        app_version nvarchar(40) NULL,
        platform nvarchar(16) NULL CHECK(platform IN ('desktop','web')),
        withdrawal_hash varbinary(32) NULL CHECK(DATALENGTH(withdrawal_hash)=32),
        withdrawn_utc datetimeoffset NULL,
        privacy_notice_version nvarchar(40) NOT NULL,
        CHECK(published=0 OR (kind='feedback' AND consent_publish=1 AND withdrawn_utc IS NULL AND withdrawal_hash IS NOT NULL)),
        CHECK(consent_name=0 OR (consent_publish=1 AND display_name IS NOT NULL)),
        CHECK(support_rating IS NULL OR used_support=1),
        CHECK(value_rating IS NULL OR value_context<>'not-applicable'),
        CHECK(kind<>'support' OR (email IS NOT NULL AND subject IS NOT NULL AND consent_publish=0 AND published=0))
    );
    CREATE INDEX ix_feedback_period ON feedback_submissions(created_utc,kind) INCLUDE(status,rating,category);
    CREATE INDEX ix_feedback_queue ON feedback_submissions(kind,status,created_utc);
    CREATE INDEX ix_feedback_context ON feedback_submissions(plan_name,app_version,created_utc);
END
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name='feedback_admin_audit')
BEGIN
    CREATE TABLE feedback_admin_audit (
        audit_id uniqueidentifier PRIMARY KEY,
        submission_id uniqueidentifier NOT NULL,
        administrator_id uniqueidentifier NOT NULL,
        action nvarchar(32) NOT NULL,
        at_utc datetimeoffset NOT NULL
    );
    CREATE INDEX ix_feedback_admin_audit_at ON feedback_admin_audit(at_utc);
END
" )
        ,new("20261025_snapshot_record_cascade", @"
DECLARE @lock_count bigint;
SELECT TOP (1) @lock_count=1 FROM dbo.vault_sync_snapshots WITH (TABLOCKX,HOLDLOCK);
SELECT TOP (1) @lock_count=1 FROM dbo.vault_sync_snapshot_records WITH (TABLOCKX,HOLDLOCK);

DECLARE @orphan_count bigint;
SELECT @orphan_count=COUNT_BIG(*)
FROM dbo.vault_sync_snapshot_records AS records
WHERE NOT EXISTS (SELECT 1 FROM dbo.vault_sync_snapshots AS snapshots WHERE snapshots.snapshot_id=records.snapshot_id);

DECLARE @deleted_count bigint;
DELETE records
FROM dbo.vault_sync_snapshot_records AS records
WHERE NOT EXISTS (SELECT 1 FROM dbo.vault_sync_snapshots AS snapshots WHERE snapshots.snapshot_id=records.snapshot_id);
SET @deleted_count=ROWCOUNT_BIG();
IF @deleted_count<>@orphan_count THROW 51000, 'Snapshot orphan cleanup count did not match.', 1;

IF EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name=N'FK_vault_sync_snapshot_records_snapshots'
      AND (parent_object_id<>OBJECT_ID(N'dbo.vault_sync_snapshot_records')
        OR referenced_object_id<>OBJECT_ID(N'dbo.vault_sync_snapshots')
        OR delete_referential_action<>1 OR is_disabled=1 OR is_not_trusted=1
        OR (SELECT COUNT_BIG(*) FROM sys.foreign_key_columns WHERE constraint_object_id=sys.foreign_keys.object_id)<>1
        OR NOT EXISTS (
            SELECT 1 FROM sys.foreign_key_columns AS columns
            JOIN sys.columns AS record_columns ON record_columns.object_id=sys.foreign_keys.parent_object_id
                AND record_columns.column_id=columns.parent_column_id
            JOIN sys.columns AS snapshot_columns ON snapshot_columns.object_id=sys.foreign_keys.referenced_object_id
                AND snapshot_columns.column_id=columns.referenced_column_id
            WHERE columns.constraint_object_id=sys.foreign_keys.object_id
              AND record_columns.name=N'snapshot_id' AND snapshot_columns.name=N'snapshot_id'
        ))
)
    THROW 51001, 'Snapshot record foreign key has an unexpected definition.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name=N'FK_vault_sync_snapshot_records_snapshots')
BEGIN
    ALTER TABLE dbo.vault_sync_snapshot_records WITH CHECK ADD CONSTRAINT FK_vault_sync_snapshot_records_snapshots
        FOREIGN KEY(snapshot_id) REFERENCES dbo.vault_sync_snapshots(snapshot_id) ON DELETE CASCADE;
END
ALTER TABLE dbo.vault_sync_snapshot_records WITH CHECK CHECK CONSTRAINT FK_vault_sync_snapshot_records_snapshots;
" )
        ,new("20261023_cloud_quota_reservations", @"
IF OBJECT_ID(N'dbo.cloud_quota_reservations', N'U') IS NULL
BEGIN
    CREATE TABLE cloud_quota_reservations (
        account_id uniqueidentifier NOT NULL REFERENCES accounts(account_id),
        vault_id uniqueidentifier NOT NULL REFERENCES vaults(vault_id),
        reservation_id uniqueidentifier NOT NULL,
        reserved_bytes bigint NOT NULL CONSTRAINT CK_cloud_quota_reservations_bytes CHECK(reserved_bytes > 0),
        created_utc datetimeoffset NOT NULL,
        expires_utc datetimeoffset NOT NULL,
        CONSTRAINT PK_cloud_quota_reservations PRIMARY KEY(account_id,vault_id,reservation_id),
        CONSTRAINT CK_cloud_quota_reservations_expiry CHECK(expires_utc > created_utc)
    );
    CREATE INDEX ix_cloud_quota_reservations_account_expiry ON cloud_quota_reservations(account_id,expires_utc);
    CREATE INDEX ix_cloud_quota_reservations_vault_id ON cloud_quota_reservations(vault_id,reservation_id);
END
ELSE IF COL_LENGTH(N'dbo.cloud_quota_reservations', N'account_id') IS NULL
    OR COL_LENGTH(N'dbo.cloud_quota_reservations', N'vault_id') IS NULL
    OR COL_LENGTH(N'dbo.cloud_quota_reservations', N'reservation_id') IS NULL
    OR COL_LENGTH(N'dbo.cloud_quota_reservations', N'reserved_bytes') IS NULL
    OR COL_LENGTH(N'dbo.cloud_quota_reservations', N'created_utc') IS NULL
    OR COL_LENGTH(N'dbo.cloud_quota_reservations', N'expires_utc') IS NULL
    OR NOT EXISTS(SELECT 1 FROM sys.key_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND k.type='PK' AND k.name=N'PK_cloud_quota_reservations'
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=k.parent_object_id AND ic.index_id=k.unique_index_id AND ic.key_ordinal>0)=N'account_id,vault_id,reservation_id')
    OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations')) <> 2
    OR NOT EXISTS(SELECT 1 FROM sys.foreign_key_columns f JOIN sys.foreign_keys k ON k.object_id=f.constraint_object_id JOIN sys.columns p ON p.object_id=f.parent_object_id AND p.column_id=f.parent_column_id JOIN sys.columns r ON r.object_id=f.referenced_object_id AND r.column_id=f.referenced_column_id WHERE f.parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND p.name=N'account_id' AND f.referenced_object_id=OBJECT_ID(N'dbo.accounts') AND r.name=N'account_id')
    OR NOT EXISTS(SELECT 1 FROM sys.foreign_key_columns f JOIN sys.columns p ON p.object_id=f.parent_object_id AND p.column_id=f.parent_column_id JOIN sys.columns r ON r.object_id=f.referenced_object_id AND r.column_id=f.referenced_column_id WHERE f.parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND p.name=N'vault_id' AND f.referenced_object_id=OBJECT_ID(N'dbo.vaults') AND r.name=N'vault_id')
    OR (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations')) <> 2
    OR NOT EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND name=N'CK_cloud_quota_reservations_bytes' AND is_disabled=0 AND is_not_trusted=0 AND LOWER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(definition,N'[',N''),N']',N''),N' ',N''),N'(',N''),N')',N''),NCHAR(9),N''))=N'reserved_bytes>0')
    OR NOT EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND name=N'CK_cloud_quota_reservations_expiry' AND is_disabled=0 AND is_not_trusted=0 AND LOWER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(definition,N'[',N''),N']',N''),N' ',N''),N'(',N''),N')',N''),NCHAR(9),N''))=N'expires_utc>created_utc')
    OR EXISTS(SELECT 1 FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND
        ((c.name IN(N'account_id',N'vault_id',N'reservation_id') AND (c.system_type_id<>36 OR c.is_nullable<>0)) OR
         (c.name=N'reserved_bytes' AND (c.system_type_id<>127 OR c.is_nullable<>0)) OR
         (c.name IN(N'created_utc',N'expires_utc') AND (c.system_type_id<>43 OR c.is_nullable<>0))))
    OR (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND name IN(N'account_id',N'vault_id',N'reservation_id',N'reserved_bytes',N'created_utc',N'expires_utc'))<>6
    OR NOT EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND i.name=N'ix_cloud_quota_reservations_account_expiry' AND i.is_disabled=0 AND i.is_hypothetical=0 AND i.is_unique=0 AND i.has_filter=0 AND
        (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'account_id,expires_utc')
    OR NOT EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.cloud_quota_reservations') AND i.name=N'ix_cloud_quota_reservations_vault_id' AND i.is_disabled=0 AND i.is_hypothetical=0 AND i.is_unique=0 AND i.has_filter=0 AND
        (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'vault_id,reservation_id')
BEGIN
    ;THROW 51000, 'The existing cloud quota reservation schema is incompatible.', 1;
END;
" )
        ,new("20261024_document_upload_activity", @"
IF COL_LENGTH(N'dbo.document_contents', N'last_activity_utc') IS NULL
BEGIN
    EXEC sys.sp_executesql N'ALTER TABLE dbo.document_contents ADD last_activity_utc datetimeoffset NULL;';
    EXEC sys.sp_executesql N'UPDATE dbo.document_contents SET last_activity_utc=created_utc WHERE last_activity_utc IS NULL;';
    EXEC sys.sp_executesql N'ALTER TABLE dbo.document_contents ALTER COLUMN last_activity_utc datetimeoffset NOT NULL;';
    EXEC sys.sp_executesql N'ALTER TABLE dbo.document_contents ADD CONSTRAINT DF_document_contents_last_activity_utc DEFAULT(SYSDATETIMEOFFSET()) FOR last_activity_utc;';
END
ELSE IF COL_LENGTH(N'dbo.document_contents', N'created_utc') IS NULL
    OR NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'last_activity_utc' AND system_type_id=43 AND is_nullable=0)
    OR NOT EXISTS(SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.document_contents') AND c.name=N'last_activity_utc')
BEGIN
    ;THROW 51001, 'The existing document upload activity schema is incompatible.', 1;
END;

IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'ix_document_contents_upload_activity')
    EXEC sys.sp_executesql N'CREATE INDEX ix_document_contents_upload_activity ON dbo.document_contents(state,last_activity_utc) INCLUDE(vault_id,content_id,cleanup_attempted_utc);';
ELSE IF NOT EXISTS(
    SELECT 1 FROM sys.index_columns i
    JOIN sys.columns c ON c.object_id=i.object_id AND c.column_id=i.column_id
    WHERE i.object_id=OBJECT_ID(N'dbo.document_contents') AND i.index_id=INDEXPROPERTY(OBJECT_ID(N'dbo.document_contents'),N'ix_document_contents_upload_activity','IndexID')
      AND i.key_ordinal=1 AND c.name=N'state'
) OR NOT EXISTS(
    SELECT 1 FROM sys.index_columns i
    JOIN sys.columns c ON c.object_id=i.object_id AND c.column_id=i.column_id
    WHERE i.object_id=OBJECT_ID(N'dbo.document_contents') AND i.index_id=INDEXPROPERTY(OBJECT_ID(N'dbo.document_contents'),N'ix_document_contents_upload_activity','IndexID')
      AND i.key_ordinal=2 AND c.name=N'last_activity_utc'
)
    OR (SELECT COUNT(*) FROM sys.index_columns WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND index_id=INDEXPROPERTY(OBJECT_ID(N'dbo.document_contents'),N'ix_document_contents_upload_activity','IndexID') AND key_ordinal>0)<>2
    OR EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'ix_document_contents_upload_activity' AND (is_disabled=1 OR is_hypothetical=1 OR has_filter=1 OR is_unique=1))
    OR NOT EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.document_contents') AND i.name=N'ix_document_contents_upload_activity' AND
        (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY c.name) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.is_included_column=1)=N'cleanup_attempted_utc,content_id,vault_id')
BEGIN
    ;THROW 51002, 'The existing document upload activity index is incompatible.', 1;
END;
" )
        ,new("20261102_account_email_tokens", @"
IF COL_LENGTH(N'dbo.accounts',N'email_verified') IS NULL
    ALTER TABLE dbo.accounts ADD email_verified bit NOT NULL CONSTRAINT DF_accounts_email_verified DEFAULT(1) WITH VALUES;
IF OBJECT_ID(N'dbo.account_email_tokens',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.account_email_tokens(
        token_hash varbinary(32) NOT NULL CONSTRAINT PK_account_email_tokens PRIMARY KEY CHECK(DATALENGTH(token_hash)=32),
        account_id uniqueidentifier NOT NULL REFERENCES dbo.accounts(account_id),
        purpose varchar(16) NOT NULL CHECK(purpose IN('verify','reset','change-email')),
        email_at_issue nvarchar(320) NOT NULL,
        target_email nvarchar(320) NULL,
        created_utc datetimeoffset NOT NULL,
        expires_utc datetimeoffset NOT NULL,
        consumed_utc datetimeoffset NULL,
        CHECK(expires_utc>created_utc),
        CHECK((purpose='change-email' AND target_email IS NOT NULL) OR (purpose<>'change-email' AND target_email IS NULL))
    );
    CREATE INDEX ix_account_email_tokens_cooldown ON dbo.account_email_tokens(account_id,purpose,created_utc DESC);
    CREATE INDEX ix_account_email_tokens_expiry ON dbo.account_email_tokens(expires_utc);
END
" )
        ,new("20261102_transactional_email_outbox", @"
IF OBJECT_ID(N'dbo.transactional_email_outbox',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.transactional_email_outbox(
        message_id uniqueidentifier NOT NULL CONSTRAINT PK_transactional_email_outbox PRIMARY KEY,
        account_id uniqueidentifier NULL REFERENCES dbo.accounts(account_id),
        payload varbinary(max) NULL,
        state varchar(16) NOT NULL,
        attempts int NOT NULL CONSTRAINT DF_transactional_email_outbox_attempts DEFAULT(0),
        created_utc datetimeoffset NOT NULL,
        expires_utc datetimeoffset NOT NULL,
        next_attempt_utc datetimeoffset NOT NULL,
        lease_id uniqueidentifier NULL,
        lease_until_utc datetimeoffset NULL,
        completed_utc datetimeoffset NULL,
        failure_code varchar(32) NULL,
        CONSTRAINT CK_transactional_email_outbox_state CHECK(state='pending' OR state='processing' OR state='sent' OR state='failed'),
        CONSTRAINT CK_transactional_email_outbox_attempts CHECK(attempts>=0 AND attempts<=4),
        CONSTRAINT CK_transactional_email_outbox_payload CHECK((state='pending' OR state='processing') AND payload IS NOT NULL AND DATALENGTH(payload)<=65536 OR (state='sent' OR state='failed') AND payload IS NULL),
        CONSTRAINT CK_transactional_email_outbox_expiry CHECK(expires_utc>created_utc)
    );
    CREATE INDEX ix_transactional_email_outbox_due ON dbo.transactional_email_outbox(state,next_attempt_utc);
    CREATE INDEX ix_transactional_email_outbox_retention ON dbo.transactional_email_outbox(completed_utc);
END
" )
        ,new("20261103_desktop_account_auth", @"
IF OBJECT_ID(N'dbo.desktop_account_devices',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.desktop_account_devices(
        account_id uniqueidentifier NOT NULL REFERENCES dbo.accounts(account_id),
        device_id uniqueidentifier NOT NULL,
        device_name nvarchar(128) NOT NULL CHECK(LEN(device_name) BETWEEN 1 AND 128),
        token_hash varbinary(32) NOT NULL UNIQUE CHECK(DATALENGTH(token_hash)=32),
        created_utc datetimeoffset NOT NULL,
        expires_utc datetimeoffset NOT NULL,
        revoked_utc datetimeoffset NULL,
        CONSTRAINT PK_desktop_account_devices PRIMARY KEY(account_id,device_id),
        CHECK(expires_utc>created_utc)
    );
END
IF OBJECT_ID(N'dbo.desktop_account_authorization_codes',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.desktop_account_authorization_codes(
        code_hash varbinary(32) NOT NULL CONSTRAINT PK_desktop_account_authorization_codes PRIMARY KEY CHECK(DATALENGTH(code_hash)=32),
        account_id uniqueidentifier NOT NULL REFERENCES dbo.accounts(account_id),
        client_id nvarchar(128) NOT NULL,
        redirect_uri nvarchar(512) NOT NULL,
        state nvarchar(128) NOT NULL,
        challenge varchar(43) NOT NULL CHECK(LEN(challenge)=43),
        device_id uniqueidentifier NOT NULL,
        device_name nvarchar(128) NOT NULL CHECK(LEN(device_name) BETWEEN 1 AND 128),
        created_utc datetimeoffset NOT NULL,
        expires_utc datetimeoffset NOT NULL,
        consumed_utc datetimeoffset NULL,
        CHECK(expires_utc>created_utc)
    );
    CREATE INDEX ix_desktop_account_authorization_codes_expiry ON dbo.desktop_account_authorization_codes(expires_utc);
END
IF COL_LENGTH(N'dbo.desktop_clients',N'account_device_id') IS NULL
    ALTER TABLE dbo.desktop_clients ADD account_device_id uniqueidentifier NULL;
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name=N'FK_desktop_clients_account_device')
    ALTER TABLE dbo.desktop_clients ADD CONSTRAINT FK_desktop_clients_account_device
        FOREIGN KEY(account_id,account_device_id) REFERENCES dbo.desktop_account_devices(account_id,device_id);
" )
        ,new(EmailVerificationContractMigrationId, @"
DECLARE @default_name sysname;
DECLARE @default_definition nvarchar(max);
IF COL_LENGTH(N'dbo.accounts',N'email_verified') IS NULL
BEGIN
    ALTER TABLE dbo.accounts ADD email_verified bit NOT NULL CONSTRAINT DF_accounts_email_verified DEFAULT(0) WITH VALUES;
END
ELSE
BEGIN
    SELECT @default_name=d.name,@default_definition=REPLACE(REPLACE(REPLACE(REPLACE(d.definition,N'(',N''),N')',N''),N' ',N''),N'[',N'')
    FROM sys.default_constraints d
    JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
    WHERE d.parent_object_id=OBJECT_ID(N'dbo.accounts') AND c.name=N'email_verified';
    IF @default_definition IS NOT NULL AND @default_definition NOT IN(N'0',N'1')
    BEGIN
        THROW 51041, 'The email verification schema has an unsupported default.', 1;
    END;
    IF @default_name IS NOT NULL
    BEGIN
        DECLARE @drop_default_sql nvarchar(max)=N'ALTER TABLE dbo.accounts DROP CONSTRAINT '+QUOTENAME(@default_name);
        EXEC(@drop_default_sql);
    END;
    ALTER TABLE dbo.accounts ADD CONSTRAINT DF_accounts_email_verified DEFAULT(0) FOR email_verified;
END
" )
        ,new("20261105_account_email_verification_proofs", @"
IF OBJECT_ID(N'dbo.account_email_proofs',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.account_email_proofs(
        account_id uniqueidentifier NOT NULL,
        email_normalized nvarchar(320) NOT NULL,
        verification_event_id uniqueidentifier NOT NULL,
        method varchar(16) NOT NULL,
        confirmed_utc datetimeoffset NOT NULL,
        CONSTRAINT PK_account_email_proofs PRIMARY KEY(account_id),
        CONSTRAINT FK_account_email_proofs_account FOREIGN KEY(account_id) REFERENCES dbo.accounts(account_id),
        CONSTRAINT UQ_account_email_proofs_event UNIQUE(verification_event_id),
        CONSTRAINT CK_account_email_proofs_email_length CHECK(DATALENGTH(email_normalized)>=6 AND DATALENGTH(email_normalized)<=640),
        CONSTRAINT CK_account_email_proofs_method CHECK(method IN('verify','change-email'))
    );
END
" )
        ,new("20261105_authentication_revocation_epoch", @"
IF COL_LENGTH(N'dbo.accounts',N'auth_revoked_utc') IS NULL
    ALTER TABLE dbo.accounts ADD auth_revoked_utc datetimeoffset NULL;
IF COL_LENGTH(N'dbo.webauthn_challenges',N'created_utc') IS NULL
BEGIN
    DELETE FROM dbo.webauthn_challenges;
    ALTER TABLE dbo.webauthn_challenges ADD created_utc datetimeoffset NOT NULL;
END
" )
        // Catálogo canónico (consolidação 2026-11-04): o ID histórico da Cloud mantém-se e a migração é aditiva.
        // 20261019_web_runtime_tables NÃO foi alterada: bases que já a aplicaram nunca a reaplicam e as bases novas
        // obtêm estas colunas aqui.
        ,new("20261102_document_content_lifecycle", @"
IF COL_LENGTH(N'dbo.document_contents', N'document_record_id') IS NULL
    ALTER TABLE dbo.document_contents ADD document_record_id uniqueidentifier NULL;
ELSE IF NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'document_record_id' AND system_type_id=36 AND is_nullable=1)
    THROW 51003, 'The document content record link schema is incompatible.', 1;

IF COL_LENGTH(N'dbo.document_contents', N'lifecycle_managed') IS NULL
    -- Uma só instrução (NOT NULL com DEFAULT): as linhas existentes ficam a 0. A versão original usava UPDATE na mesma
    -- batch que o ADD, que o SQL Server não compila («Invalid column name») numa base que ainda não tem a coluna.
    ALTER TABLE dbo.document_contents ADD lifecycle_managed bit NOT NULL CONSTRAINT DF_document_contents_lifecycle_managed DEFAULT(0);
ELSE IF NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'lifecycle_managed' AND system_type_id=104 AND is_nullable=0)
    THROW 51004, 'The document content lifecycle schema is incompatible.', 1;

IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.document_contents') AND name=N'ux_document_contents_record')
    EXEC(N'CREATE UNIQUE INDEX ux_document_contents_record ON dbo.document_contents(vault_id,document_record_id) WHERE document_record_id IS NOT NULL');
ELSE IF NOT EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.document_contents') AND i.name=N'ux_document_contents_record'
    AND i.is_unique=1 AND i.has_filter=1 AND i.is_disabled=0 AND i.is_hypothetical=0
    AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'vault_id,document_record_id')
    THROW 51005, 'The document content record index is incompatible.', 1;
" )
        // Linha de lock dedicada por conta para a quota (ADR-0066): o UPDATE na linha de accounts bloqueava os leitores
        // da conta (sessões, logins). Esta tabela só é lida/atualizada pelos escritores da quota.
        ,new("20261110_account_quota_locks", @"
IF OBJECT_ID(N'dbo.account_quota_locks', N'U') IS NULL
BEGIN
    EXEC sys.sp_executesql N'CREATE TABLE dbo.account_quota_locks (
        account_id uniqueidentifier NOT NULL CONSTRAINT PK_account_quota_locks PRIMARY KEY,
        touched_utc datetimeoffset NULL,
        CONSTRAINT FK_account_quota_locks_accounts FOREIGN KEY(account_id) REFERENCES dbo.accounts(account_id));';
END
ELSE IF (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.account_quota_locks') AND name IN(N'account_id',N'touched_utc'))<>2
    OR (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.account_quota_locks'))<>2
BEGIN
    ;THROW 51003, 'The existing account quota lock schema is incompatible.', 1;
END;
EXEC sys.sp_executesql N'INSERT INTO dbo.account_quota_locks(account_id) SELECT a.account_id FROM dbo.accounts a WHERE NOT EXISTS(SELECT 1 FROM dbo.account_quota_locks l WHERE l.account_id=a.account_id);';
" )
    };

    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(_provider.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        // Acquire exclusive application lock for migrations
        if (!await TryAcquireLockAsync(connection, exclusive: true, timeoutMs: 0, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("A SQL Server schema migration is already in progress.");

        try
        {
            // Ensure web_schema_migrations table exists (first migration will create it)
            // Read applied migrations
            var applied = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
            await using (var cmd = new SqlCommand("SELECT migration_id,applied_utc FROM web_schema_migrations", connection))
            {
                try
                {
                    await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) applied.Add(reader.GetString(0), reader.GetDateTimeOffset(1));
                }
                catch (SqlException exception) when (exception.Number == 208) { /* first migration creates history */ }
            }

            var known = Migrations.Select(migration => migration.Id).ToHashSet(StringComparer.Ordinal);
            known.UnionWith(CompatiblePhase5MigrationIds);
            if (applied.Keys.Any(id => !known.Contains(id)))
                throw new InvalidOperationException("The SQL Server migration history contains an unknown version.");

            ValidateMigrationHistory(applied);
            await ValidateCompatiblePhase5SchemaAsync(connection, applied.Keys, cancellationToken).ConfigureAwait(false);
            foreach (var migration in Migrations)
            {
                if (applied.ContainsKey(migration.Id)) continue;
                // Execute migration script inside a transaction
                await using (var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
                {
                    try
                    {
                        var command = connection.CreateCommand();
                        command.Transaction = (SqlTransaction)tx;
                        command.CommandText = migration.Script;
                        command.CommandType = CommandType.Text;
                        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        if (migration.Id == EmailVerificationContractMigrationId)
                            await SqlServerSchemaContract.EnsureEmailVerificationContractAsync(connection, cancellationToken, (SqlTransaction)tx).ConfigureAwait(false);
                        if (migration.Id == "20261102_account_email_tokens")
                            await SqlServerSchemaContract.EnsureEmailTokenContractAsync(connection, cancellationToken, (SqlTransaction)tx).ConfigureAwait(false);
                        if (migration.Id == "20261102_transactional_email_outbox")
                            await SqlServerSchemaContract.EnsureEmailOutboxContractAsync(connection, cancellationToken, (SqlTransaction)tx).ConfigureAwait(false);
                        if (migration.Id == "20261105_account_email_verification_proofs")
                            await SqlServerSchemaContract.EnsureEmailProofContractAsync(connection, cancellationToken, (SqlTransaction)tx).ConfigureAwait(false);
                        if (migration.Id == "20261105_authentication_revocation_epoch")
                            await SqlServerSchemaContract.EnsureAuthRevocationContractAsync(connection, cancellationToken, (SqlTransaction)tx).ConfigureAwait(false);
                        // O contrato de upload exige também as colunas de ciclo de vida: valida-se depois da migração que as cria.
                        if (migration.Id == "20261102_document_content_lifecycle")
                            await SqlServerSchemaContract.EnsureQuotaUploadContractAsync(connection, cancellationToken, (SqlTransaction)tx).ConfigureAwait(false);

                        var insert = connection.CreateCommand();
                        insert.Transaction = (SqlTransaction)tx;
                        insert.CommandText = "INSERT INTO web_schema_migrations(migration_id, applied_utc) VALUES(@id, SYSDATETIMEOFFSET())";
                        insert.Parameters.AddWithValue("@id", migration.Id);
                        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        try { await tx.RollbackAsync(cancellationToken).ConfigureAwait(false); } catch { }
                        throw;
                    }
                }
            }
            await SqlServerSchemaContract.EnsureQuotaUploadContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureEmailVerificationContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureEmailTokenContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureEmailOutboxContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureEmailProofContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureAuthRevocationContractAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!await ReleaseLockAsync(connection).ConfigureAwait(false))
                SqlConnection.ClearPool(connection);
        }
    }

    public static IReadOnlyCollection<string> GetMigrationIds() => Migrations.Select(migration => migration.Id).ToArray();

    public static IReadOnlySet<string> GetCompatibleHistoricalMigrationIds() => CompatiblePhase5MigrationIds;

    public static void ValidateMigrationHistory(IReadOnlyDictionary<string, DateTimeOffset> applied)
    {
        if (applied.Count == 0) return;
        if (!applied.TryGetValue("20260920_w2a_auth", out var baseAppliedUtc)
            || applied.Any(migration => migration.Key != "20260920_w2a_auth" && migration.Value < baseAppliedUtc))
            throw new InvalidOperationException("The SQL Server migration history is incompatible: a schema migration predates its account schema dependency.");
    }

    public static async Task ValidateCompatiblePhase5SchemaAsync(SqlConnection connection, IEnumerable<string> appliedMigrationIds, CancellationToken cancellationToken)
    {
        var applied = appliedMigrationIds.ToHashSet(StringComparer.Ordinal);
        await using var command = new SqlCommand(@"
SELECT CASE WHEN
    (CASE WHEN OBJECT_ID(N'dbo.account_email_tokens',N'U') IS NOT NULL THEN 1 ELSE 0 END) = @has_tokens
    AND (CASE WHEN OBJECT_ID(N'dbo.transactional_email_outbox',N'U') IS NOT NULL THEN 1 ELSE 0 END) = @has_outbox
    AND (CASE WHEN OBJECT_ID(N'dbo.account_email_proofs',N'U') IS NOT NULL THEN 1 ELSE 0 END) = @has_proofs
THEN 1 ELSE 0 END;", connection);
        command.Parameters.Add("@has_tokens", System.Data.SqlDbType.Bit).Value = applied.Contains("20261102_account_email_tokens");
        command.Parameters.Add("@has_outbox", System.Data.SqlDbType.Bit).Value = applied.Contains("20261102_transactional_email_outbox");
        command.Parameters.Add("@has_proofs", System.Data.SqlDbType.Bit).Value = applied.Contains("20261105_account_email_verification_proofs");
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server migration history is incompatible: Phase 5 email migration records do not match the persisted schema.");
    }

    public static async Task<bool> TryAcquireLockAsync(SqlConnection connection, bool exclusive, int timeoutMs, CancellationToken cancellationToken)
    {
        var mode = exclusive ? "Exclusive" : "Shared";
        var sql = "DECLARE @res int; EXEC @res = sp_getapplock @Resource=@r, @LockMode=@mode, @LockOwner='Session', @LockTimeout=@timeout; SELECT @res";
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.AddWithValue("@r", "PocketVault_Schema_Migration");
        cmd.Parameters.AddWithValue("@mode", mode);
        cmd.Parameters.AddWithValue("@timeout", timeoutMs);
        var obj = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (obj is int res) return res >= 0;
        return false;
    }

    public static async Task<bool> ReleaseLockAsync(SqlConnection connection)
    {
        try
        {
            await using var cmd = new SqlCommand("DECLARE @res int; EXEC @res = sp_releaseapplock @Resource=@r, @LockOwner='Session'; SELECT @res", connection);
            cmd.Parameters.AddWithValue("@r", "PocketVault_Schema_Migration");
            return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is int result && result >= 0;
        }
        catch { return false; }
    }
}
