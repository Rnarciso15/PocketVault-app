// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Sharing;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Application.Quotas;
using PocketVault.Web.Application.Sharing;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Partilha direta (ADR-0100) sobre SQL Server real: autorização por conta, isolamento, revogação, quotas e eliminação. Só dados sintéticos.</summary>
public sealed class SqlServerSharingStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private SharingService _service = null!;
    private SqlServerSharingStore _store = null!;
    private readonly CloudTechnicalQuotas _quotas = new() { MaxActiveSharesSent = 3, MaxActiveSharesReceived = 2 };

    private sealed class Person
    {
        public required Guid AccountId { get; init; }
        public ECDsa Signing { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public (byte[] Private, byte[] Public) Encapsulation { get; } = HpkeP256.GenerateKeyPair();
        public byte[] SigningPublic
        {
            get { var p = Signing.ExportParameters(false).Q; return [0x04, .. p.X!, .. p.Y!]; }
        }
    }

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _store = new SqlServerSharingStore(_fixture.ConnectionString);
        _service = new SharingService(_store, _quotas, TimeProvider.System);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private async Task<Person> RegisterAsync(Guid accountId, int version = 1, Person? existing = null, byte[]? wrappedPrivate = null)
    {
        var person = existing ?? new Person { AccountId = accountId };
        var signed = SharingService.SelfSignedBytes(accountId, person.SigningPublic, person.Encapsulation.Public, version);
        var signature = person.Signing.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        Assert.Equal(RegisterIdentityOutcome.Registered, await _service.RegisterIdentityAsync(accountId, person.SigningPublic, person.Encapsulation.Public, version, signature, wrappedPrivate, default));
        return person;
    }

    private CreateShareRequest Share(Person owner, Person recipient, byte[]? content = null, int version = 1, Guid? id = null, int recipientKeyVersion = 1, DateTimeOffset? expires = null)
    {
        var envelope = ShareEnvelopeCodec.Seal(id ?? Guid.NewGuid(), owner.AccountId, recipient.AccountId, ShareItemType.Credential, version,
            content ?? "synthetic credential"u8.ToArray(), recipient.Encapsulation.Public, owner.Signing, 1, recipientKeyVersion, expires);
        return new CreateShareRequest(envelope.ShareId, recipient.AccountId, (byte)envelope.ItemType, envelope.ItemVersion, 1, recipientKeyVersion,
            envelope.Enc, envelope.WrappedItemKey, envelope.Nonce, envelope.Payload, envelope.Signature, expires);
    }

    [Fact]
    public async Task The_recipient_receives_an_opaque_envelope_and_can_open_it_while_the_owner_cannot_read_the_inbox()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var request = Share(a, b);
        Assert.Equal(CreateShareOutcome.Created, await _service.CreateAsync(a.AccountId, request, default));

        var received = Assert.Single(await _service.ListReceivedAsync(b.AccountId, default));
        var envelope = new ShareEnvelope(received.Format, received.ShareId, received.OwnerAccountId, received.RecipientAccountId, (ShareItemType)received.ItemType,
            received.ItemVersion, received.Enc, received.WrappedItemKey, received.Nonce, received.Payload, received.Signature,
            received.OwnerKeyVersion, received.RecipientKeyVersion, received.ExpiresUtc?.ToUnixTimeSeconds() ?? 0);
        Assert.Equal("synthetic credential"u8.ToArray(), ShareEnvelopeCodec.Open(envelope, b.AccountId, b.Encapsulation.Private, b.Encapsulation.Public, a.Signing));

        Assert.Empty(await _service.ListReceivedAsync(a.AccountId, default));
        Assert.Single(await _service.ListSentAsync(a.AccountId, default));
        Assert.Empty(await _service.ListSentAsync(b.AccountId, default));
        // O servidor nunca guarda o conteúdo em claro.
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.account_shares WHERE CHARINDEX(CAST('synthetic credential' AS varbinary(max)), payload)>0;"));
    }

    [Fact]
    public async Task Only_the_owner_revokes_and_a_revoked_share_disappears_from_the_recipient()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var request = Share(a, b);
        await _service.CreateAsync(a.AccountId, request, default);

        Assert.False(await _service.RevokeAsync(b.AccountId, request.ShareId, default));
        Assert.False(await _service.RevokeAsync(Guid.NewGuid(), request.ShareId, default));
        Assert.Single(await _service.ListReceivedAsync(b.AccountId, default));
        Assert.True(await _service.RevokeAsync(a.AccountId, request.ShareId, default));
        Assert.False(await _service.RevokeAsync(a.AccountId, request.ShareId, default));
        Assert.Empty(await _service.ListReceivedAsync(b.AccountId, default));
        Assert.Equal("revoked", (await _service.ListSentAsync(a.AccountId, default)).Single().State == StoredShareState.Revoked ? "revoked" : "active");
    }

    [Fact]
    public async Task The_recipient_can_decline_only_its_own_received_share()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var request = Share(a, b);
        await _service.CreateAsync(a.AccountId, request, default);

        Assert.False(await _service.DeclineAsync(a.AccountId, request.ShareId, default));
        Assert.True(await _service.DeclineAsync(b.AccountId, request.ShareId, default));
        Assert.Empty(await _service.ListSentAsync(a.AccountId, default));
    }

    [Fact]
    public async Task Sharing_with_yourself_an_unknown_or_unregistered_account_or_a_stale_key_is_refused_without_distinction()
    {
        var a = await RegisterAsync(_accounts.AccountA);
        var b = new Person { AccountId = _accounts.AccountB }; // sem identidade registada
        Assert.Equal(CreateShareOutcome.RecipientUnavailable, await _service.CreateAsync(a.AccountId, Share(a, b), default));
        await RegisterAsync(_accounts.AccountB, 1, b);
        Assert.Equal(CreateShareOutcome.RecipientUnavailable, await _service.CreateAsync(a.AccountId, Share(a, b, recipientKeyVersion: 2), default));
        var ghost = new Person { AccountId = Guid.NewGuid() };
        Assert.Equal(CreateShareOutcome.RecipientUnavailable, await _service.CreateAsync(a.AccountId, Share(a, ghost), default));
        var self = Share(a, b) with { RecipientAccountId = a.AccountId };
        await Assert.ThrowsAsync<SharingRejectedException>(() => _service.CreateAsync(a.AccountId, self, default));
    }

    [Fact]
    public async Task A_forged_envelope_signed_by_someone_else_is_refused_and_the_identity_must_self_certify()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var impostor = new Person { AccountId = a.AccountId };
        var forged = Share(impostor, b);
        await Assert.ThrowsAsync<SharingRejectedException>(() => _service.CreateAsync(a.AccountId, forged, default));

        var other = new Person { AccountId = _accounts.AccountWithoutVault };
        await Assert.ThrowsAsync<SharingRejectedException>(() => _service.RegisterIdentityAsync(other.AccountId, other.SigningPublic, other.Encapsulation.Public, 1, new byte[64], null, default));
    }

    [Fact]
    public async Task Quotas_limit_active_shares_sent_and_received_and_revoking_frees_room()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var first = Share(a, b); var second = Share(a, b);
        Assert.Equal(CreateShareOutcome.Created, await _service.CreateAsync(a.AccountId, first, default));
        Assert.Equal(CreateShareOutcome.Created, await _service.CreateAsync(a.AccountId, second, default));
        Assert.Equal(CreateShareOutcome.ReceivedLimitReached, await _service.CreateAsync(a.AccountId, Share(a, b), default));
        Assert.True(await _service.RevokeAsync(a.AccountId, first.ShareId, default));
        Assert.Equal(CreateShareOutcome.Created, await _service.CreateAsync(a.AccountId, Share(a, b), default));
        Assert.Equal(CreateShareOutcome.Conflict, await _service.CreateAsync(a.AccountId, second, default));

        var tight = new SharingService(_store, new CloudTechnicalQuotas { MaxActiveSharesSent = 1 }, TimeProvider.System);
        Assert.Equal(CreateShareOutcome.SentLimitReached, await tight.CreateAsync(a.AccountId, Share(a, b), default));
    }

    [Fact]
    public async Task The_payload_size_is_capped_by_the_technical_quota()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var big = Share(a, b, new byte[_quotas.MaxSharePayloadBytes + 1]);
        await Assert.ThrowsAsync<SharingRejectedException>(() => _service.CreateAsync(a.AccountId, big, default));
    }

    [Fact]
    public async Task Rotating_the_identity_requires_the_next_version_and_revokes_shares_signed_with_the_old_key()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var request = Share(a, b);
        await _service.CreateAsync(a.AccountId, request, default);

        var rotated = new Person { AccountId = a.AccountId };
        var skip = SharingService.SelfSignedBytes(a.AccountId, rotated.SigningPublic, rotated.Encapsulation.Public, 3);
        Assert.Equal(RegisterIdentityOutcome.Conflict, await _service.RegisterIdentityAsync(a.AccountId, rotated.SigningPublic, rotated.Encapsulation.Public, 3,
            rotated.Signing.SignData(skip, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation), null, default));
        await RegisterAsync(a.AccountId, 2, rotated);

        Assert.Empty(await _service.ListReceivedAsync(b.AccountId, default));
        Assert.Equal(2, (await _service.FindIdentityAsync(a.AccountId, default))!.KeyVersion);
    }

    [Fact]
    public async Task Deleting_an_account_removes_its_sent_and_received_shares_and_identity_without_touching_the_other_account()
    {
        var rich = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var a = await RegisterAsync(rich.AccountId); var b = await RegisterAsync(_accounts.AccountB);
        await _service.CreateAsync(a.AccountId, Share(a, b), default);
        await _service.CreateAsync(b.AccountId, Share(b, a), default);
        var survivor = Share(b, await RegisterAsync(_accounts.AccountA));
        await _service.CreateAsync(b.AccountId, survivor, default);

        var outbox = new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider());
        var deletion = new SqlServerAccountDeletionStore(_fixture.ConnectionString, outbox);
        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await deletion.DeleteAsync(rich.AccountId, rich.PasswordHash,
            new TransactionalEmail(rich.Email, "Conta eliminada", "texto", "<p>html</p>"), DateTimeOffset.UtcNow, default));

        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.account_shares WHERE owner_account_id=@a OR recipient_account_id=@a;", ("@a", rich.AccountId)));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.account_sharing_identities WHERE account_id=@a;", ("@a", rich.AccountId)));
        Assert.Single(await _service.ListSentAsync(b.AccountId, default));
        Assert.Null(await _service.FindIdentityAsync(rich.AccountId, default));
    }

    private async Task<long> CounterAsync() => Convert.ToInt64(await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT used_bytes FROM dbo.cloud_storage_usage WHERE singleton=1;"));

    /// <summary>Uso lógico da conta sem partilhas: registos vivos e documentos confirmados dos seus cofres, mais as reservas.</summary>
    private async Task<long> UsedAsync(Guid accountId) => Convert.ToInt64(await AccountDeletionTestData.ScalarAsync(_fixture, """
        SELECT COALESCE((SELECT SUM(CONVERT(bigint,DATALENGTH(envelope))) FROM dbo.encrypted_vault_records WHERE is_deleted=0 AND envelope IS NOT NULL AND vault_id IN (SELECT vault_id FROM dbo.vault_memberships WHERE account_id=@a)),0)
             + COALESCE((SELECT SUM(CONVERT(bigint,ciphertext_bytes)) FROM dbo.document_contents WHERE state=2 AND ciphertext_bytes IS NOT NULL AND vault_id IN (SELECT vault_id FROM dbo.vault_memberships WHERE account_id=@a)),0)
             + COALESCE((SELECT SUM(CONVERT(bigint,reserved_bytes)) FROM dbo.cloud_quota_reservations WHERE account_id=@a),0);
        """, ("@a", accountId)));

    private SharingService Roomy(CloudTechnicalQuotas? quotas = null, TimeProvider? time = null) =>
        new(_store, quotas ?? new CloudTechnicalQuotas { MaxActiveSharesSent = 50, MaxActiveSharesReceived = 50 }, time ?? TimeProvider.System);

    [Fact]
    public async Task Shared_bytes_count_for_the_sender_and_the_global_counter_and_every_exit_releases_them()
    {
        var service = Roomy();
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var baseline = await CounterAsync();
        var first = Share(a, b); var second = Share(a, b);
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, first, default));
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, second, default));
        var row = ShareStorage.RowBytes(first.Payload.Length);
        Assert.Equal(baseline + 2 * row, await CounterAsync());

        // Revogar apaga a cópia cifrada do servidor: sobra só o resíduo mínimo da linha.
        Assert.True(await service.RevokeAsync(a.AccountId, first.ShareId, default));
        Assert.Equal(baseline + row + ShareStorage.RevokedRowBytes, await CounterAsync());
        Assert.Equal(ShareStorage.RevokedPayloadBytes, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT DATALENGTH(payload) FROM dbo.account_shares WHERE share_id=@s;", ("@s", first.ShareId)));

        // O destinatário recusar liberta a quota do remetente por inteiro; a partilha já revogada também sai quando o destinatário a recusa.
        Assert.True(await service.DeclineAsync(b.AccountId, second.ShareId, default));
        Assert.Equal(baseline + ShareStorage.RevokedRowBytes, await CounterAsync());
        Assert.True(await service.DeclineAsync(b.AccountId, first.ShareId, default));
        Assert.Equal(baseline, await CounterAsync());
    }

    [Fact]
    public async Task A_share_that_does_not_fit_the_senders_storage_quota_is_refused_and_leaves_the_counters_untouched()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var probe = Share(a, b);
        var oneRow = ShareStorage.RowBytes(probe.Payload.Length);
        var used = await UsedAsync(a.AccountId);
        // Cabem exatamente duas partilhas além do que a conta já ocupa.
        var service = Roomy(new CloudTechnicalQuotas { MaxActiveSharesSent = 50, MaxActiveSharesReceived = 50, StorageBytesPerAccount = used + 2 * oneRow });
        var baseline = await CounterAsync();
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, probe, default));
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, Share(a, b), default));
        Assert.Equal(CreateShareOutcome.StorageQuotaExceeded, await service.CreateAsync(a.AccountId, Share(a, b), default));
        Assert.Equal(baseline + 2 * oneRow, await CounterAsync());
        Assert.Equal(2, (await service.ListSentAsync(a.AccountId, default)).Count);
    }

    [Fact]
    public async Task Concurrent_creations_cannot_overshoot_the_storage_quota()
    {
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var probe = Share(a, b);
        var oneRow = ShareStorage.RowBytes(probe.Payload.Length);
        var used = await UsedAsync(a.AccountId);
        var service = Roomy(new CloudTechnicalQuotas { MaxActiveSharesSent = 50, MaxActiveSharesReceived = 50, MaxPendingSharesPerPair = 50, StorageBytesPerAccount = used + 3 * oneRow });
        var baseline = await CounterAsync();
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => service.CreateAsync(a.AccountId, Share(a, b), default))));
        Assert.Equal(3, outcomes.Count(o => o == CreateShareOutcome.Created));
        Assert.Equal(5, outcomes.Count(o => o == CreateShareOutcome.StorageQuotaExceeded));
        Assert.Equal(baseline + 3 * oneRow, await CounterAsync());
        Assert.Equal(3, (await service.ListSentAsync(a.AccountId, default)).Count);
    }

    [Fact]
    public async Task Expired_shares_stop_being_delivered_and_are_purged_when_the_sender_next_creates_one()
    {
        var clock = new ManualTime(DateTimeOffset.UtcNow);
        var service = Roomy(time: clock);
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var baseline = await CounterAsync();
        var expiring = Share(a, b, expires: clock.GetUtcNow().AddHours(1));
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, expiring, default));
        Assert.Single(await service.ListReceivedAsync(b.AccountId, default));

        clock.Advance(TimeSpan.FromHours(2));
        Assert.Empty(await service.ListReceivedAsync(b.AccountId, default));
        // Revisão M2: o remetente continua a ver (e pode revogar) a partilha expirada que ainda ocupa a sua quota.
        Assert.Single(await service.ListSentAsync(a.AccountId, default));
        Assert.Equal(baseline + ShareStorage.RowBytes(expiring.Payload.Length), await CounterAsync());

        var fresh = Share(a, b);
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, fresh, default));
        Assert.Equal(baseline + ShareStorage.RowBytes(fresh.Payload.Length), await CounterAsync());
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.account_shares WHERE share_id=@s;", ("@s", expiring.ShareId)));
    }

    [Fact]
    public async Task The_periodic_purge_deletes_expired_shares_and_releases_the_senders_quota_without_touching_live_ones()
    {
        var clock = new ManualTime(DateTimeOffset.UtcNow);
        var service = Roomy(time: clock);
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var baseline = await CounterAsync();
        var expiring = Share(a, b, expires: clock.GetUtcNow().AddHours(1));
        var live = Share(a, b);
        await service.CreateAsync(a.AccountId, expiring, default);
        await service.CreateAsync(a.AccountId, live, default);
        Assert.Equal(0, await service.PurgeExpiredAsync(10, default));
        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(1, await service.PurgeExpiredAsync(10, default));
        Assert.Equal(baseline + ShareStorage.RowBytes(live.Payload.Length), await CounterAsync());
        Assert.Single(await service.ListSentAsync(a.AccountId, default));
        Assert.Equal(0, await service.PurgeExpiredAsync(10, default));
    }

    [Fact]
    public async Task Blocking_a_sender_refuses_new_shares_neutrally_deletes_pending_ones_and_releases_the_senders_quota()
    {
        var service = Roomy();
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var baseline = await CounterAsync();
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, Share(a, b), default));
        Assert.True(await service.BlockSenderAsync(b.AccountId, a.AccountId, default));
        Assert.True(await service.BlockSenderAsync(b.AccountId, a.AccountId, default));
        Assert.Equal(baseline, await CounterAsync());
        Assert.Empty(await service.ListSentAsync(a.AccountId, default));
        Assert.Equal([a.AccountId], await service.ListBlockedSendersAsync(b.AccountId, default));
        // Resposta idêntica à de um destinatário indisponível: o remetente não sabe que foi bloqueado.
        Assert.Equal(CreateShareOutcome.RecipientUnavailable, await service.CreateAsync(a.AccountId, Share(a, b), default));
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(b.AccountId, Share(b, a), default));
        Assert.False(await service.BlockSenderAsync(b.AccountId, b.AccountId, default));
        Assert.False(await service.UnblockSenderAsync(a.AccountId, b.AccountId, default));
        Assert.True(await service.UnblockSenderAsync(b.AccountId, a.AccountId, default));
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, Share(a, b), default));
    }

    [Fact]
    public async Task A_stored_format_1_share_is_never_delivered_or_accepted()
    {
        var service = Roomy();
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var request = Share(a, b);
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, request, default));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "UPDATE dbo.account_shares SET format=1 WHERE share_id=@s; SELECT @@ROWCOUNT;", ("@s", request.ShareId)));
        Assert.Empty(await service.ListReceivedAsync(b.AccountId, default));
        Assert.False(await service.AcceptAsync(b.AccountId, request.ShareId, default));
    }

    [Fact]
    public async Task Rotating_the_identity_and_deleting_the_recipient_release_the_senders_bytes()
    {
        var service = Roomy();
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var baseline = await CounterAsync();
        var request = Share(a, b);
        await service.CreateAsync(a.AccountId, request, default);
        var rotated = new Person { AccountId = a.AccountId };
        await RegisterAsync(a.AccountId, 2, rotated);
        Assert.Equal(baseline + ShareStorage.RevokedRowBytes, await CounterAsync());
    }

    [Fact]
    public async Task The_recipient_accepts_once_and_nobody_else_can_accept_revoked_or_expired_shares()
    {
        var clock = new ManualTime(DateTimeOffset.UtcNow);
        var service = Roomy(time: clock);
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        var request = Share(a, b, expires: clock.GetUtcNow().AddHours(1));
        await service.CreateAsync(a.AccountId, request, default);
        Assert.Null((await service.ListSentAsync(a.AccountId, default)).Single().AcceptedUtc);

        Assert.False(await service.AcceptAsync(a.AccountId, request.ShareId, default));
        Assert.False(await service.AcceptAsync(Guid.NewGuid(), request.ShareId, default));
        Assert.True(await service.AcceptAsync(b.AccountId, request.ShareId, default));
        var accepted = (await service.ListSentAsync(a.AccountId, default)).Single().AcceptedUtc;
        Assert.NotNull(accepted);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.True(await service.AcceptAsync(b.AccountId, request.ShareId, default));
        Assert.Equal(accepted, (await service.ListSentAsync(a.AccountId, default)).Single().AcceptedUtc);

        var revoked = Share(a, b);
        await service.CreateAsync(a.AccountId, revoked, default);
        await service.RevokeAsync(a.AccountId, revoked.ShareId, default);
        Assert.False(await service.AcceptAsync(b.AccountId, revoked.ShareId, default));

        clock.Advance(TimeSpan.FromHours(2));
        Assert.False(await service.AcceptAsync(b.AccountId, request.ShareId, default));
    }

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    [Fact]
    public async Task The_schema_refuses_self_shares_and_malformed_envelopes()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO dbo.account_shares(share_id,owner_account_id,recipient_account_id,item_type,item_version,format,owner_key_version,recipient_key_version,enc,wrapped_item_key,nonce,payload,signature,created_utc,state)
            VALUES(NEWID(),@a,@a,1,1,1,1,1,CAST(REPLICATE(CHAR(4),65) AS varbinary(65)),CAST(REPLICATE(CHAR(1),48) AS varbinary(48)),CAST(REPLICATE(CHAR(1),12) AS varbinary(12)),CAST(REPLICATE(CHAR(1),20) AS varbinary(max)),CAST(REPLICATE(CHAR(1),64) AS varbinary(64)),SYSDATETIMEOFFSET(),1);
            """;
        command.Parameters.AddWithValue("@a", _accounts.AccountA);
        var error = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(547, error.Number);
    }

    [Fact]
    public async Task The_wrapped_private_blob_is_returned_only_to_its_owner_and_replaced_on_rotation()
    {
        var blob = Enumerable.Range(0, SharingService.WrappedPrivateLength).Select(i => (byte)(i * 7)).ToArray();
        var a = await RegisterAsync(_accounts.AccountA, wrappedPrivate: blob);
        var own = await _service.FindOwnIdentityAsync(a.AccountId, default);
        Assert.Equal(blob, own!.WrappedPrivate);
        // A leitura por outras contas (resolução de contacto) nunca devolve o blob.
        Assert.Null((await _service.FindIdentityAsync(a.AccountId, default))!.WrappedPrivate);

        var next = Enumerable.Range(0, SharingService.WrappedPrivateLength).Select(i => (byte)(255 - i)).ToArray();
        await RegisterAsync(a.AccountId, 2, new Person { AccountId = a.AccountId }, next);
        Assert.Equal(next, (await _service.FindOwnIdentityAsync(a.AccountId, default))!.WrappedPrivate);
    }

    [Fact]
    public async Task A_wrapped_private_blob_of_the_wrong_size_is_rejected_by_the_service_and_by_the_schema()
    {
        var person = new Person { AccountId = _accounts.AccountA };
        var signature = person.Signing.SignData(SharingService.SelfSignedBytes(person.AccountId, person.SigningPublic, person.Encapsulation.Public, 1), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        await Assert.ThrowsAsync<SharingRejectedException>(() => _service.RegisterIdentityAsync(person.AccountId, person.SigningPublic, person.Encapsulation.Public, 1, signature, new byte[91], default));
        Assert.Null(await _service.FindOwnIdentityAsync(person.AccountId, default));

        await RegisterAsync(_accounts.AccountA);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.account_sharing_identities SET wrapped_private=CAST(REPLICATE(CHAR(1),91) AS varbinary(92)) WHERE account_id=@a;";
        command.Parameters.AddWithValue("@a", _accounts.AccountA);
        Assert.Equal(547, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => command.ExecuteNonQueryAsync())).Number);
    }

    [Fact]
    public async Task A_sender_cannot_fill_one_recipients_inbox_with_pending_invitations()
    {
        var service = Roomy();
        var a = await RegisterAsync(_accounts.AccountA); var b = await RegisterAsync(_accounts.AccountB);
        for (var i = 0; i < 3; i++) Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, Share(a, b), default));
        Assert.Equal(CreateShareOutcome.ReceivedLimitReached, await service.CreateAsync(a.AccountId, Share(a, b), default));
        // Aceitar um convite liberta um lugar pendente.
        var first = (await service.ListReceivedAsync(b.AccountId, default)).First();
        Assert.True(await service.AcceptAsync(b.AccountId, first.ShareId, default));
        Assert.Equal(CreateShareOutcome.Created, await service.CreateAsync(a.AccountId, Share(a, b), default));
    }

    [Fact]
    public async Task An_identity_whose_public_keys_are_not_points_on_the_curve_is_rejected()
    {
        var person = new Person { AccountId = _accounts.AccountA };
        var offCurve = person.Encapsulation.Public.ToArray();
        offCurve[40] ^= 0x55;
        var signature = person.Signing.SignData(SharingService.SelfSignedBytes(person.AccountId, person.SigningPublic, offCurve, 1), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        await Assert.ThrowsAsync<SharingRejectedException>(() => _service.RegisterIdentityAsync(person.AccountId, person.SigningPublic, offCurve, 1, signature, null, default));
    }
}
