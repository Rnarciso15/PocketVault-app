// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;

namespace PocketVault.LoadTestHost;

public sealed record SeededAccount(int Index, string Email, Guid AccountId, Guid VaultId, string Session, IReadOnlyList<Guid> RecordIds);

public sealed record SeedResult(int Count, long QuotaBytes, IReadOnlyList<SeededAccount> Accounts, string? LoginPassword = null);

/// <summary>
/// Cria contas sintéticas (<c>loaduser###@example.invalid</c>) com cofre, prova de email, cabeçalho de cofre e sessão web,
/// mais alguns registos «entries» opacos. As linhas de conta/cofre seguem o mesmo esquema que
/// <c>CustomerAccountTestData</c> (testes de integração); a sessão e os registos usam os stores reais do produto, por
/// isso os índices, o registo de alterações e as versões do cofre ficam coerentes. Por omissão a linha de lock de quota
/// de cada conta é criada logo (estado de uma conta já migrada/usada); com <c>warmLocks=0</c> fica por criar e o primeiro
/// registo de cada conta percorre o caminho «conta nova» do produto (criação preguiçosa do lock). O paralelismo por omissão é 1: com 8 contas a criar o primeiro registo ao mesmo tempo
/// o produto entra em deadlock SQL (intervalo serializable do fim do índice de <c>encrypted_vault_records</c>), o que não
/// é objetivo da semente; <c>parallel=8</c> reproduz-o de propósito (ver docs/performance/load-test-2026-11-12.md). O servidor nunca decifra:
/// os envelopes são bytes aleatórios sintéticos, sem qualquer chave real; nada aqui implementa criptografia.
/// </summary>
internal sealed class LoadTestSeeder(string connectionString, IAuthStore sessions, IEncryptedVaultRecordStore records, long quotaBytes)
{
    public async Task<SeedResult> SeedAsync(int count, int recordsPerVault, bool warmQuotaLocks, int parallelism, int envelopeBytes, CancellationToken cancellationToken, string? loginPassword = null, string? loginPasswordHash = null)
    {
        var existing = await CountAccountsAsync(cancellationToken);
        var accounts = new List<(int Index, string Email, Guid AccountId, Guid VaultId)>();
        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
            for (var i = 0; i < count; i++)
            {
                var index = existing + i + 1;
                var email = $"loaduser{index:D3}@example.invalid";
                var account = Guid.NewGuid();
                var vault = Guid.NewGuid();
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash)
                    VALUES(@account,@name,1,@email,@passwordHash);
                    INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc)
                    VALUES(@account,@email,@proofEvent,'verify',SYSDATETIMEOFFSET());
                    INSERT INTO vaults(vault_id) VALUES(@vault);
                    INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);
                    INSERT INTO vault_headers(vault_id,format_version,schema_version,kdf_algorithm,kdf_memory_kib,kdf_iterations,kdf_parallelism,salt,vault_key_id,wrapped_vault_key,created_utc)
                    VALUES(@vault,2,1,1,8192,1,1,@salt,@vaultKey,@wrapped,SYSDATETIMEOFFSET());
                    INSERT INTO vault_state(vault_id,store_version) VALUES(@vault,0);
                    """ + (loginPasswordHash is null ? "" : " INSERT INTO totp_credentials(account_id,secret_protected,confirmed_utc,last_step,failed_attempts) VALUES(@account,@totpSecret,SYSDATETIMEOFFSET(),0,0);") + (warmQuotaLocks ? " INSERT INTO account_quota_locks(account_id) VALUES(@account);" : "");
                command.Parameters.AddWithValue("@account", account);
                command.Parameters.AddWithValue("@name", $"Load user {index:D3}");
                command.Parameters.Add("@passwordHash", System.Data.SqlDbType.NVarChar, 512).Value = loginPasswordHash ?? "SyntheticPasswordHashForLoadTest";
                if (loginPasswordHash is not null) command.Parameters.Add("@totpSecret", System.Data.SqlDbType.VarBinary, 1024).Value = RandomNumberGenerator.GetBytes(48);
                command.Parameters.AddWithValue("@email", email.ToUpperInvariant());
                command.Parameters.AddWithValue("@proofEvent", Guid.NewGuid());
                command.Parameters.AddWithValue("@vault", vault);
                command.Parameters.AddWithValue("@vaultKey", Guid.NewGuid());
                command.Parameters.Add("@salt", System.Data.SqlDbType.VarBinary, 16).Value = RandomNumberGenerator.GetBytes(16);
                command.Parameters.Add("@wrapped", System.Data.SqlDbType.VarBinary, 32).Value = RandomNumberGenerator.GetBytes(32);
                await command.ExecuteNonQueryAsync(cancellationToken);
                accounts.Add((index, email, account, vault));
            }
            await using (var consume = connection.CreateCommand())
            {
                consume.Transaction = transaction;
                consume.CommandText = "UPDATE bootstrap_state SET consumed_utc=SYSDATETIMEOFFSET() WHERE singleton=1 AND consumed_utc IS NULL;";
                await consume.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
        }

        var result = new List<SeededAccount>();
        using var gate = new SemaphoreSlim(parallelism);
        var tasks = accounts.Select(async account =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var session = await sessions.CreateSessionAsync(account.AccountId, cancellationToken)
                    ?? throw new InvalidOperationException("Não foi possível criar a sessão sintética.");
                var ids = new List<Guid>();
                for (var r = 0; r < recordsPerVault; r++)
                {
                    var id = Guid.NewGuid();
                    var outcome = await records.CreateAsync(account.AccountId, account.VaultId, EncryptedVaultRecordType.VaultEntry, id, 1,
                        RandomNumberGenerator.GetBytes(envelopeBytes), quotaBytes, cancellationToken);
                    if (outcome != EncryptedVaultRecordMutationResult.Applied)
                        throw new InvalidOperationException("Registo sintético recusado durante a semente: " + outcome);
                    ids.Add(id);
                }
                lock (result) result.Add(new SeededAccount(account.Index, account.Email, account.AccountId, account.VaultId, session.Token, ids));
            }
            finally { gate.Release(); }
        });
        await Task.WhenAll(tasks);
        return new SeedResult(result.Count, quotaBytes, result.OrderBy(a => a.Index).ToArray(), loginPassword);
    }

    private async Task<int> CountAccountsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM accounts;";
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }
}
