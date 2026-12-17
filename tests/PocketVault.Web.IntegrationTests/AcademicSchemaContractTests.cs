// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Infrastructure.SqlServer;
namespace PocketVault.Web.IntegrationTests;

public sealed class AcademicSchemaContractTests:IAsyncLifetime
{
    private readonly SqlServerDisposableFixture fixture=new();
    public async Task InitializeAsync(){await fixture.InitializeAsync();await new SqlServerAuthSchemaMigrator(new(fixture.ConnectionString)).MigrateAsync();}
    public Task DisposeAsync()=>fixture.DisposeAsync();
    [Fact]
    public async Task ReadinessRejectsBroadenedExtensionScopeConstraint()
    {
        await using var connection=await SqlServerTestConnection.OpenAsync(fixture);
        await SqlServerSchemaContract.EnsurePostBaselineContractAsync(connection,default);
        await using var command=connection.CreateCommand();
        command.CommandText="ALTER TABLE dbo.extension_grants DROP CONSTRAINT CK_extension_grants_scope; ALTER TABLE dbo.extension_grants WITH CHECK ADD CONSTRAINT CK_extension_grants_scope CHECK(scope IS NOT NULL);";
        await command.ExecuteNonQueryAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(()=>SqlServerSchemaContract.EnsurePostBaselineContractAsync(connection,default));
    }
}
