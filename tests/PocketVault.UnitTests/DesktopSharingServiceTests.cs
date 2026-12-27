// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Accounts;
using PocketVault.Application.Sharing;
using PocketVault.Core.Sharing;
using Xunit;

namespace PocketVault.UnitTests;

/// <summary>Partilha no Desktop entre duas contas fictícias, com um servidor simulado que só guarda bytes opacos (ADR-0100).</summary>
public sealed class DesktopSharingServiceTests
{
    private static readonly Guid AliceId = Guid.Parse("0f1e2d3c-4b5a-4968-8776-655443322110");
    private static readonly Guid BobId = Guid.Parse("a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d");
    private static readonly SharedCredential Credential = new("Synthetic site", "alice@example.test", "NOT-A-REAL-PASSWORD", "https://example.test", "synthetic");

    private sealed class Pins : IContactTrustStore
    {
        private readonly Dictionary<(Guid, Guid), ContactPin> _pins = [];
        public Task<ContactPin?> GetAsync(Guid own, Guid contact, CancellationToken ct) => Task.FromResult(_pins.GetValueOrDefault((own, contact)));
        public Task SetAsync(Guid own, Guid contact, ContactPin pin, CancellationToken ct) { _pins[(own, contact)] = pin; return Task.CompletedTask; }
        public Task DeleteAsync(Guid own, Guid contact, CancellationToken ct) { _pins.Remove((own, contact)); return Task.CompletedTask; }
    }

    private sealed class FakeServer
    {
        public readonly Dictionary<Guid, (SharingPublicIdentity Identity, byte[] Wrapped)> Identities = [];
        public readonly Dictionary<Guid, (ShareEnvelope Envelope, DateTimeOffset Created, DateTimeOffset? Accepted, bool Revoked)> Shares = [];
        public readonly HashSet<(Guid Blocker, Guid Sender)> Blocks = [];
        /// <summary>Cofre que o servidor atribui a cada conta; sem entrada, a conta não tem cofre na nuvem.</summary>
        public readonly Dictionary<Guid, Guid> Vaults = [];
        public Gateway For(Guid account) => new(this, account);
    }

