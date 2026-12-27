// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Application.Accounts;
using PocketVault.Application.Sharing;
using PocketVault.Core.Vaults;
using PocketVault.Core.Sharing;
using PocketVault.Sync;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Quotas;
using PocketVault.Web.Infrastructure.SqlServer;
using ServerSharing = PocketVault.Web.Application.Sharing;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Ponta a ponta com duas contas fictícias: o serviço de partilha do Desktop, o transporte HTTP real (DesktopSharingGateway), as rotas
/// Desktop do servidor e o SQL Server real (Docker/LocalDB descartável). Só circulam chaves públicas, blobs cifrados e envolventes opacas.
/// </summary>
public sealed class DesktopSharingEndToEndTests : IAsyncLifetime
{
    private const string AliceToken = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string BobToken = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private readonly List<IDisposable> _gateways = [];
    private static readonly SharedCredential Credential = new("Synthetic site", "alice@example.test", "NOT-A-REAL-PASSWORD", "https://example.test", "synthetic");

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.UseSetting("PocketVault:Sharing:Enabled", "true");
            builder.UseSetting("PocketVault:Sharing:DesktopEnabled", "true");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDesktopAccountAuthStore>();
                services.AddSingleton<IDesktopAccountAuthStore>(_ => new Devices(new()
                {
                    [AliceToken] = Session(_accounts.AccountA), [BobToken] = Session(_accounts.AccountB)
                }));
                services.RemoveAll<IAuthStore>();
                services.AddSingleton<IAuthStore>(_ => new SqlServerAuthStore(_fixture.ConnectionString));
                services.RemoveAll<ServerSharing.ISharingStore>();
                services.AddSingleton<ServerSharing.ISharingStore>(_ => new SqlServerSharingStore(_fixture.ConnectionString));
                services.RemoveAll<ServerSharing.SharingService>();
                services.AddSingleton(sp => new ServerSharing.SharingService(sp.GetRequiredService<ServerSharing.ISharingStore>(),
                    new CloudTechnicalQuotas { MaxActiveSharesSent = 5, MaxActiveSharesReceived = 5 }, TimeProvider.System));
            });
        });
    }

    public async Task DisposeAsync()
    {
        foreach (var gateway in _gateways) gateway.Dispose();
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    private static DesktopAccountDeviceSession Session(Guid account) =>
        new(account, Guid.NewGuid(), "Synthetic device", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1), PocketVault.Core.Accounts.DesktopAccountProtocol.SharingScope);

    private sealed class Endpoint : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult<DesktopServerEndpoint?>(new DesktopServerEndpoint(new Uri("https://localhost/")));
        public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Pins : IContactTrustStore
    {
        private readonly Dictionary<(Guid, Guid), ContactPin> _pins = [];
        public Task<ContactPin?> GetAsync(Guid own, Guid contact, CancellationToken ct) => Task.FromResult(_pins.GetValueOrDefault((own, contact)));
        public Task SetAsync(Guid own, Guid contact, ContactPin pin, CancellationToken ct) { _pins[(own, contact)] = pin; return Task.CompletedTask; }
        public Task DeleteAsync(Guid own, Guid contact, CancellationToken ct) { _pins.Remove((own, contact)); return Task.CompletedTask; }
    }

    private sealed class Devices(Dictionary<string, DesktopAccountDeviceSession> sessions) : IDesktopAccountAuthStore
    {
        public Task<bool> IssueCodeAsync(Guid accountId, string webSessionToken, DesktopAccountAuthorizationRequest request, byte[] codeHash, TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<DesktopAccountDeviceSession?> ExchangeCodeAsync(byte[] codeHash, string clientId, string redirectUri, string state, string challenge, Guid deviceId, byte[] tokenHash, TimeSpan lifetime, CancellationToken cancellationToken, string scope) => Task.FromResult<DesktopAccountDeviceSession?>(null);
        public Task<DesktopAccountDeviceSession?> ResolveTokenAsync(string token, CancellationToken cancellationToken) => Task.FromResult(sessions.GetValueOrDefault(token));
        public Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private DesktopSharingService Person(string token, byte[] vault)
    {
        var vaultId = token == AliceToken ? _accounts.VaultA : _accounts.VaultB;
        var gateway = new DesktopSharingGateway(new Endpoint(), _factory.Server.CreateHandler());
        _gateways.Add(gateway);
        return new DesktopSharingService(gateway, new Pins(), _ => Task.FromResult<DesktopAccountCredential?>(new DesktopAccountCredential(Guid.NewGuid(), token, DateTimeOffset.UtcNow.AddDays(1))),
            (id, _) => Task.FromResult(new SharingWrapKey(vaultId, SharingIdentityCodec.DeriveWrapKey(vault, id))));
    }

    [Fact]
    public async Task Two_fictitious_accounts_share_block_rotate_and_revoke_through_the_real_server_and_database()
    {
        var aliceVault = RandomNumberGenerator.GetBytes(32); var bobVault = RandomNumberGenerator.GetBytes(32);
        var alice = Person(AliceToken, aliceVault); var bob = Person(BobToken, bobVault);
        Assert.Equal(SharingIdentityState.Ready, await alice.EnsureIdentityAsync(default));
        Assert.Equal(SharingIdentityState.Ready, await bob.EnsureIdentityAsync(default));
        Assert.Equal(_accounts.AccountA, alice.AccountId);

        // Primeira partilha: exige verificação explícita; o servidor nunca vê a credencial.
        var contact = await alice.LookupContactAsync(bob.OwnContactCode(), default);
        Assert.Equal(ContactTrust.Unverified, contact.Trust);
        await Assert.ThrowsAsync<SharingException>(() => alice.ShareCredentialAsync(Credential, contact, 7, default));
        await alice.ConfirmContactAsync(contact.Identity, default);
        var shareId = await alice.ShareCredentialAsync(Credential, contact, 7, default);
        var stored = (byte[])(await SqlBytes(shareId))!;
        Assert.DoesNotContain("NOT-A-REAL-PASSWORD", System.Text.Encoding.UTF8.GetString(stored));

        var received = Assert.Single(await bob.ListReceivedAsync(default));
        await Assert.ThrowsAsync<SharingException>(() => bob.OpenAsync(received, default));
        await bob.VerifySenderByCodeAsync(alice.AccountId, alice.OwnContactCode(), default);
        Assert.Equal(Credential, await bob.OpenAsync(received, default));
        Assert.True(await bob.AcceptAsync(shareId, default));
        Assert.Equal("accepted", Assert.Single(await alice.ListSentAsync(default)).State);

        // A identidade recupera-se noutro dispositivo com o mesmo cofre e nunca com outro.
        var newDevice = Person(AliceToken, aliceVault);
        Assert.Equal(SharingIdentityState.Ready, await newDevice.EnsureIdentityAsync(default));
        Assert.Equal(alice.OwnContactCode(), newDevice.OwnContactCode());
        Assert.Equal(SharingIdentityState.Unrecoverable, await Person(AliceToken, RandomNumberGenerator.GetBytes(32)).EnsureIdentityAsync(default));

        // Revogar impede novos acessos; o servidor reduz o payload ao resíduo.
        Assert.True(await alice.RevokeAsync(shareId, default));
        Assert.Empty(await bob.ListReceivedAsync(default));
        Assert.Equal(ShareStorageResidue, (await SqlBytes(shareId))!.Length);

        // Bloqueio: o remetente recebe a mesma resposta neutra de um destinatário indisponível.
        Assert.True(await bob.BlockSenderAsync(alice.AccountId, default));
        Assert.Equal("recipient-unavailable", (await Assert.ThrowsAsync<SharingException>(() => alice.ShareCredentialAsync(Credential, contact, null, default))).Code);
        Assert.True(await bob.UnblockSenderAsync(alice.AccountId, default));
        var second = await alice.ShareCredentialAsync(Credential, contact, null, default);

        // Rodar a identidade do destinatário recusa as partilhas obsoletas e a do remetente revoga as enviadas.
        Assert.Equal(SharingIdentityState.Ready, await bob.RotateIdentityAsync(default));
        Assert.Empty(await bob.ListReceivedAsync(default));
        Assert.Null(await SqlBytes(second));
        Assert.Equal("recipient-unavailable", (await Assert.ThrowsAsync<SharingException>(() => alice.ShareCredentialAsync(Credential, contact, null, default))).Code);
        var freshContact = await alice.LookupSenderAsync(bob.AccountId, default);
        Assert.Equal(ContactTrust.Changed, freshContact.Trust);
        Assert.Equal("identity-changed", (await Assert.ThrowsAsync<SharingException>(() => alice.ShareCredentialAsync(Credential, freshContact, null, default))).Code);
    }

    private const int ShareStorageResidue = ServerSharing.ShareStorage.RevokedPayloadBytes;

    private async Task<byte[]?> SqlBytes(Guid shareId)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM dbo.account_shares WHERE share_id=@s";
        command.Parameters.AddWithValue("@s", shareId);
        return await command.ExecuteScalarAsync() as byte[];
    }
}
