// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.IntegrationTests;

internal sealed record RichAccount(Guid AccountId, Guid VaultId, Guid CommittedContentId, Guid UploadingContentId, Guid SharedVaultId,
    string PasswordHash, string Email);

/// <summary>Uma conta sintética com linhas em todas as tabelas que referenciam a conta ou o seu cofre.</summary>
internal static class AccountDeletionTestData
{
    public const string Hash = "SyntheticPasswordHash-ForAccountDeletion-Tests-0001";

    public static async Task<RichAccount> SeedRichAccountAsync(SqlServerDisposableFixture fixture, string email = "RICH-DELETE@EXAMPLE.INVALID",
        bool withSharedVault = false)
    {
        var data = new RichAccount(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Hash, email);
        var grant = Guid.NewGuid();
        var registration = Guid.NewGuid();
        var device = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var expires = now.AddDays(1);
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified)
            VALUES(@account,@email,1,@email,@hash,1);
            INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,@email,NEWID(),'verify',@now);
            INSERT INTO account_email_tokens(token_hash,account_id,purpose,email_at_issue,created_utc,expires_utc) VALUES(@tokenHash,@account,'verify',@email,@now,@expires);
            INSERT INTO account_recovery_codes(account_id,code_hash,created_utc) VALUES(@account,@tokenHash2,@now);
            INSERT INTO account_login_challenges(challenge_id,account_id,created_utc,expires_utc) VALUES(NEWID(),@account,@now,@expires);
            INSERT INTO webauthn_challenges(challenge_id,challenge,purpose,options_json,account_id,created_utc,expires_utc) VALUES(NEWID(),@challenge,1,N'{}',@account,@now,@expires);
            INSERT INTO passkey_credentials(credential_id,account_id,public_key,user_handle,sign_count,credential_type,created_utc) VALUES(@passkey,@account,@pub,@pub,0,N'public-key',@now);
            INSERT INTO totp_credentials(account_id,secret_protected,confirmed_utc,last_step) VALUES(@account,@pub,@now,0);
            INSERT INTO pending_account_registrations(registration_id,account_id,email_normalized,password_hash,created_utc,expires_utc,consumed_utc)
            VALUES(@registration,@account,@email,@hash,@now,@expires,@now);
            INSERT INTO totp_enrollments(enrollment_id,account_id,secret_protected,expires_utc) VALUES(NEWID(),@account,@pub,@expires);
            INSERT INTO totp_enrollments(enrollment_id,account_id,secret_protected,expires_utc,registration_id) VALUES(NEWID(),NULL,@pub,@expires,@registration);
            INSERT INTO web_sessions(token_hash,account_id,created_utc,expires_utc) VALUES(@sessionHash,@account,@now,@expires);
            INSERT INTO desktop_account_devices(account_id,device_id,device_name,token_hash,created_utc,expires_utc) VALUES(@account,@device,N'Synthetic device',@deviceHash,@now,@expires);
            INSERT INTO desktop_account_authorization_codes(code_hash,account_id,client_id,redirect_uri,state,challenge,device_id,device_name,created_utc,expires_utc)
            VALUES(@codeHash,@account,N'desktop-test',N'http://127.0.0.1/cb',N'state',@challenge43,@device,N'Synthetic device',@now,@expires);
            INSERT INTO extension_grants(grant_id,account_id,client_id,scope,created_utc,incarnation) VALUES(@grant,@account,N'extension-test',N'vault.read',@now,@incarnation);
            INSERT INTO extension_auth_transactions(transaction_id,client_id,redirect_uri,state,challenge,scope,account_id,expires_utc)
            VALUES(NEWID(),N'extension-test',N'https://extension.invalid/cb',N's',N'c',N'vault.read',@account,@expires);
            INSERT INTO extension_authorization_codes(code_hash,grant_id,client_id,redirect_uri,challenge,scope,expires_utc,incarnation)
            VALUES(@extCode,@grant,N'extension-test',N'https://extension.invalid/cb',N'c',N'vault.read',@expires,@incarnation);
            INSERT INTO extension_access_tokens(token_hash,grant_id,expires_utc,created_utc,incarnation) VALUES(@extToken,@grant,@expires,@now,@incarnation);
            INSERT INTO transactional_email_outbox(message_id,account_id,payload,state,created_utc,expires_utc,next_attempt_utc)
            VALUES(NEWID(),@account,@pub,'pending',@now,@expires,@now);
            INSERT INTO vaults(vault_id) VALUES(@vault);
            INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);
            INSERT INTO vault_headers(vault_id,format_version,schema_version,kdf_algorithm,kdf_memory_kib,kdf_iterations,kdf_parallelism,salt,vault_key_id,wrapped_vault_key,created_utc)
            VALUES(@vault,2,1,1,8192,1,1,@salt,NEWID(),@pub,@now);
            INSERT INTO encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc) VALUES(@vault,1,NEWID(),1,@cipher,0,@now);
            INSERT INTO vault_state(vault_id,store_version) VALUES(@vault,1);
            INSERT INTO vault_changes(vault_id,store_version,record_type,record_id,revision,is_deleted,envelope) VALUES(@vault,1,1,NEWID(),1,0,@cipher);
            INSERT INTO vault_sync_snapshots(snapshot_id,vault_id,store_version,expires_utc) VALUES(@snapshot,@vault,1,@expires);
            INSERT INTO vault_sync_snapshot_records(snapshot_id,record_type,record_id,revision,envelope) VALUES(@snapshot,1,NEWID(),1,@cipher);
            INSERT INTO document_contents(vault_id,content_id,state,total_chunks,total_plaintext_bytes,ciphertext_bytes,header,created_utc,committed_utc)
            VALUES(@vault,@committed,2,1,1,1,@pub,@now,@now);
            INSERT INTO document_contents(vault_id,content_id,state,total_chunks,total_plaintext_bytes,created_utc) VALUES(@vault,@uploading,1,1,1,@now);
            INSERT INTO write_idempotency(vault_id,idempotency_key,request_hash,response_status,created_utc) VALUES(@vault,NEWID(),@sessionHash,200,@now);
            INSERT INTO cloud_quota_reservations(account_id,vault_id,reservation_id,reserved_bytes,created_utc,expires_utc) VALUES(@account,@vault,NEWID(),10,@now,@expires);
            INSERT INTO academic_account_onboarding(account_id,[plan],mfa_confirmed,email_confirmed,checkout_attempt_id,provider_session_id,payment_confirmed,revision,checkout_generation)
            VALUES(@account,1,1,1,NEWID(),N'cs_test_synthetic_deletion_seed',0,0,0);
            INSERT INTO account_quota_locks(account_id,touched_utc) VALUES(@account,@now);
            INSERT INTO pro_cloud_demo_terms(account_id,started_utc,expires_utc,renewals,updated_utc) VALUES(@account,@now,@expires,0,@now);
            INSERT INTO feedback_invitations(account_id,token_hash,state,created_utc) VALUES(@account,@clientHash,N'queued',@now);
            INSERT INTO document_upload_leases(vault_id,content_id,lease_id,owner_id,acquired_utc,renewed_utc,expires_utc,version)
            VALUES(@vault,@uploading,NEWID(),NEWID(),@now,@now,@expires,0);
            INSERT INTO desktop_clients(client_id,account_id,vault_id,display_name,token_hash,created_utc,expires_utc,account_device_id)
            VALUES(NEWID(),@account,@vault,N'Synthetic Desktop',@clientHash,@now,@expires,@device);
            UPDATE cloud_storage_usage SET used_bytes=used_bytes+DATALENGTH(@cipher)+11 WHERE singleton=1;
            """;
        if (withSharedVault)
            command.CommandText += """

                INSERT INTO vaults(vault_id) VALUES(@shared);
                INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@shared,1);
                INSERT INTO encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc) VALUES(@shared,1,NEWID(),1,@cipher,0,@now);
                UPDATE cloud_storage_usage SET used_bytes=used_bytes+DATALENGTH(@cipher) WHERE singleton=1;
                """;
        command.Parameters.AddWithValue("@account", data.AccountId);
        command.Parameters.AddWithValue("@vault", data.VaultId);
        command.Parameters.AddWithValue("@shared", data.SharedVaultId);
        command.Parameters.AddWithValue("@committed", data.CommittedContentId);
        command.Parameters.AddWithValue("@uploading", data.UploadingContentId);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@hash", Hash);
        command.Parameters.AddWithValue("@now", now);
        command.Parameters.AddWithValue("@expires", expires);
        command.Parameters.AddWithValue("@grant", grant);
        command.Parameters.AddWithValue("@registration", registration);
        command.Parameters.AddWithValue("@device", device);
        command.Parameters.AddWithValue("@incarnation", Guid.NewGuid());
        command.Parameters.AddWithValue("@snapshot", Guid.NewGuid());
        command.Parameters.Add("@challenge43", System.Data.SqlDbType.VarChar, 43).Value = new string('c', 43);
        foreach (var (name, length, seed) in new (string, int, byte)[]
        {
            ("@tokenHash", 32, 1), ("@tokenHash2", 32, 2), ("@sessionHash", 32, 3), ("@deviceHash", 32, 4), ("@codeHash", 32, 5),
            ("@extCode", 32, 6), ("@extToken", 32, 7), ("@clientHash", 32, 8), ("@challenge", 32, 9), ("@passkey", 8, 10),
            ("@pub", 16, 11), ("@salt", 16, 12), ("@cipher", 32, 13)
        })
            AddBytes(command, name, length, seed);
        await command.ExecuteNonQueryAsync();
        await CustomerAccountTestData.AssertStorageCounterAsync(fixture);
        return data;
    }

    private static void AddBytes(SqlCommand command, string name, int length, byte seed)
    {
        // Aleatório por conta (vários hashes têm índice UNIQUE e várias contas coexistem); o primeiro byte distingue a coluna.
        var bytes = new byte[length];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        bytes[0] = seed;
        command.Parameters.Add(name, System.Data.SqlDbType.VarBinary, length).Value = bytes;
    }

    /// <summary>Contagem de linhas, por tabela que tem a coluna dada, com esse valor (excluindo as tabelas indicadas).</summary>
    public static async Task<Dictionary<string, int>> CountRowsReferencingAsync(SqlServerDisposableFixture fixture, string column, Guid id,
        params string[] excludedTables)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        var tables = new List<string>();
        await using (var list = connection.CreateCommand())
        {
            list.CommandText = "SELECT t.name FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id WHERE c.name=@column AND t.is_ms_shipped=0 ORDER BY t.name;";
            list.Parameters.AddWithValue("@column", column);
            await using var reader = await list.ExecuteReaderAsync();
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        }
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var table in tables.Where(t => !excludedTables.Contains(t, StringComparer.Ordinal)))
        {
            await using var count = connection.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM dbo.[{table.Replace("]", "]]", StringComparison.Ordinal)}] WHERE [{column}]=@id;";
            count.Parameters.AddWithValue("@id", id);
            result[table] = Convert.ToInt32(await count.ExecuteScalarAsync());
        }
        return result;
    }

    public static async Task<int> ScalarAsync(SqlServerDisposableFixture fixture, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
