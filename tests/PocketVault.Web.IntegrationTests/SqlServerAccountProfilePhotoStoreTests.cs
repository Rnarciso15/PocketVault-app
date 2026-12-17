// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerAccountProfilePhotoStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private SqlServerAccountProfilePhotoStore _store = null!;
    private CustomerAccountPair _accounts = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _store = new SqlServerAccountProfilePhotoStore(_fixture.ConnectionString);
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Photo_bytes_are_lazy_and_isolated_by_authenticated_account_id()
    {
        var original = SyntheticJpeg(127);
        Assert.True(await _store.ReplaceAsync(_accounts.AccountA, original, CancellationToken.None));

        Assert.Equal(original, await _store.ReadAsync(_accounts.AccountA, CancellationToken.None));
        Assert.Null(await _store.ReadAsync(_accounts.AccountB, CancellationToken.None));

        var replacement = SyntheticJpeg(81);
        Assert.True(await _store.ReplaceAsync(_accounts.AccountA, replacement, CancellationToken.None));
        Assert.Equal(replacement, await _store.ReadAsync(_accounts.AccountA, CancellationToken.None));
    }

    [Fact]
    public async Task Removal_is_idempotent_and_does_not_remove_another_accounts_photo()
    {
        var photoA = SyntheticJpeg(12);
        var photoB = SyntheticJpeg(44);
        await _store.ReplaceAsync(_accounts.AccountA, photoA, CancellationToken.None);
        await _store.ReplaceAsync(_accounts.AccountB, photoB, CancellationToken.None);

        await _store.RemoveAsync(_accounts.AccountA, CancellationToken.None);
        await _store.RemoveAsync(_accounts.AccountA, CancellationToken.None);

        Assert.Null(await _store.ReadAsync(_accounts.AccountA, CancellationToken.None));
        Assert.Equal(photoB, await _store.ReadAsync(_accounts.AccountB, CancellationToken.None));
    }

    [Fact]
    public async Task Schema_stores_only_account_id_and_blob_and_refuses_more_than_50000_bytes()
    {
        Assert.Equal(2, await ScalarAsync("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.account_profile_photos');"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.account_profile_photos') AND name=N'CK_account_profile_photos_size' AND is_disabled=0 AND is_not_trusted=0;"));

        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO dbo.account_profile_photos(account_id,photo_data) VALUES(@account,@photo);";
        command.Parameters.AddWithValue("@account", _accounts.AccountA);
        command.Parameters.Add("@photo", System.Data.SqlDbType.VarBinary, -1).Value = new byte[50_001];
        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(547, error.Number);
    }

    [Fact]
    public async Task Inactive_account_cannot_receive_a_photo()
    {
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE dbo.accounts SET status=2 WHERE account_id=@account;";
            command.Parameters.AddWithValue("@account", _accounts.AccountA);
            await command.ExecuteNonQueryAsync();
        }

        Assert.False(await _store.ReplaceAsync(_accounts.AccountA, SyntheticJpeg(2), CancellationToken.None));
        Assert.Null(await _store.ReadAsync(_accounts.AccountA, CancellationToken.None));
    }

    private async Task<int> ScalarAsync(string query)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static byte[] SyntheticJpeg(byte marker) => [0xff, 0xd8, 0xff, 0xd9, marker];
}
