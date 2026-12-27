// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Application.Accounts;
using PocketVault.Core.Sharing;

namespace PocketVault.Application.Sharing;

/// <summary>
/// Partilha direta de credenciais entre contas no Desktop (ADR-0100). Toda a criptografia corre aqui: o servidor só recebe chaves
/// públicas, o blob das privadas já cifrado e envolventes opacas. As chaves privadas só existem em memória enquanto o cofre está
/// desbloqueado (<see cref="Lock"/> zera-as); a chave de embrulho é derivada dentro da sessão do cofre (a VEK nunca sai dela). Nunca regista conteúdo, chaves nem códigos. A identidade é a mesma do browser (mesmo VEK,
/// mesma chave de embrulho), por isso um blob criado numa plataforma recupera-se na outra.
/// </summary>
public sealed class DesktopSharingService(IDesktopSharingGateway gateway, IContactTrustStore trust,
    Func<CancellationToken, Task<DesktopAccountCredential?>> credentials,
    Func<Guid, CancellationToken, Task<SharingWrapKey>> wrapKeyProvider, TimeProvider? time = null)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private Guid _account;
    private SharingIdentityKeys? _own;

    public bool IsReady => _own is not null;
    public Guid AccountId => _account;

    private async Task<DesktopAccountCredential> CredentialAsync(CancellationToken ct) =>
        await credentials(ct).ConfigureAwait(false) ?? throw new SharingException("account-not-linked");

    private SharingIdentityKeys Own => _own ?? throw new SharingException("identity-unavailable");

    /// <summary>Cria a identidade na primeira utilização ou recupera-a do blob cifrado (novo dispositivo, reinstalação, mudança da password). Nunca substitui uma existente em silêncio.</summary>
    public async Task<SharingIdentityState> EnsureIdentityAsync(CancellationToken ct)
    {
        var credential = await CredentialAsync(ct).ConfigureAwait(false);
        var account = await gateway.GetAccountAsync(credential, ct).ConfigureAwait(false);
        if (account != _account) Lock();
        _account = account;
        var wrapKey = await AccountWrapKeyAsync(credential, ct).ConfigureAwait(false);
        try
        {
            if (_own is not null) return SharingIdentityState.Ready;
            var remote = await gateway.GetOwnIdentityAsync(credential, ct).ConfigureAwait(false);
            if (remote is null) return await PublishAsync(credential, 1, wrapKey, ct).ConfigureAwait(false);
            if (remote.WrappedPrivate is null) return SharingIdentityState.Unrecoverable;
            try { _own = SharingIdentityCodec.Unwrap(remote.WrappedPrivate, wrapKey, remote.Identity); return SharingIdentityState.Ready; }
            catch (SharingIdentityException) { return SharingIdentityState.Unrecoverable; }
        }
        finally { CryptographicOperations.ZeroMemory(wrapKey); }
    }

    /// <summary>
    /// A identidade fica embrulhada com uma chave do cofre aberto: se não for o cofre da conta, a Web não a recupera e substituí-la
    /// revoga partilhas. Por isso nada se cria, recupera ou roda com outro cofre.
    /// </summary>
    private async Task<byte[]> AccountWrapKeyAsync(DesktopAccountCredential credential, CancellationToken ct)
    {
        var accountVault = await gateway.GetAccountVaultAsync(credential, ct).ConfigureAwait(false);
        var wrap = await wrapKeyProvider(_account, ct).ConfigureAwait(false);
        if (accountVault == wrap.VaultId) return wrap.Key;
        CryptographicOperations.ZeroMemory(wrap.Key);
        Lock();
        throw new SharingException("vault-not-account");
    }

    /// <summary>Nova identidade (versão seguinte): o servidor revoga as partilhas enviadas com a anterior. Ação explícita da pessoa.</summary>
    public async Task<SharingIdentityState> RotateIdentityAsync(CancellationToken ct)
    {
        var credential = await CredentialAsync(ct).ConfigureAwait(false);
        var account = await gateway.GetAccountAsync(credential, ct).ConfigureAwait(false);
        if (account != _account) Lock();
        _account = account;
        var wrapKey = await AccountWrapKeyAsync(credential, ct).ConfigureAwait(false);
        try
        {
            var current = await gateway.GetOwnIdentityAsync(credential, ct).ConfigureAwait(false);
            _own?.Dispose(); _own = null;
            var state = await PublishAsync(credential, (current?.Identity.KeyVersion ?? 0) + 1, wrapKey, ct).ConfigureAwait(false);
            if (state == SharingIdentityState.Ready) await CleanObsoleteAsync(ct).ConfigureAwait(false);
            return state;
        }
        finally { CryptographicOperations.ZeroMemory(wrapKey); }
    }

    private async Task<SharingIdentityState> PublishAsync(DesktopAccountCredential credential, int version, byte[] wrapKey, CancellationToken ct)
    {
        var fresh = SharingIdentityCodec.Generate(_account, version);
        if (!await gateway.PutIdentityAsync(credential, fresh.ToPublic(), SharingIdentityCodec.Wrap(fresh, wrapKey), ct).ConfigureAwait(false))
        {
            fresh.Dispose();
            throw new SharingException("key-version-conflict");
        }
        _own = fresh;
        return SharingIdentityState.Ready;
    }

    /// <summary>Depois de rodar a identidade, as partilhas recebidas com a chave anterior já não abrem: recusam-se para libertar a quota do remetente.</summary>
    public async Task<int> CleanObsoleteAsync(CancellationToken ct)
    {
        var credential = await CredentialAsync(ct).ConfigureAwait(false);
        var removed = 0;
        foreach (var share in await gateway.ListReceivedAsync(credential, ct).ConfigureAwait(false))
            if (share.Envelope.RecipientKeyVersion != Own.KeyVersion && await gateway.DeclineAsync(credential, share.Envelope.ShareId, ct).ConfigureAwait(false)) removed++;
        return removed;
    }

    public string OwnContactCode() => SharingIdentityCodec.ContactCode(Own.ToPublic());

    /// <summary>Procura um contacto pelo código; o código autentica a identidade devolvida pelo servidor (nunca aceite por si só).</summary>
    public async Task<ContactInfo> LookupContactAsync(string code, CancellationToken ct)
    {
        _ = Own;
        if (!SharingIdentityCodec.TryParseContactCode(code, out var accountId, out _)) throw new SharingException("invalid-code");
        if (accountId == _account) throw new SharingException("self");
        var identity = await FetchAsync(accountId, ct).ConfigureAwait(false);
        if (!SharingIdentityCodec.ContactCodeMatches(code, identity)) throw new SharingException("identity-mismatch");
        return await DescribeAsync(identity, ct).ConfigureAwait(false);
    }

    /// <summary>Identidade do remetente de uma partilha recebida (sem código): fica por verificar com o número de segurança ou colando o código.</summary>
    public async Task<ContactInfo> LookupSenderAsync(Guid senderAccountId, CancellationToken ct)
    {
        _ = Own;
        return await DescribeAsync(await FetchAsync(senderAccountId, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
    }

    private async Task<SharingPublicIdentity> FetchAsync(Guid accountId, CancellationToken ct)
    {
        var credential = await CredentialAsync(ct).ConfigureAwait(false);
        var identity = await gateway.GetContactAsync(credential, accountId, ct).ConfigureAwait(false) ?? throw new SharingException("contact-unavailable");
        if (identity.AccountId != accountId || !SharingIdentityCodec.VerifySelfCertification(identity)) throw new SharingException("identity-mismatch");
        return identity;
    }

    private async Task<ContactInfo> DescribeAsync(SharingPublicIdentity identity, CancellationToken ct) =>
        new(identity, await EvaluateAsync(identity, ct).ConfigureAwait(false), SharingIdentityCodec.SafetyNumber(Own.ToPublic(), identity));

    private async Task<ContactTrust> EvaluateAsync(SharingPublicIdentity identity, CancellationToken ct)
    {
        var pin = await trust.GetAsync(_account, identity.AccountId, ct).ConfigureAwait(false);
        if (pin is null) return ContactTrust.Unverified;
        return Convert.ToHexStringLower(SharingIdentityCodec.Fingerprint(identity)) == pin.FingerprintHex ? ContactTrust.Verified : ContactTrust.Changed;
    }

    /// <summary>Só depois de a pessoa confirmar o número de segurança (ou o código) por outro canal.</summary>
    public Task ConfirmContactAsync(SharingPublicIdentity identity, CancellationToken ct) =>
        trust.SetAsync(_account, identity.AccountId, new ContactPin(Convert.ToHexStringLower(SharingIdentityCodec.Fingerprint(identity)), identity.KeyVersion, _time.GetUtcNow()), ct);

    /// <summary>Verificação por colagem: o código que o remetente comunicou por outro canal tem de coincidir com a identidade devolvida pelo servidor.</summary>
    public async Task<ContactInfo> VerifySenderByCodeAsync(Guid senderAccountId, string code, CancellationToken ct)
    {
        var sender = await LookupSenderAsync(senderAccountId, ct).ConfigureAwait(false);
        if (!SharingIdentityCodec.ContactCodeMatches(code, sender.Identity)) throw new SharingException("identity-mismatch");
        await ConfirmContactAsync(sender.Identity, ct).ConfigureAwait(false);
        return sender with { Trust = ContactTrust.Verified };
    }

    /// <summary>Partilha uma credencial (visualizar e usar). Recusa contactos não verificados ou com identidade alterada.</summary>
    public async Task<Guid> ShareCredentialAsync(SharedCredential credential, ContactInfo contact, int? expiresInDays, CancellationToken ct)
    {
        var identity = Own;
        var fresh = await DescribeAsync(contact.Identity, ct).ConfigureAwait(false);
        if (fresh.Trust == ContactTrust.Changed) throw new SharingException("identity-changed");
        if (fresh.Trust != ContactTrust.Verified) throw new SharingException("contact-unverified");
        var content = JsonSerializer.SerializeToUtf8Bytes(new { name = credential.Name, username = credential.Username, password = credential.Password, url = credential.Url, notes = credential.Notes }, Json);
        var shareId = Guid.NewGuid();
        DateTimeOffset? expires = expiresInDays is > 0 ? _time.GetUtcNow().AddDays(expiresInDays.Value) : null;
        try
        {
            using var signing = identity.CreateSigningKey();
            var envelope = ShareEnvelopeCodec.Seal(shareId, _account, contact.Identity.AccountId, ShareItemType.Credential, 1, content, contact.Identity.EncapsulationPublicKey,
                signing, identity.KeyVersion, contact.Identity.KeyVersion, expires);
            var result = await gateway.CreateShareAsync(await CredentialAsync(ct).ConfigureAwait(false), envelope, ct).ConfigureAwait(false);
            return result switch
            {
                CreateShareResult.Created => shareId,
                CreateShareResult.StorageQuotaExceeded => throw new SharingException("storage-quota-exceeded"),
                CreateShareResult.SentLimitReached => throw new SharingException("sent-limit-reached"),
                CreateShareResult.Conflict => throw new SharingException("share-failed"),
                _ => throw new SharingException("recipient-unavailable")
            };
        }
        finally { CryptographicOperations.ZeroMemory(content); }
    }

    public async Task<IReadOnlyList<RemoteSentShare>> ListSentAsync(CancellationToken ct) =>
        await gateway.ListSentAsync(await CredentialAsync(ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    /// <summary>Só as partilhas em formato 2: qualquer outro é ignorado (sem degradação).</summary>
    public async Task<IReadOnlyList<RemoteReceivedShare>> ListReceivedAsync(CancellationToken ct) =>
        (await gateway.ListReceivedAsync(await CredentialAsync(ct).ConfigureAwait(false), ct).ConfigureAwait(false)).Where(s => s.Envelope.Format == ShareEnvelopeCodec.CurrentFormat)
            // O servidor não repete o destinatário (é quem pede); o AAD da envolvente liga-o e a abertura falha se não for esta conta.
            .Select(s => s with { Envelope = s.Envelope with { RecipientAccountId = _account } }).ToList();

    public async Task<bool> RevokeAsync(Guid shareId, CancellationToken ct) => await gateway.RevokeAsync(await CredentialAsync(ct).ConfigureAwait(false), shareId, ct).ConfigureAwait(false);
    public async Task<bool> DeclineAsync(Guid shareId, CancellationToken ct) => await gateway.DeclineAsync(await CredentialAsync(ct).ConfigureAwait(false), shareId, ct).ConfigureAwait(false);
    public async Task<bool> AcceptAsync(Guid shareId, CancellationToken ct) => await gateway.AcceptAsync(await CredentialAsync(ct).ConfigureAwait(false), shareId, ct).ConfigureAwait(false);
    public async Task<IReadOnlyList<Guid>> ListBlockedAsync(CancellationToken ct) => await gateway.ListBlockedAsync(await CredentialAsync(ct).ConfigureAwait(false), ct).ConfigureAwait(false);
    public async Task<bool> BlockSenderAsync(Guid senderId, CancellationToken ct) => await gateway.BlockAsync(await CredentialAsync(ct).ConfigureAwait(false), senderId, ct).ConfigureAwait(false);
    public async Task<bool> UnblockSenderAsync(Guid senderId, CancellationToken ct) => await gateway.UnblockAsync(await CredentialAsync(ct).ConfigureAwait(false), senderId, ct).ConfigureAwait(false);

    /// <summary>Abre uma partilha recebida. Só com o remetente verificado, a mesma versão de chaves e a expiração assinada ainda válida.</summary>
    public async Task<SharedCredential> OpenAsync(RemoteReceivedShare share, CancellationToken ct)
    {
        var identity = Own;
        var envelope = share.Envelope;
        if (envelope.Format != ShareEnvelopeCodec.CurrentFormat || envelope.RecipientAccountId != _account) throw new SharingException("share-invalid");
        if (envelope.ExpiresUnixSeconds != 0 && envelope.ExpiresUnixSeconds <= _time.GetUtcNow().ToUnixTimeSeconds()) throw new SharingException("share-expired");
        var sender = await LookupSenderAsync(envelope.OwnerAccountId, ct).ConfigureAwait(false);
        if (sender.Trust == ContactTrust.Changed) throw new SharingException("identity-changed");
        if (sender.Trust != ContactTrust.Verified) throw new SharingException("contact-unverified");
        if (sender.Identity.KeyVersion != envelope.OwnerKeyVersion || identity.KeyVersion != envelope.RecipientKeyVersion) throw new SharingException("keys-outdated");
        byte[] plaintext;
        try
        {
            var signer = sender.Identity.SigningPublicKey;
            using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = signer[1..33], Y = signer[33..65] } });
            plaintext = ShareEnvelopeCodec.Open(envelope, _account, identity.EncapsulationPrivateKey, identity.EncapsulationPublicKey, verifier, _time.GetUtcNow());
        }
        catch (CryptographicException) { throw new SharingException("share-invalid"); }
        try
        {
            using var document = JsonDocument.Parse(plaintext);
            string? Field(string name) => document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return new SharedCredential(Field("name"), Field("username"), Field("password"), Field("url"), Field("notes"));
        }
        catch (JsonException) { throw new SharingException("share-invalid"); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    /// <summary>Ao bloquear o cofre, terminar a sessão ou expirar: as privadas deixam de existir em memória.</summary>
    public void Lock()
    {
        _own?.Dispose();
        _own = null;
    }
}