    private sealed class Gateway(FakeServer server, Guid account) : IDesktopSharingGateway
    {
        public Task<Guid> GetAccountAsync(DesktopAccountCredential c, CancellationToken ct) => Task.FromResult(account);
        public Task<Guid?> GetAccountVaultAsync(DesktopAccountCredential c, CancellationToken ct) =>
            Task.FromResult(server.Vaults.TryGetValue(account, out var vault) ? vault : (Guid?)null);
        public Task<RemoteOwnIdentity?> GetOwnIdentityAsync(DesktopAccountCredential c, CancellationToken ct) =>
            Task.FromResult(server.Identities.TryGetValue(account, out var i) ? new RemoteOwnIdentity(i.Identity, i.Wrapped) : null);
        public Task<bool> PutIdentityAsync(DesktopAccountCredential c, SharingPublicIdentity identity, byte[] wrapped, CancellationToken ct)
        {
            var current = server.Identities.TryGetValue(account, out var i) ? i.Identity.KeyVersion : 0;
            if (identity.KeyVersion != current + 1) return Task.FromResult(false);
            server.Identities[account] = (identity, wrapped);
            foreach (var key in server.Shares.Keys.ToArray()) if (server.Shares[key].Envelope.OwnerAccountId == account && current > 0) server.Shares[key] = server.Shares[key] with { Revoked = true };
            return Task.FromResult(true);
        }
        public Task<SharingPublicIdentity?> GetContactAsync(DesktopAccountCredential c, Guid id, CancellationToken ct) =>
            Task.FromResult(server.Identities.TryGetValue(id, out var i) ? i.Identity : null);
        public Task<CreateShareResult> CreateShareAsync(DesktopAccountCredential c, ShareEnvelope e, CancellationToken ct)
        {
            if (!server.Identities.ContainsKey(e.RecipientAccountId) || server.Blocks.Contains((e.RecipientAccountId, account))) return Task.FromResult(CreateShareResult.RecipientUnavailable);
            server.Shares[e.ShareId] = (e, DateTimeOffset.UtcNow, null, false);
            return Task.FromResult(CreateShareResult.Created);
        }
        public Task<IReadOnlyList<RemoteSentShare>> ListSentAsync(DesktopAccountCredential c, CancellationToken ct) => Task.FromResult<IReadOnlyList<RemoteSentShare>>(server.Shares.Values
            .Where(s => s.Envelope.OwnerAccountId == account).Select(s => new RemoteSentShare(s.Envelope.ShareId, s.Envelope.RecipientAccountId, (byte)s.Envelope.ItemType, s.Envelope.ItemVersion,
                s.Revoked ? "revoked" : s.Accepted is null ? "pending" : "accepted", s.Created, null, null, s.Accepted)).ToList());
        public Task<IReadOnlyList<RemoteReceivedShare>> ListReceivedAsync(DesktopAccountCredential c, CancellationToken ct) => Task.FromResult<IReadOnlyList<RemoteReceivedShare>>(server.Shares.Values
            .Where(s => s.Envelope.RecipientAccountId == account && !s.Revoked).Select(s => new RemoteReceivedShare(s.Envelope, s.Created, null, s.Accepted)).ToList());
        public Task<bool> RevokeAsync(DesktopAccountCredential c, Guid id, CancellationToken ct)
        {
            if (!server.Shares.TryGetValue(id, out var s) || s.Envelope.OwnerAccountId != account) return Task.FromResult(false);
            server.Shares[id] = s with { Revoked = true }; return Task.FromResult(true);
        }
        public Task<bool> DeclineAsync(DesktopAccountCredential c, Guid id, CancellationToken ct) =>
            Task.FromResult(server.Shares.TryGetValue(id, out var s) && s.Envelope.RecipientAccountId == account && server.Shares.Remove(id));
        public Task<bool> AcceptAsync(DesktopAccountCredential c, Guid id, CancellationToken ct)
        {
            if (!server.Shares.TryGetValue(id, out var s) || s.Envelope.RecipientAccountId != account || s.Revoked) return Task.FromResult(false);
            server.Shares[id] = s with { Accepted = DateTimeOffset.UtcNow }; return Task.FromResult(true);
        }
        public Task<IReadOnlyList<Guid>> ListBlockedAsync(DesktopAccountCredential c, CancellationToken ct) => Task.FromResult<IReadOnlyList<Guid>>(server.Blocks.Where(b => b.Blocker == account).Select(b => b.Sender).ToList());
        public Task<bool> BlockAsync(DesktopAccountCredential c, Guid sender, CancellationToken ct)
        {
            server.Blocks.Add((account, sender));
            foreach (var key in server.Shares.Where(s => s.Value.Envelope.OwnerAccountId == sender && s.Value.Envelope.RecipientAccountId == account).Select(s => s.Key).ToArray()) server.Shares.Remove(key);
            return Task.FromResult(true);
        }
        public Task<bool> UnblockAsync(DesktopAccountCredential c, Guid sender, CancellationToken ct) => Task.FromResult(server.Blocks.Remove((account, sender)));
    }

    // Nos testes, o cofre da conta tem o mesmo identificador que a conta; os outros casos passam openVault.
    private static DesktopSharingService Person(FakeServer server, Guid account, byte[]? vault = null, IContactTrustStore? pins = null, Guid? openVault = null)
    {
        var key = vault ?? RandomNumberGenerator.GetBytes(32);
        server.Vaults.TryAdd(account, account);
        return new(server.For(account), pins ?? new Pins(), _ => Task.FromResult<DesktopAccountCredential?>(new DesktopAccountCredential(Guid.NewGuid(), "synthetic-token", DateTimeOffset.UtcNow.AddDays(1))),
            (id, _) => Task.FromResult(new SharingWrapKey(openVault ?? account, SharingIdentityCodec.DeriveWrapKey(key, id))));
    }

    private static byte[] Vault() => RandomNumberGenerator.GetBytes(32);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_open_vault_never_publishes_an_identity(bool accountHasCloudVault)
    {
        var server = new FakeServer();
        var alice = Person(server, AliceId, openVault: Guid.NewGuid());
        if (!accountHasCloudVault) server.Vaults.Remove(AliceId);

        var error = await Assert.ThrowsAsync<SharingException>(() => alice.EnsureIdentityAsync(default));

        Assert.Equal("vault-not-account", error.Code);
        Assert.Empty(server.Identities);
        Assert.False(alice.IsReady);
    }

    [Fact]
    public async Task Another_open_vault_cannot_rotate_the_identity_of_the_account()
    {
        var server = new FakeServer();
        await Person(server, AliceId).EnsureIdentityAsync(default);
        var before = server.Identities[AliceId].Identity;
        var other = Person(server, AliceId, openVault: Guid.NewGuid());

        var error = await Assert.ThrowsAsync<SharingException>(() => other.RotateIdentityAsync(default));

        Assert.Equal("vault-not-account", error.Code);
        Assert.Same(before, server.Identities[AliceId].Identity);
    }

