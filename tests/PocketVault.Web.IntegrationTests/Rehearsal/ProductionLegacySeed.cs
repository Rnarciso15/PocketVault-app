// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests.Rehearsal;

/// <summary>Credenciais sintéticas do Owner semeado (só existem em memória e na base descartável do ensaio).</summary>
public sealed record ProductionLegacyOwner(Guid AccountId, Guid VaultId, string Email, string Password, byte[] TotpSecret);

/// <summary>
/// Dados sintéticos equivalentes ao que a leitura (só leitura, via painel) de 2026-11-25 mostrou na base de produção real:
/// 1 conta (o proprietário) com password e TOTP, 1 <c>account_login_challenges</c>, 27 linhas de <c>admin_auth_audit</c>,
/// <c>bootstrap_state</c> consumido, o <c>commercial_catalog_active</c> inicial, 0 registos cifrados, 0 documentos.
/// SUPOSIÇÕES (não observadas): o Owner tem um cofre (cabeçalho e estado, sem registos), sessões web, 10 códigos de recuperação
/// e nenhum administrador em <c>admin_principals</c> (as 27 linhas de auditoria têm <c>administrator_id</c> nulo). Nada é real:
/// o email usa o domínio reservado <c>example.invalid</c>; a password e o segredo TOTP são aleatórios por execução.
/// Só usa colunas do esquema de outubro (sem <c>email_verified</c>, sem <c>account_email_proofs</c>).
/// </summary>
public static class ProductionLegacySeed
{
    public const int AdminAuditRows = 27;

    /// <summary>Segredo TOTP guardado tal como o IdentityTotpSecretProtector de teste o protege (identidade).</summary>
    public static async Task<ProductionLegacyOwner> SeedAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        var owner = new ProductionLegacyOwner(Guid.NewGuid(), Guid.NewGuid(), "owner-" + Guid.NewGuid().ToString("N")[..8] + "@example.invalid",
            "Synthetic owner password " + Guid.NewGuid().ToString("N"), System.Security.Cryptography.RandomNumberGenerator.GetBytes(20));
        var hash = new PasswordHasher<AccountIdentity>().HashPassword(new AccountIdentity(owner.AccountId, owner.Email, null, false), owner.Password);
        var now = DateTimeOffset.UtcNow;

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        async Task ExecAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var command = new SqlCommand(sql, connection, transaction);
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await ExecAsync("INSERT accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@a,N'Owner Sintético',1,@e,@h);",
            ("@a", owner.AccountId), ("@e", owner.Email), ("@h", hash));
        await ExecAsync("INSERT totp_credentials(account_id,secret_protected,confirmed_utc,last_step) VALUES(@a,@s,@n,0);",
            ("@a", owner.AccountId), ("@s", owner.TotpSecret), ("@n", now.AddDays(-30)));
        await ExecAsync("INSERT vaults(vault_id) VALUES(@v); INSERT vault_memberships(account_id,vault_id,role) VALUES(@a,@v,1);" +
            "INSERT vault_headers(vault_id,format_version,schema_version,kdf_algorithm,kdf_memory_kib,kdf_iterations,kdf_parallelism,salt,vault_key_id,wrapped_vault_key,created_utc)" +
            " VALUES(@v,1,1,1,19456,2,1,CRYPT_GEN_RANDOM(16),NEWID(),CRYPT_GEN_RANDOM(60),@n);" +
            "INSERT vault_state(vault_id,store_version) VALUES(@v,0);",
            ("@a", owner.AccountId), ("@v", owner.VaultId), ("@n", now.AddDays(-30)));
        await ExecAsync("INSERT web_sessions(token_hash,account_id,created_utc,expires_utc,revoked_utc) VALUES" +
            "(CRYPT_GEN_RANDOM(32),@a,@old,@oldx,@oldx),(CRYPT_GEN_RANDOM(32),@a,@n,@x,NULL);",
            ("@a", owner.AccountId), ("@old", now.AddDays(-20)), ("@oldx", now.AddDays(-19)), ("@n", now.AddHours(-2)), ("@x", now.AddDays(6)));
        await ExecAsync("INSERT account_login_challenges(challenge_id,account_id,created_utc,expires_utc,consumed_utc) VALUES(NEWID(),@a,@c,@x,@c);",
            ("@a", owner.AccountId), ("@c", now.AddHours(-2)), ("@x", now.AddHours(-2).AddMinutes(5)));
        await ExecAsync("INSERT account_recovery_codes(account_id,code_hash,created_utc,consumed_utc) " +
            "SELECT TOP (10) @a,CRYPT_GEN_RANDOM(32),@n,CASE WHEN ROW_NUMBER() OVER (ORDER BY (SELECT 1))=1 THEN @n ELSE NULL END FROM sys.all_objects;",
            ("@a", owner.AccountId), ("@n", now.AddDays(-30)));
        await ExecAsync("UPDATE bootstrap_state SET consumed_utc=@n WHERE singleton=1;", ("@n", now.AddDays(-30)));
        await ExecAsync("DECLARE @i int=0; WHILE @i<@rows BEGIN INSERT admin_auth_audit(audit_id,administrator_id,event_type,at_utc,operator_hash,reason_hash) " +
            "VALUES(NEWID(),NULL,CASE WHEN @i%3=0 THEN N'login-failed' WHEN @i%3=1 THEN N'mfa-failed' ELSE N'bootstrap-denied' END,DATEADD(minute,-@i*7,@n),CRYPT_GEN_RANDOM(32),NULL); SET @i+=1; END",
            ("@rows", AdminAuditRows), ("@n", now));
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return owner;
    }
}
