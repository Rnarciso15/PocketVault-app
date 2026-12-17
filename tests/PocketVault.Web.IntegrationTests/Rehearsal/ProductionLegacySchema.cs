// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.IntegrationTests.Rehearsal;

/// <summary>
/// Cópia congelada dos 8 passos DDL do migrator escrito à mão tal como estava no commit 68ce68df (2026-10-21,
/// «consolidate SQL Server preproduction»; os mesmos 8 passos mantêm-se até ao commit 7402910d de 2026-10-22), que é o
/// esquema realmente criado na base de produção (histórico web_schema_migrations com exatamente estes 8 IDs e sem
/// __EFMigrationsHistory). Serve de oráculo independente do LegacySchemaSteps atual: um teste confirma que os scripts são
/// idênticos aos 8 primeiros de LegacySchemaSteps.All. NUNCA alterar o texto (é uma fotografia histórica).
/// Aplicação: transação por passo e INSERT do ID em web_schema_migrations, como o migrator de outubro.
/// </summary>
public static class ProductionLegacySchema
{
    public sealed record Step(string Id, string Script);

    public static readonly Step[] Steps =
    {
        new Step("20260920_w2a_auth", @"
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
        new Step("20260921_w2b_encrypted_records", @"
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
        new Step("20261011_admin_identity", @"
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
        ,new Step("20261019_web_runtime_tables", @"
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
        ,new Step("20261019_commercial_catalog", @"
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
        ,new Step("20261019_account_credentials", @"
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
        ,new Step("20261019_passkey_identity_data", @"
ALTER TABLE passkey_credentials ADD identity_passkey_json nvarchar(max) NULL;
EXEC(N'ALTER TABLE passkey_credentials ADD CONSTRAINT CK_passkey_identity_json CHECK(identity_passkey_json IS NULL OR ISJSON(identity_passkey_json)=1)');
" )
        ,new Step("20261021_account_recovery_codes", @"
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
" )
    };

    public static async Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        foreach (var step in Steps)
        {
            await using var tx = (Microsoft.Data.SqlClient.SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (var command = new Microsoft.Data.SqlClient.SqlCommand(step.Script, connection, tx))
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await using (var insert = new Microsoft.Data.SqlClient.SqlCommand("INSERT INTO web_schema_migrations(migration_id, applied_utc) VALUES(@id, SYSDATETIMEOFFSET())", connection, tx))
            {
                insert.Parameters.AddWithValue("@id", step.Id);
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