    [Fact]
    public async Task A_cached_identity_is_dropped_when_the_account_vault_no_longer_matches()
    {
        var server = new FakeServer();
        var alice = Person(server, AliceId);
        await alice.EnsureIdentityAsync(default);
        server.Vaults[AliceId] = Guid.NewGuid();

        await Assert.ThrowsAsync<SharingException>(() => alice.EnsureIdentityAsync(default));

        Assert.False(alice.IsReady);
    }
    private static async Task<(DesktopSharingService Alice, DesktopSharingService Bob, FakeServer Server)> Pair()
    {
        var server = new FakeServer();
        var alice = Person(server, AliceId); var bob = Person(server, BobId);
        Assert.Equal(SharingIdentityState.Ready, await alice.EnsureIdentityAsync(default));
        Assert.Equal(SharingIdentityState.Ready, await bob.EnsureIdentityAsync(default));
        return (alice, bob, server);
    }

    [Fact]
    public async Task Two_accounts_share_a_credential_end_to_end_with_explicit_verification_on_both_sides()
    {
        var (alice, bob, server) = await Pair();
        var contact = await alice.LookupContactAsync(bob.OwnContactCode(), default);
        Assert.Equal(ContactTrust.Unverified, contact.Trust);
        Assert.Matches(@"^(\d{5} ){11}\d{5}$", contact.SafetyNumber);
        Assert.Equal("contact-unverified", (await Assert.ThrowsAsync<SharingException>(() => alice.ShareCredentialAsync(Credential, contact, 7, default))).Code);

        await alice.ConfirmContactAsync(contact.Identity, default);
        var shareId = await alice.ShareCredentialAsync(Credential, contact, 7, default);
        Assert.DoesNotContain("NOT-A-REAL-PASSWORD", Convert.ToHexString(server.Shares[shareId].Envelope.Payload) + Convert.ToBase64String(server.Shares[shareId].Envelope.Payload));

        var received = Assert.Single(await bob.ListReceivedAsync(default));
        Assert.Equal("contact-unverified", (await Assert.ThrowsAsync<SharingException>(() => bob.OpenAsync(received, default))).Code);
        var sender = await bob.LookupSenderAsync(AliceId, default);
        Assert.Equal(contact.SafetyNumber, sender.SafetyNumber);
        await Assert.ThrowsAsync<SharingException>(() => bob.VerifySenderByCodeAsync(AliceId, bob.OwnContactCode(), default));
        await bob.VerifySenderByCodeAsync(AliceId, alice.OwnContactCode(), default);
        Assert.Equal(Credential, await bob.OpenAsync(received, default));
        Assert.True(await bob.AcceptAsync(shareId, default));
        Assert.Equal("accepted", Assert.Single(await alice.ListSentAsync(default)).State);
    }

    [Fact]
    public async Task A_substituted_identity_blocks_new_shares_until_it_is_verified_again()
    {
        var (alice, bob, server) = await Pair();
        var contact = await alice.LookupContactAsync(bob.OwnContactCode(), default);
        await alice.ConfirmContactAsync(contact.Identity, default);
        // O servidor (ou um atacante) substitui a identidade de Bob por outra com a mesma conta.
        using var impostor = SharingIdentityCodec.Generate(BobId, 2);
        server.Identities[BobId] = (impostor.ToPublic(), new byte[92]);
        var swapped = await alice.LookupSenderAsync(BobId, default);
        Assert.Equal(ContactTrust.Changed, swapped.Trust);
        Assert.Equal("identity-changed", (await Assert.ThrowsAsync<SharingException>(() => alice.ShareCredentialAsync(Credential, swapped, null, default))).Code);
        // Um código antigo também não autentica a identidade nova.
        await Assert.ThrowsAsync<SharingException>(() => alice.LookupContactAsync(SharingIdentityCodec.ContactCode(contact.Identity), default));
        await alice.ConfirmContactAsync(swapped.Identity, default);
        Assert.NotEqual(Guid.Empty, await alice.ShareCredentialAsync(Credential, await alice.LookupSenderAsync(BobId, default), null, default));
    }

    [Fact]
    public async Task Blocking_removes_pending_invitations_and_hides_the_block_from_the_sender()
    {
        var (alice, bob, _) = await Pair();
        var contact = await alice.LookupContactAsync(bob.OwnContactCode(), default);
        await alice.ConfirmContactAsync(contact.Identity, default);
        await alice.ShareCredentialAsync(Credential, contact, null, default);
        Assert.True(await bob.BlockSenderAsync(AliceId, default));
        Assert.Empty(await bob.ListReceivedAsync(default));
        Assert.Equal("recipient-unavailable", (await Assert.ThrowsAsync<SharingException>(() => alice.ShareCredentialAsync(Credential, contact, null, default))).Code);
        Assert.True(await bob.UnblockSenderAsync(AliceId, default));
        await alice.ShareCredentialAsync(Credential, contact, null, default);
    }

