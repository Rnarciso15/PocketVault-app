// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

internal sealed record CustomerAccountPair(
    Guid AccountA,
    Guid AccountB,
    Guid AccountWithoutVault,
    Guid VaultA,
    Guid VaultB,
    Guid RecordA,
    Guid RecordB,
    Guid DocumentA,
    Guid DocumentB,
    Guid SnapshotA,
    Guid SnapshotB,
    Guid ExtensionGrantA,
    Guid ExtensionGrantB,
    Guid ExtensionIncarnationA,
    Guid ExtensionIncarnationB,
    string ExtensionTokenA,
    string ExtensionTokenB);

internal static class CustomerAccountTestData
{
    public static async Task<CustomerAccountPair> SeedAsync(
        SqlServerDisposableFixture fixture,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        var provider = new SqlServerConnectionProvider(fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync(cancellationToken);

        var extensionRawA = Marker(32, 31);
        var extensionRawB = Marker(32, 32);
        var data = new CustomerAccountPair(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(),
            Encode(extensionRawA), Encode(extensionRawB));
        var now = DateTimeOffset.UtcNow;
        var expires = now.AddDays(1);
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash)
            VALUES(@accountA,N'Synthetic account A',1,N'ACCOUNT-A@EXAMPLE.INVALID',N'SyntheticPasswordHashForTestAccountA'),
                  (@accountB,N'Synthetic account B',1,N'ACCOUNT-B@EXAMPLE.INVALID',N'SyntheticPasswordHashForTestAccountB'),
                  (@accountWithoutVault,N'Synthetic account without vault',1,N'ACCOUNT-EMPTY@EXAMPLE.INVALID',N'SyntheticPasswordHashForEmptyAccount');
            INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc)
            VALUES(@accountA,N'ACCOUNT-A@EXAMPLE.INVALID',@proofEventA,'verify',@now),
                  (@accountB,N'ACCOUNT-B@EXAMPLE.INVALID',@proofEventB,'verify',@now),
                  (@accountWithoutVault,N'ACCOUNT-EMPTY@EXAMPLE.INVALID',@proofEventEmpty,'verify',@now);
            INSERT INTO vaults(vault_id) VALUES(@vaultA),(@vaultB);
            INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@accountA,@vaultA,1),(@accountB,@vaultB,1);
            INSERT INTO totp_credentials(account_id,secret_protected,confirmed_utc,last_step)
            VALUES(@accountA,@totpA,@now,0),(@accountB,@totpB,@now,0),(@accountWithoutVault,@totpWithoutVault,@now,0);
            INSERT INTO passkey_credentials(credential_id,account_id,public_key,user_handle,sign_count,credential_type,created_utc)
            VALUES(@passkeyA,@accountA,@publicKey,@userHandleA,0,N'public-key',@now),
                  (@passkeyB,@accountB,@publicKey,@userHandleB,0,N'public-key',@now);
            INSERT INTO web_sessions(token_hash,account_id,created_utc,expires_utc)
            VALUES(@sessionHashA,@accountA,@now,@expires),(@sessionHashB,@accountB,@now,@expires);
            INSERT INTO vault_headers(vault_id,format_version,schema_version,kdf_algorithm,kdf_memory_kib,kdf_iterations,kdf_parallelism,salt,vault_key_id,wrapped_vault_key,created_utc)
            VALUES(@vaultA,2,1,1,8192,1,1,@salt,@vaultKeyA,@wrapped,@now),
                  (@vaultB,2,1,1,8192,1,1,@salt,@vaultKeyB,@wrapped,@now);
            INSERT INTO encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc)
            VALUES(@vaultA,1,@recordA,1,@cipherA,0,@now),(@vaultB,1,@recordB,1,@cipherB,0,@now);
            INSERT INTO vault_state(vault_id,store_version) VALUES(@vaultA,1),(@vaultB,1);
            INSERT INTO vault_changes(vault_id,store_version,record_type,record_id,revision,is_deleted,envelope)
            VALUES(@vaultA,1,1,@recordA,1,0,@cipherA),(@vaultB,1,1,@recordB,1,0,@cipherB);
            INSERT INTO vault_sync_snapshots(snapshot_id,vault_id,store_version,expires_utc)
            VALUES(@snapshotA,@vaultA,1,@expires),(@snapshotB,@vaultB,1,@expires);
            INSERT INTO vault_sync_snapshot_records(snapshot_id,record_type,record_id,revision,envelope)
            VALUES(@snapshotA,1,@recordA,1,@cipherA),(@snapshotB,1,@recordB,1,@cipherB);
            INSERT INTO document_contents(vault_id,content_id,state,total_chunks,total_plaintext_bytes,ciphertext_bytes,header,created_utc,committed_utc)
            VALUES(@vaultA,@documentA,2,1,1,1,@documentHeader,@now,@now),
                  (@vaultB,@documentB,2,1,1,1,@documentHeader,@now,@now);
            INSERT INTO extension_grants(grant_id,account_id,client_id,scope,created_utc,incarnation)
            VALUES(@grantA,@accountA,N'extension-test',N'vault.read',@now,@incarnationA),(@grantB,@accountB,N'extension-test',N'vault.read',@now,@incarnationB);
            INSERT INTO extension_auth_transactions(transaction_id,client_id,redirect_uri,state,challenge,scope,account_id,expires_utc)
            VALUES(@transactionA,N'extension-test',N'https://extension.invalid/callback',N'state-a',N'challenge-a',N'vault.read',@accountA,@expires),
                  (@transactionB,N'extension-test',N'https://extension.invalid/callback',N'state-b',N'challenge-b',N'vault.read',@accountB,@expires);
            INSERT INTO extension_authorization_codes(code_hash,grant_id,client_id,redirect_uri,challenge,scope,expires_utc,incarnation)
            VALUES(@codeHashA,@grantA,N'extension-test',N'https://extension.invalid/callback',N'challenge-a',N'vault.read',@expires,@incarnationA),
                  (@codeHashB,@grantB,N'extension-test',N'https://extension.invalid/callback',N'challenge-b',N'vault.read',@expires,@incarnationB);
            INSERT INTO extension_access_tokens(token_hash,grant_id,expires_utc,created_utc,incarnation)
            VALUES(@extensionTokenHashA,@grantA,@expires,@now,@incarnationA),(@extensionTokenHashB,@grantB,@expires,@now,@incarnationB);
            INSERT INTO desktop_clients(client_id,account_id,vault_id,display_name,token_hash,created_utc,expires_utc)
            VALUES(@desktopA,@accountA,@vaultA,N'Synthetic Desktop A',@desktopTokenHashA,@now,@expires),
                  (@desktopB,@accountB,@vaultB,N'Synthetic Desktop B',@desktopTokenHashB,@now,@expires);
            UPDATE bootstrap_state SET consumed_utc=@now WHERE singleton=1;
            UPDATE cloud_storage_usage SET used_bytes=used_bytes+DATALENGTH(@cipherA)+DATALENGTH(@cipherB)+2 WHERE singleton=1;
            """;

        AddGuid(command, "@accountA", data.AccountA);
        AddGuid(command, "@accountB", data.AccountB);
        AddGuid(command, "@accountWithoutVault", data.AccountWithoutVault);
        AddGuid(command, "@proofEventA", Guid.NewGuid());
        AddGuid(command, "@proofEventB", Guid.NewGuid());
        AddGuid(command, "@proofEventEmpty", Guid.NewGuid());
        AddGuid(command, "@vaultA", data.VaultA);
        AddGuid(command, "@vaultB", data.VaultB);
        AddGuid(command, "@recordA", data.RecordA);
        AddGuid(command, "@recordB", data.RecordB);
        AddGuid(command, "@documentA", data.DocumentA);
        AddGuid(command, "@documentB", data.DocumentB);
        AddGuid(command, "@snapshotA", data.SnapshotA);
        AddGuid(command, "@snapshotB", data.SnapshotB);
        AddGuid(command, "@vaultKeyA", Guid.NewGuid());
        AddGuid(command, "@vaultKeyB", Guid.NewGuid());
        AddGuid(command, "@grantA", data.ExtensionGrantA);
        AddGuid(command, "@grantB", data.ExtensionGrantB);
        AddGuid(command, "@transactionA", Guid.NewGuid());
        AddGuid(command, "@transactionB", Guid.NewGuid());
        AddGuid(command, "@incarnationA", data.ExtensionIncarnationA);
        AddGuid(command, "@incarnationB", data.ExtensionIncarnationB);
        AddGuid(command, "@desktopA", Guid.NewGuid());
        AddGuid(command, "@desktopB", Guid.NewGuid());
        AddBytes(command, "@totpA", [11, 21, 31, 41]);
        AddBytes(command, "@totpB", [12, 22, 32, 42]);
        AddBytes(command, "@totpWithoutVault", [13, 23, 33, 43]);
        AddBytes(command, "@passkeyA", [1, 2, 3, 4]);
        AddBytes(command, "@passkeyB", [5, 6, 7, 8]);
        AddBytes(command, "@publicKey", [9, 10, 11, 12]);
        AddBytes(command, "@userHandleA", [13, 14, 15]);
        AddBytes(command, "@userHandleB", [16, 17, 18]);
        AddBytes(command, "@sessionHashA", Marker(32, 20));
        AddBytes(command, "@sessionHashB", Marker(32, 21));
        AddBytes(command, "@salt", Marker(16, 22));
        AddBytes(command, "@wrapped", Marker(32, 23));
        AddBytes(command, "@cipherA", Marker(32, 24));
        AddBytes(command, "@cipherB", Marker(32, 25));
        AddBytes(command, "@documentHeader", [26, 27, 28]);
        AddBytes(command, "@codeHashA", Marker(32, 29));
        AddBytes(command, "@codeHashB", Marker(32, 30));
        AddBytes(command, "@extensionTokenHashA", SHA256.HashData(extensionRawA));
        AddBytes(command, "@extensionTokenHashB", SHA256.HashData(extensionRawB));
        AddBytes(command, "@desktopTokenHashA", Marker(32, 33));
        AddBytes(command, "@desktopTokenHashB", Marker(32, 34));
        command.Parameters.AddWithValue("@now", now);
        command.Parameters.AddWithValue("@expires", expires);

        await command.ExecuteNonQueryAsync(cancellationToken);
        await AssertStorageCounterAsync(fixture);
        return data;
    }

    public static async Task<(Guid AccountId, Guid VaultId)[]> SeedQuotaAccountsAsync(SqlServerDisposableFixture fixture, int count)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        if (count is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(count));
        var accounts = Enumerable.Range(0, count)
            .Select(_ => (AccountId: Guid.NewGuid(), VaultId: Guid.NewGuid())).ToArray();
        var recordIds = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();
        var now = DateTimeOffset.UtcNow;
        var statements = new StringBuilder();
        for (var index = 0; index < accounts.Length; index++)
        {
            statements.Append($"INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@account{index},@name{index},1,@email{index},@password{index});");
            statements.Append($"INSERT INTO vaults(vault_id) VALUES(@vault{index});");
            statements.Append($"INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account{index},@vault{index},1);");
            statements.Append($"INSERT INTO encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc) VALUES(@vault{index},1,@record{index},1,@envelope{index},0,@now);");
        }
        statements.Append("UPDATE cloud_storage_usage SET used_bytes=used_bytes+@extraBytes WHERE singleton=1;");

        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = statements.ToString();
        for (var index = 0; index < accounts.Length; index++)
        {
            command.Parameters.AddWithValue($"@account{index}", accounts[index].AccountId);
            command.Parameters.AddWithValue($"@vault{index}", accounts[index].VaultId);
            command.Parameters.AddWithValue($"@name{index}", $"Synthetic quota account {index}");
            command.Parameters.AddWithValue($"@email{index}", $"quota-concurrency-{Guid.NewGuid():N}@example.invalid");
            command.Parameters.AddWithValue($"@password{index}", "SyntheticPasswordHashForQuotaConcurrencyTest");
            command.Parameters.AddWithValue($"@record{index}", recordIds[index]);
            command.Parameters.AddWithValue($"@envelope{index}", new byte[32]);
        }
        command.Parameters.AddWithValue("@now", now);
        command.Parameters.AddWithValue("@extraBytes", count * 32L);

        await command.ExecuteNonQueryAsync();
        await AssertStorageCounterAsync(fixture);
        return accounts;
    }

    public static async Task AddStorageBytesAsync(SqlServerDisposableFixture fixture, long bytes)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.cloud_storage_usage SET used_bytes=used_bytes+@bytes WHERE singleton=1 AND used_bytes IS NOT NULL;";
        command.Parameters.AddWithValue("@bytes", bytes);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    public static async Task AssertStorageCounterAsync(SqlServerDisposableFixture fixture, long? expectedBytes = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        // Agregado independente: não passa pelo helper nem pelo contador usados pelo produto.
        command.CommandText = """
            SELECT used_bytes,
                COALESCE((SELECT SUM(CONVERT(bigint,DATALENGTH(envelope))) FROM dbo.encrypted_vault_records WHERE is_deleted=0 AND envelope IS NOT NULL),0)
                + COALESCE((SELECT SUM(ciphertext_bytes) FROM dbo.document_contents WHERE state=2 AND ciphertext_bytes IS NOT NULL),0)
                + COALESCE((SELECT SUM(reserved_bytes) FROM dbo.cloud_quota_reservations),0)
            FROM dbo.cloud_storage_usage WHERE singleton=1;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.False(reader.IsDBNull(0));
        var bytes = reader.GetInt64(0);
        Assert.Equal(reader.GetInt64(1), bytes);
        if (expectedBytes is { } expected) Assert.Equal(expected, bytes);
        Assert.False(await reader.ReadAsync());
    }

    public static async Task<byte[]> ComputeSchemaDataDigestAsync(SqlServerDisposableFixture fixture, CancellationToken cancellationToken = default)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        var canonical = new StringBuilder();
        // Só compara dados existentes antes da B1: tabelas/colunas introduzidas pela migration (e o histórico de
        // migrações, com a data de aplicação) não fazem parte do digest e campos de atividade são naturalmente novos.
        var tableNames = new[] { "accounts", "vaults", "vault_memberships", "bootstrap_state", "encrypted_vault_records" };

        foreach (var tableName in tableNames)
        {
            var escapedName = tableName.Replace("]", "]]", StringComparison.Ordinal);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM [{escapedName}];";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = new List<string>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new StringBuilder();
                for (var ordinal = 0; ordinal < reader.FieldCount; ordinal++)
                {
                    var value = reader.GetValue(ordinal);
                    row.Append(reader.GetName(ordinal)).Append('=');
                    row.Append(Canonicalize(value)).Append('\u001f');
                }

                rows.Add(row.ToString());
            }

            canonical.Append(tableName).Append('\u001e');
            foreach (var row in rows.Order(StringComparer.Ordinal))
                canonical.Append(row).Append('\u001d');
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()));
    }

    private static string Canonicalize(object value) => value switch
    {
        DBNull => "<null>",
        byte[] bytes => Convert.ToBase64String(bytes),
        DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
        DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
        Guid guid => guid.ToString("D"),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
        _ => value.ToString() ?? string.Empty
    };

    private static byte[] Marker(int length, byte value) => Enumerable.Repeat(value, length).ToArray();

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static void AddGuid(SqlCommand command, string name, Guid value) => command.Parameters.AddWithValue(name, value);

    private static void AddBytes(SqlCommand command, string name, byte[] value) => command.Parameters.AddWithValue(name, value);
}
