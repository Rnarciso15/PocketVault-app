/*
  PocketVault Web - privilegios minimos do papel de runtime (ADR-0076, ADR-0078, ADR-0080, ADR-0076 ruling 2026-11-12).

  Concede ao papel de runtime o que a Web usa pela ligacao PocketVaultAuth em producao: SELECT/INSERT/DELETE por tabela
  onde a matriz dos testes o preve e UPDATE sempre por coluna. Inclui as tabelas da administracao, do catalogo comercial
  e do feedback (auditorias so INSERT; admin_principals so SELECT e UPDATE de 4 colunas, porque os administradores so
  sao criados pelo comando de operador com a ligacao de migracao). Nao concede DDL, db_owner, db_datareader/db_datawriter,
  DELETE em accounts, UPDATE/DELETE nas auditorias nem acesso as tabelas billing_* (Sandbox: script proprio).
  Nao cria logins nem palavras-passe.

  Uso (ligacao com identidade que pode conceder permissoes, base de dados ja migrada):
    sqlcmd -b -d <base> -i Grant-RuntimePermissions.sql -v RuntimeRole="<papel>"
  O papel tem de existir nesta base, ser um papel da base (nao fixo, nao public) e o nome so pode ter letras, digitos e
  sublinhado; caso contrario o script falha sem conceder nada. Repetivel: GRANT e idempotente.
  Fonte: tests/PocketVault.Web.IntegrationTests (matrizes de SqlServerRuntimeCloudSyncTests) e
  src/PocketVault.Web.Infrastructure/SqlServer/SqlServerRuntimeGrantMatrix.cs; RuntimeGrantScriptDriftTests impede deriva.
  Runbook: docs/operations/sql-runtime-grants.md
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF LEN(N'$(RuntimeRole)') NOT BETWEEN 1 AND 128 OR N'$(RuntimeRole)' LIKE N'%[^A-Za-z0-9_]%'
    THROW 50000, N'O nome do papel de runtime e invalido (so letras, digitos e sublinhado); nada foi concedido.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name=N'$(RuntimeRole)' AND type='R' AND is_fixed_role=0 AND name<>N'public')
    THROW 50000, N'O papel de runtime indicado nao existe nesta base de dados como papel nao fixo; nada foi concedido.', 1;

BEGIN TRANSACTION;

GRANT VIEW DEFINITION ON SCHEMA::dbo TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[web_schema_migrations] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[__EFMigrationsHistory] TO [$(RuntimeRole)];

GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_email_proofs] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_email_tokens] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[account_invites] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_login_challenges] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_external_identities] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_profile_photos] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_shares] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_share_blocks] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_sharing_identities] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_quota_locks] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[account_recovery_codes] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[accounts] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[admin_auth_audit] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[admin_principals] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[admin_sessions] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[beta_access_audit] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[beta_access_settings] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[bootstrap_state] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[cloud_quota_reservations] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[cloud_storage_usage] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[commercial_catalog_active] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[commercial_catalog_audit] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[commercial_catalog_drafts] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[commercial_catalog_versions] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[desktop_account_authorization_codes] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[desktop_account_devices] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[desktop_clients] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[document_content_purges] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[document_contents] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[document_upload_leases] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[encrypted_vault_records] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[extension_access_tokens] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[extension_auth_transactions] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[extension_authorization_codes] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[extension_grants] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[feedback_admin_audit] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[feedback_submissions] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[passkey_credentials] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[pending_account_registrations] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[pro_cloud_demo_terms] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[totp_credentials] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[totp_enrollments] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[transactional_email_outbox] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[vault_changes] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[vault_headers] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[vault_memberships] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[vault_state] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[vault_sync_snapshot_records] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[vault_sync_snapshots] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[vaults] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[web_sessions] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[webauthn_challenges] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[write_idempotency] TO [$(RuntimeRole)];

-- UPDATE por coluna (nunca ao nível da tabela).
GRANT UPDATE ([email_normalized], [verification_event_id], [method], [confirmed_utc]) ON OBJECT::dbo.[account_email_proofs] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[account_email_tokens] TO [$(RuntimeRole)];
GRANT UPDATE ([used_utc], [used_by_account_id], [revoked_utc], [revoked_by_admin_id]) ON OBJECT::dbo.[account_invites] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[account_login_challenges] TO [$(RuntimeRole)];
GRANT UPDATE ([photo_data]) ON OBJECT::dbo.[account_profile_photos] TO [$(RuntimeRole)];
GRANT UPDATE ([state], [revoked_utc], [payload], [accepted_utc]) ON OBJECT::dbo.[account_shares] TO [$(RuntimeRole)];
GRANT UPDATE ([signing_public], [encapsulation_public], [key_version], [self_signature], [created_utc], [wrapped_private]) ON OBJECT::dbo.[account_sharing_identities] TO [$(RuntimeRole)];
GRANT UPDATE ([touched_utc]) ON OBJECT::dbo.[account_quota_locks] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[account_recovery_codes] TO [$(RuntimeRole)];
GRANT UPDATE ([email_normalized], [password_hash], [email_verified], [auth_revoked_utc], [display_name], [status], [deleted_utc]) ON OBJECT::dbo.[accounts] TO [$(RuntimeRole)];
GRANT UPDATE ([last_totp_step], [failed_attempts], [locked_until_utc], [updated_utc]) ON OBJECT::dbo.[admin_principals] TO [$(RuntimeRole)];
GRANT UPDATE ([last_seen_utc], [mfa_utc], [revoked_utc]) ON OBJECT::dbo.[admin_sessions] TO [$(RuntimeRole)];
GRANT UPDATE ([max_active_accounts], [max_storage_bytes], [emergency_stop], [updated_utc], [updated_by_admin_id]) ON OBJECT::dbo.[beta_access_settings] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[bootstrap_state] TO [$(RuntimeRole)];
GRANT UPDATE ([expires_utc]) ON OBJECT::dbo.[cloud_quota_reservations] TO [$(RuntimeRole)];
GRANT UPDATE ([used_bytes]) ON OBJECT::dbo.[cloud_storage_usage] TO [$(RuntimeRole)];
GRANT UPDATE ([revision], [version]) ON OBJECT::dbo.[commercial_catalog_active] TO [$(RuntimeRole)];
GRANT UPDATE ([revision], [payload], [administrator_id], [updated_utc], [published_version]) ON OBJECT::dbo.[commercial_catalog_drafts] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[desktop_account_authorization_codes] TO [$(RuntimeRole)];
GRANT UPDATE ([device_name], [scope], [token_hash], [created_utc], [expires_utc], [revoked_utc]) ON OBJECT::dbo.[desktop_account_devices] TO [$(RuntimeRole)];
GRANT UPDATE ([revoked_utc]) ON OBJECT::dbo.[desktop_clients] TO [$(RuntimeRole)];
GRANT UPDATE ([attempts], [last_attempt_utc]) ON OBJECT::dbo.[document_content_purges] TO [$(RuntimeRole)];
GRANT UPDATE ([state], [header], [ciphertext_bytes], [committed_utc], [document_record_id], [last_activity_utc], [cleanup_attempted_utc]) ON OBJECT::dbo.[document_contents] TO [$(RuntimeRole)];
GRANT UPDATE ([lease_id], [owner_id], [acquired_utc], [renewed_utc], [expires_utc], [version]) ON OBJECT::dbo.[document_upload_leases] TO [$(RuntimeRole)];
GRANT UPDATE ([revision], [envelope], [updated_utc], [is_deleted]) ON OBJECT::dbo.[encrypted_vault_records] TO [$(RuntimeRole)];
GRANT UPDATE ([revoked_utc]) ON OBJECT::dbo.[extension_access_tokens] TO [$(RuntimeRole)];
GRANT UPDATE ([account_id], [consumed_utc]) ON OBJECT::dbo.[extension_auth_transactions] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[extension_authorization_codes] TO [$(RuntimeRole)];
GRANT UPDATE ([revoked_utc]) ON OBJECT::dbo.[extension_grants] TO [$(RuntimeRole)];
GRANT UPDATE ([status], [published], [consent_publish], [consent_name], [withdrawn_utc], [forward_state]) ON OBJECT::dbo.[feedback_submissions] TO [$(RuntimeRole)];
GRANT UPDATE ([public_key], [user_handle], [sign_count], [credential_type], [identity_passkey_json]) ON OBJECT::dbo.[passkey_credentials] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[pending_account_registrations] TO [$(RuntimeRole)];
GRANT UPDATE ([expires_utc], [renewals], [updated_utc], [updated_by_admin_id]) ON OBJECT::dbo.[pro_cloud_demo_terms] TO [$(RuntimeRole)];
GRANT UPDATE ([secret_protected], [confirmed_utc], [last_step], [failed_attempts], [locked_until]) ON OBJECT::dbo.[totp_credentials] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[totp_enrollments] TO [$(RuntimeRole)];
GRANT UPDATE ([payload], [state], [attempts], [next_attempt_utc], [lease_id], [lease_until_utc], [completed_utc], [failure_code]) ON OBJECT::dbo.[transactional_email_outbox] TO [$(RuntimeRole)];
GRANT UPDATE ([format_version]) ON OBJECT::dbo.[vault_headers] TO [$(RuntimeRole)];
GRANT UPDATE ([store_version], [min_cursor]) ON OBJECT::dbo.[vault_state] TO [$(RuntimeRole)];
GRANT UPDATE ([revoked_utc]) ON OBJECT::dbo.[web_sessions] TO [$(RuntimeRole)];
GRANT UPDATE ([consumed_utc]) ON OBJECT::dbo.[webauthn_challenges] TO [$(RuntimeRole)];
GRANT UPDATE ([response_status], [response_body]) ON OBJECT::dbo.[write_idempotency] TO [$(RuntimeRole)];

-- ADR-0091: onboarding académico e Família; auditoria apenas append-only.
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[family_member_caps] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[academic_account_onboarding] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[family_groups] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[family_quota_locks] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[family_audit] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[family_memberships] TO [$(RuntimeRole)];
GRANT SELECT, INSERT ON OBJECT::dbo.[family_invites] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[family_member_avatars] TO [$(RuntimeRole)];
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[feedback_invitations] TO [$(RuntimeRole)];
GRANT UPDATE ([cap_bytes]) ON OBJECT::dbo.[family_member_caps] TO [$(RuntimeRole)];
GRANT UPDATE ([touched_utc]) ON OBJECT::dbo.[family_quota_locks] TO [$(RuntimeRole)];
GRANT UPDATE ([accepted_utc], [revoked_utc]) ON OBJECT::dbo.[family_invites] TO [$(RuntimeRole)];
GRANT UPDATE ([dissolved], [dissolved_reason], [revision]) ON OBJECT::dbo.[family_groups] TO [$(RuntimeRole)];
GRANT UPDATE ([mfa_confirmed], [email_confirmed], [checkout_attempt_id], [provider_session_id], [payment_confirmed], [activated_utc], [revision], [checkout_generation]) ON OBJECT::dbo.[academic_account_onboarding] TO [$(RuntimeRole)];
GRANT UPDATE ([is_active], [ended_utc], [ended_reason]) ON OBJECT::dbo.[family_memberships] TO [$(RuntimeRole)];
GRANT UPDATE ([avatar_id], [image], [image_sha256], [updated_utc]) ON OBJECT::dbo.[family_member_avatars] TO [$(RuntimeRole)];
GRANT UPDATE ([state], [declined_utc]) ON OBJECT::dbo.[feedback_invitations] TO [$(RuntimeRole)];

COMMIT TRANSACTION;