    [Fact]
    public async Task Locking_wipes_the_keys_and_a_different_vault_cannot_recover_the_identity_nor_replace_it()
    {
        var server = new FakeServer();
        var vault = Vault();
        var alice = Person(server, AliceId, vault);
        await alice.EnsureIdentityAsync(default);
        var code = alice.OwnContactCode();
        alice.Lock();
        Assert.False(alice.IsReady);
        Assert.Equal("identity-unavailable", Assert.Throws<SharingException>(() => alice.OwnContactCode()).Code);
        // Novo dispositivo com o mesmo cofre recupera a mesma identidade.
        var again = Person(server, AliceId, vault);
        Assert.Equal(SharingIdentityState.Ready, await again.EnsureIdentityAsync(default));
        Assert.Equal(code, again.OwnContactCode());
        // Outro cofre nunca a recupera nem a substitui em silêncio.
        var stranger = Person(server, AliceId);
        Assert.Equal(SharingIdentityState.Unrecoverable, await stranger.EnsureIdentityAsync(default));
        Assert.Equal(1, server.Identities[AliceId].Identity.KeyVersion);
    }

    [Fact]
    public async Task Rotating_the_identity_revokes_sent_shares_and_declines_received_shares_made_obsolete()
    {
        var server = new FakeServer();
        var aliceVault = Vault(); var bobVault = Vault();
        var alice = Person(server, AliceId, aliceVault); var bob = Person(server, BobId, bobVault);
        await alice.EnsureIdentityAsync(default); await bob.EnsureIdentityAsync(default);
        var contact = await alice.LookupContactAsync(bob.OwnContactCode(), default);
        await alice.ConfirmContactAsync(contact.Identity, default);
        var shareId = await alice.ShareCredentialAsync(Credential, contact, null, default);
        Assert.Single(await bob.ListReceivedAsync(default));
        Assert.Equal(SharingIdentityState.Ready, await bob.RotateIdentityAsync(default));
        Assert.Empty(await bob.ListReceivedAsync(default));
        Assert.False(server.Shares.ContainsKey(shareId));
        Assert.Equal(2, server.Identities[BobId].Identity.KeyVersion);
        Assert.Equal(SharingIdentityState.Ready, await alice.RotateIdentityAsync(default));
    }

    [Fact]
    public async Task An_expired_or_format_1_share_is_never_listed_or_opened()
    {
        var (alice, bob, server) = await Pair();
        var contact = await alice.LookupContactAsync(bob.OwnContactCode(), default);
        await alice.ConfirmContactAsync(contact.Identity, default);
        var shareId = await alice.ShareCredentialAsync(Credential, contact, 1, default);
        var original = server.Shares[shareId];
        server.Shares[shareId] = original with { Envelope = original.Envelope with { Format = 1 } };
        Assert.Empty(await bob.ListReceivedAsync(default));
        server.Shares[shareId] = original with { Envelope = original.Envelope with { ExpiresUnixSeconds = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds() } };
        await bob.VerifySenderByCodeAsync(AliceId, alice.OwnContactCode(), default);
        Assert.Equal("share-expired", (await Assert.ThrowsAsync<SharingException>(() => bob.OpenAsync(Assert.Single(bob.ListReceivedAsync(default).Result), default))).Code);
    }
}

public sealed class FileContactTrustStoreTests
{
    [Fact]
    public async Task Pins_survive_a_restart_are_per_account_and_can_be_forgotten()
    {
        var path = Path.Combine(Path.GetTempPath(), "pv-trust-" + Guid.NewGuid().ToString("N"), "sharing", "contacts.json");
        try
        {
            var own = Guid.NewGuid(); var contact = Guid.NewGuid();
            var pin = new PocketVault.Application.Sharing.ContactPin("ab".PadRight(64, 'c'), 2, DateTimeOffset.UtcNow);
            await new PocketVault.Infrastructure.Sharing.FileContactTrustStore(path).SetAsync(own, contact, pin, default);
            var reopened = new PocketVault.Infrastructure.Sharing.FileContactTrustStore(path);
            Assert.Equal(pin.FingerprintHex, (await reopened.GetAsync(own, contact, default))!.FingerprintHex);
            Assert.Null(await reopened.GetAsync(Guid.NewGuid(), contact, default));
            await reopened.DeleteAsync(own, contact, default);
            Assert.Null(await reopened.GetAsync(own, contact, default));
            Assert.DoesNotContain("PRIVATE", await File.ReadAllTextAsync(path), StringComparison.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(path)!)!, recursive: true); }
    }
}
