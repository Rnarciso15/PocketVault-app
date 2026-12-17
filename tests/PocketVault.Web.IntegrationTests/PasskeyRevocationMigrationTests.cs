// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class PasskeyRevocationMigrationTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Migration_invalidates_preexisting_passkey_challenges_and_adds_revocation_clock()
    {
        var challenge = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        try
        {
            await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    DELETE FROM web_schema_migrations WHERE migration_id=N'20261105_authentication_revocation_epoch';
                    ALTER TABLE accounts DROP COLUMN auth_revoked_utc;
                    ALTER TABLE webauthn_challenges DROP COLUMN created_utc;
                    INSERT INTO webauthn_challenges(challenge_id,challenge,purpose,options_json,account_id,expires_utc,consumed_utc)
                    VALUES(@id,@challenge,2,N'{}',NULL,DATEADD(minute,5,SYSDATETIMEOFFSET()),NULL);
                    """;
                command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = Guid.NewGuid();
                command.Parameters.Add("@challenge", SqlDbType.VarBinary, 1024).Value = challenge;
                await command.ExecuteNonQueryAsync();
            }

            await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();

            await using var verifyConnection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var verify = verifyConnection.CreateCommand();
            verify.CommandText = "SELECT COUNT(*) FROM webauthn_challenges;";
            Assert.Equal(0, Convert.ToInt32(await verify.ExecuteScalarAsync()));
            await SqlServerSchemaContract.EnsureAuthRevocationContractAsync(verifyConnection, CancellationToken.None);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(challenge); }
    }
}
