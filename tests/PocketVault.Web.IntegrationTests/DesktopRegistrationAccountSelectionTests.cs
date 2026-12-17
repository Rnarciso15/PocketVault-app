// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Achado I1 (2026-11-18) e ligação de dispositivo (ADR-0062, adenda de 2026-11-18): a conta vem do token de dispositivo, o
/// cofre tem de lhe pertencer antes de qualquer TOTP e as falhas contam por origem+conta. Dados sintéticos; base descartável
/// (LocalDB).
/// </summary>
public sealed class DesktopRegistrationAccountSelectionTests : IAsyncLifetime
{
    private const string Password = "Synthetic account password 2026!";
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _initialVault = Guid.NewGuid();
    private readonly Guid _ownVault = Guid.NewGuid();
    private readonly Guid _legacyVault = Guid.NewGuid();
    private readonly Guid _device = Guid.NewGuid();
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(20);
    private readonly PasswordHasher<AccountIdentity> _hasher = new();
    private Guid _owner, _guest, _legacy;
    private DesktopClientService _service = null!;
    private TotpOriginGuard _guard = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _owner = Guid.NewGuid(); _guest = Guid.NewGuid(); _legacy = Guid.NewGuid();
        await SeedAsync(_owner, "owner@example.test", _initialVault, password: true);
        await SeedAsync(_guest, "guest@example.test", _ownVault, password: true);
        await SeedAsync(_legacy, null, _legacyVault, password: false);
        await SeedDeviceAsync(_owner, _device);

        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        var totp = new TotpAccountService(new SqlServerTotpStore(_fixture.ConnectionString, _initialVault), auth,
            new IdentityProtector(), new NoQr(), NullLogger<TotpAccountService>.Instance);
        _guard = new TotpOriginGuard();
        var clients = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        _service = new DesktopClientService(totp, new VaultAuthorizationService(auth), clients, _guard);
    }

    public async Task DisposeAsync()
    {
        CryptographicOperations.ZeroMemory(_secret);
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task The_owner_of_the_vault_registers_with_the_device_link_and_the_account_totp()
    {
        var result = await _service.RegisterAsync(_owner, _device, _initialVault, Guid.NewGuid(), "Synthetic PC", NextCode(), CancellationToken.None);

        Assert.Equal(DesktopClientRegistrationOutcome.Registered, result.Outcome);
        Assert.NotNull(result.Token);
    }

    [Fact]
    public async Task A_guest_account_with_its_own_vault_registers_with_its_own_device_link()
    {
        var guestDevice = Guid.NewGuid();
        await SeedDeviceAsync(_guest, guestDevice);

        var result = await _service.RegisterAsync(_guest, guestDevice, _ownVault, Guid.NewGuid(), "Synthetic guest PC", NextCode(), CancellationToken.None);

        Assert.Equal(DesktopClientRegistrationOutcome.Registered, result.Outcome);
    }

    [Fact]
    public async Task A_vault_the_account_does_not_own_is_rejected_before_the_totp_is_tried()
    {
        var guestDevice = Guid.NewGuid();
        await SeedDeviceAsync(_guest, guestDevice);

        var result = await _service.RegisterAsync(_guest, guestDevice, _initialVault, Guid.NewGuid(), "Synthetic PC", NextCode(), CancellationToken.None);

        Assert.Equal(DesktopClientRegistrationOutcome.Rejected, result.Outcome);
        Assert.Equal((0, 0L), await CounterAsync(_guest));
        Assert.Equal((0, 0L), await CounterAsync(_owner));
    }

    [Fact]
    public async Task A_device_that_does_not_belong_to_the_account_never_registers_a_client()
    {
        // O dispositivo é do titular; a conta convidada não pode usá-lo, mesmo com o cofre e o código certos.
        var result = await _service.RegisterAsync(_guest, _device, _ownVault, Guid.NewGuid(), "Synthetic PC", NextCode(), CancellationToken.None);

        Assert.Equal(DesktopClientRegistrationOutcome.Rejected, result.Outcome);
        Assert.Null(result.Token);
    }

    [Fact]
    public async Task Wrong_codes_on_one_account_never_touch_another_accounts_counter()
    {
        var guestDevice = Guid.NewGuid();
        await SeedDeviceAsync(_guest, guestDevice);
        for (var attempt = 0; attempt < 12; attempt++)
            await _service.RegisterAsync(_guest, guestDevice, _ownVault, Guid.NewGuid(), "Synthetic PC", "000000", CancellationToken.None, origin: "anon");

        Assert.Equal((0, 0L), await CounterAsync(_owner));
        var registered = await _service.RegisterAsync(_owner, _device, _initialVault, Guid.NewGuid(), "Synthetic PC", NextCode(),
            CancellationToken.None, origin: "owner-device");
        Assert.Equal(DesktopClientRegistrationOutcome.Registered, registered.Outcome);
    }

    [Fact]
    public async Task One_origin_is_stopped_before_it_can_lock_the_account_and_another_origin_still_registers()
    {
        for (var attempt = 0; attempt < TotpOriginGuard.DefaultMaximumFailures; attempt++)
            Assert.Equal(DesktopClientRegistrationOutcome.Rejected, (await _service.RegisterAsync(_owner, _device, _initialVault, Guid.NewGuid(),
                "Synthetic PC", "000000", CancellationToken.None, origin: "attacker")).Outcome);

        // A origem esgotou o seu balde: o pedido seguinte nem toca no contador da conta.
        Assert.Equal(DesktopClientRegistrationOutcome.Locked, (await _service.RegisterAsync(_owner, _device, _initialVault, Guid.NewGuid(),
            "Synthetic PC", NextCode(), CancellationToken.None, origin: "attacker")).Outcome);
        var (failures, _) = await CounterAsync(_owner);
        Assert.Equal(TotpOriginGuard.DefaultMaximumFailures, failures);
        Assert.True(failures < TotpPolicy.MaximumFailures);

        Assert.Equal(DesktopClientRegistrationOutcome.Registered, (await _service.RegisterAsync(_owner, _device, _initialVault, Guid.NewGuid(),
            "Synthetic PC", NextCode(), CancellationToken.None, origin: "owner-device")).Outcome);
    }

    [Fact]
    public async Task Empty_identifiers_are_rejected_without_touching_any_counter()
    {
        Assert.Equal(DesktopClientRegistrationOutcome.Rejected, (await _service.RegisterAsync(Guid.Empty, _device, _initialVault, Guid.NewGuid(),
            "Synthetic PC", NextCode(), CancellationToken.None)).Outcome);
        Assert.Equal(DesktopClientRegistrationOutcome.Rejected, (await _service.RegisterAsync(_owner, Guid.Empty, _initialVault, Guid.NewGuid(),
            "Synthetic PC", NextCode(), CancellationToken.None)).Outcome);
        Assert.Equal((0, 0L), await CounterAsync(_owner));
    }

    private string NextCode() => Totp.Compute(_secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    private async Task<(int Failed, long LastStep)> CounterAsync(Guid account)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT failed_attempts, last_step FROM totp_credentials WHERE account_id=@a;";
        command.Parameters.Add("@a", System.Data.SqlDbType.UniqueIdentifier).Value = account;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt32(0), reader.GetInt64(1));
    }

    private async Task SeedDeviceAsync(Guid account, Guid device)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO desktop_account_devices(account_id,device_id,device_name,token_hash,created_utc,expires_utc,scope)
            VALUES(@a,@d,N'Synthetic device',@h,SYSDATETIMEOFFSET(),DATEADD(day,30,SYSDATETIMEOFFSET()),N'account.profile account.device');
            """;
        command.Parameters.Add("@a", System.Data.SqlDbType.UniqueIdentifier).Value = account;
        command.Parameters.Add("@d", System.Data.SqlDbType.UniqueIdentifier).Value = device;
        command.Parameters.Add("@h", System.Data.SqlDbType.VarBinary, 32).Value = RandomNumberGenerator.GetBytes(32);
        await command.ExecuteNonQueryAsync();
    }

    private async Task SeedAsync(Guid account, string? email, Guid vault, bool password)
    {
        var normalized = email is null ? null : AccountEmail.Normalize(email);
        var hash = password ? _hasher.HashPassword(new AccountIdentity(account, normalized, null, false), Password) : null;
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@a,N'Synthetic',1,@e,@p);
            INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc)
              SELECT @a,@e,NEWID(),'verify',SYSDATETIMEOFFSET() WHERE @e IS NOT NULL;
            INSERT INTO vaults(vault_id) VALUES(@v);
            INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@a,@v,1);
            INSERT INTO totp_credentials(account_id,secret_protected,confirmed_utc,last_step) VALUES(@a,@s,SYSDATETIMEOFFSET(),0);
            """;
        command.Parameters.Add("@a", System.Data.SqlDbType.UniqueIdentifier).Value = account;
        command.Parameters.Add("@v", System.Data.SqlDbType.UniqueIdentifier).Value = vault;
        command.Parameters.Add("@e", System.Data.SqlDbType.NVarChar, 320).Value = (object?)normalized ?? DBNull.Value;
        command.Parameters.Add("@p", System.Data.SqlDbType.NVarChar, 512).Value = (object?)hash ?? DBNull.Value;
        command.Parameters.Add("@s", System.Data.SqlDbType.VarBinary, 256).Value = _secret;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class IdentityProtector : ITotpSecretProtector
    {
        public byte[] Protect(ReadOnlySpan<byte> value) => value.ToArray();
        public byte[]? Unprotect(byte[] protectedValue) => protectedValue.ToArray();
    }

    private sealed class NoQr : ITotpQrRenderer { public string[] Rows(string text) => []; }
}
