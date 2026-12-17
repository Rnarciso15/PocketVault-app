// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

public sealed class VaultSecurityService
{
    private const uint InitialGeneration = 1;
    private readonly IVaultRepository _repository;
    private readonly IKeyDerivationService _keyDerivation;
    private readonly ICryptoService _crypto;
    private readonly MfaKeyDerivationService _mfaKeys;
    private readonly IRecoveryKeyService _recoveryKeys;

    public VaultSecurityService(IVaultRepository repository, IKeyDerivationService keyDerivation, ICryptoService crypto, MfaKeyDerivationService mfaKeys, IRecoveryKeyService recoveryKeys)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _keyDerivation = keyDerivation ?? throw new ArgumentNullException(nameof(keyDerivation));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _mfaKeys = mfaKeys ?? throw new ArgumentNullException(nameof(mfaKeys));
        _recoveryKeys = recoveryKeys ?? throw new ArgumentNullException(nameof(recoveryKeys));
    }

    public async Task<VaultSecurityMetadata> AddFidoFactorAsync(VaultHeader header, ReadOnlyMemory<byte> passwordKey, ReadOnlyMemory<byte> vaultKey, IExternalKeyFactorProvider provider, FidoFactorRecord factor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(factor);
        if (!string.Equals(provider.ProviderId, factor.Provider, StringComparison.Ordinal)) throw new MfaNotSupportedException("The selected FIDO factor provider is not available.");
        var metadata = await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false)
            ?? throw new VaultFormatException("The vault has no security metadata.");
        var factorSalt = CreateFactorSalt(header.VaultId, factor.CredentialId);
        var factorSecret = await provider.GetSecretAsync(header.VaultId, factor, factorSalt, cancellationToken).ConfigureAwait(false);
        var envelopeKey = _mfaKeys.DeriveFidoEnvelopeKey(passwordKey.Span, factorSecret, header.VaultId);
        try
        {
            var envelopeId = Guid.NewGuid();
            var context = new EnvelopeContext(EnvelopePurpose.FidoWrappedVaultKey, header.VaultKeyId, VaultEnvelopeBinding.Version, envelopeId, header.VaultId);
            var payload = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(vaultKey.Span, envelopeKey, context));
            var updatedFactor = factor with { CredentialId = factor.CredentialId.ToArray(), Provider = provider.ProviderId };
            var updated = metadata with
            {
                Generation = checked(metadata.Generation + 1),
                FidoFactors = metadata.FidoFactors.Where(existing => !existing.CredentialId.AsSpan().SequenceEqual(factor.CredentialId)).Append(updatedFactor).ToArray(),
                FidoEnvelopes = metadata.FidoEnvelopes.Where(existing => !existing.CredentialId.AsSpan().SequenceEqual(factor.CredentialId)).Append(new VaultKeyEnvelope(envelopeId, VaultKeyEnvelopeKind.Fido, header.VaultId, payload) { CredentialId = factor.CredentialId.ToArray() }).ToArray()
            };
            await _repository.ReplaceSecurityMetadataAsync(updated, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(factorSalt);
            CryptographicOperations.ZeroMemory(factorSecret);
            CryptographicOperations.ZeroMemory(envelopeKey);
        }
    }

    public async Task<VaultAccess> OpenWithFidoAsync(VaultHeader header, ReadOnlyMemory<byte> passwordKey, IExternalKeyFactorProvider provider, FidoFactorRecord factor, CancellationToken cancellationToken = default)
    {
        var metadata = await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false)
            ?? throw new VaultFormatException("The vault has no security metadata.");
        var envelope = metadata.FidoEnvelopes.FirstOrDefault(candidate => candidate.Kind == VaultKeyEnvelopeKind.Fido && candidate.CredentialId.AsSpan().SequenceEqual(factor.CredentialId) && metadata.FidoFactors.Any(record => !record.Revoked && record.Provider == provider.ProviderId && record.CredentialId.AsSpan().SequenceEqual(factor.CredentialId)));
        if (envelope is null) throw new VaultAuthenticationException();
        var salt = CreateFactorSalt(header.VaultId, factor.CredentialId);
        byte[]? secret = null;
        byte[]? key = null;
        byte[]? vaultKey = null;
        try
        {
            secret = await provider.GetSecretAsync(header.VaultId, factor, salt, cancellationToken).ConfigureAwait(false);
            key = _mfaKeys.DeriveFidoEnvelopeKey(passwordKey.Span, secret, header.VaultId);
            var decoded = CryptoEnvelopeCodec.Deserialize(envelope.Payload, header.VaultId);
            vaultKey = _crypto.Decrypt(decoded, key);
            if (vaultKey.Length != CryptoSizes.KeySize) throw new VaultFormatException("The FIDO envelope contains an invalid vault key.");
            var access = new VaultAccess(header, new SensitiveBuffer(vaultKey));
            vaultKey = null;
            return access;
        }
        finally
        {
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
            CryptographicOperations.ZeroMemory(salt);
            if (secret is not null) CryptographicOperations.ZeroMemory(secret);
            if (key is not null) CryptographicOperations.ZeroMemory(key);
        }
    }

    public async Task<(VaultSecurityMetadata Metadata, byte[] RecoveryKey)> CreateAsync(VaultHeader header, ReadOnlyMemory<byte> masterKey, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken = default)
    {
        var recoveryKey = _recoveryKeys.Generate();
        byte[]? recoverySalt = null;
        byte[]? recoveryDerived = null;
        byte[]? envelopeKey = null;
        var recoveryKeyTransferred = false;
        try
        {
            recoverySalt = RandomNumberGenerator.GetBytes(16);
            recoveryDerived = _recoveryKeys.DeriveKey(recoveryKey, recoverySalt, header.VaultId);
            envelopeKey = _mfaKeys.DeriveRecoveryEnvelopeKey(masterKey.Span, recoveryDerived, header.VaultId);
            var payload = Serialize(_crypto.Encrypt(vaultKey.Span, envelopeKey, Context(EnvelopePurpose.RecoveryWrappedVaultKey, header)));
            var check = ComputeCheck(recoveryKey, recoverySalt, header.VaultId);
            var metadata = new VaultSecurityMetadata(header.VaultId, InitialGeneration, [], null,
                new VaultKeyEnvelope(Guid.NewGuid(), VaultKeyEnvelopeKind.Recovery, header.VaultId, payload), [], recoverySalt.ToArray(), check);
            await _repository.ReplaceSecurityMetadataAsync(metadata, cancellationToken).ConfigureAwait(false);
            recoveryKeyTransferred = true;
            return (metadata, recoveryKey);
        }
        finally
        {
            if (!recoveryKeyTransferred) CryptographicOperations.ZeroMemory(recoveryKey);
            if (recoverySalt is not null) CryptographicOperations.ZeroMemory(recoverySalt);
            if (recoveryDerived is not null) CryptographicOperations.ZeroMemory(recoveryDerived);
            if (envelopeKey is not null) CryptographicOperations.ZeroMemory(envelopeKey);
        }
    }

    public async Task<VaultAccess> OpenWithRecoveryAsync(VaultHeader header, ReadOnlyMemory<byte> masterKey, ReadOnlyMemory<byte> recoveryKey, CancellationToken cancellationToken = default)
    {
        var metadata = await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false)
            ?? throw new VaultFormatException("The vault has no security metadata.");
        if (metadata.RecoveryEnvelope is null || recoveryKey.Length != 32) throw new VaultAuthenticationException();
        byte[]? expectedCheck = null;
        byte[]? recoveryDerived = null;
        byte[]? envelopeKey = null;
        byte[]? vaultKey = null;
        try
        {
            expectedCheck = ComputeCheck(recoveryKey.Span, metadata.RecoverySalt, header.VaultId);
            if (!CryptographicOperations.FixedTimeEquals(expectedCheck, metadata.RecoveryKeyCheck)) throw new VaultAuthenticationException();
            recoveryDerived = _recoveryKeys.DeriveKey(recoveryKey.Span, metadata.RecoverySalt, header.VaultId);
            envelopeKey = _mfaKeys.DeriveRecoveryEnvelopeKey(masterKey.Span, recoveryDerived, header.VaultId);
            var envelope = CryptoEnvelopeCodec.Deserialize(metadata.RecoveryEnvelope.Payload, header.VaultId);
            vaultKey = _crypto.Decrypt(envelope, envelopeKey);
            if (vaultKey.Length != CryptoSizes.KeySize) throw new VaultFormatException("The recovery envelope contains an invalid vault key.");
            var access = new VaultAccess(header, new SensitiveBuffer(vaultKey));
            vaultKey = null;
            return access;
        }
        finally
        {
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
            if (expectedCheck is not null) CryptographicOperations.ZeroMemory(expectedCheck);
            if (recoveryDerived is not null) CryptographicOperations.ZeroMemory(recoveryDerived);
            if (envelopeKey is not null) CryptographicOperations.ZeroMemory(envelopeKey);
        }
    }

    /// <summary>
    /// Guarda o segredo TOTP cifrado com a chave do cofre.
    /// </summary>
    /// <remarks>
    /// O segredo vai num envelope autenticado com propósito próprio, cifrado com a VEK; só legível com o cofre aberto
    /// (o limite que o ADR-0011 regista).
    /// </remarks>
    public async Task<VaultSecurityMetadata> EnrolTotpAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey, ReadOnlyMemory<byte> secret, TotpParameters parameters, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        parameters.Validate();
        if (secret.Length < 16) throw new ArgumentException("A TOTP secret must be at least 128 bits.", nameof(secret));
        var metadata = await RequireMetadataAsync(header, cancellationToken).ConfigureAwait(false);
        var existing = await ReadPrivateAsync(header, vaultKey, cancellationToken).ConfigureAwait(false);

        var payload = Serialize(_crypto.Encrypt(secret.Span, vaultKey.Span, Context(EnvelopePurpose.TotpSecret, header)));
        // A forma do código vai para o blob privado, não para o bloco em claro (ADR-0014).
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(existing with { Totp = parameters, RequiresTotpReenrollment = false });
        try
        {
            var privatePayload = Serialize(_crypto.Encrypt(plaintext, vaultKey.Span, Context(EnvelopePurpose.PrivateMetadata, header)));
            var updated = metadata with
            {
                Generation = metadata.Generation + 1,
                TotpEnvelope = new VaultKeyEnvelope(Guid.NewGuid(), VaultKeyEnvelopeKind.Totp, header.VaultId, payload),
                PrivateEnvelope = new VaultKeyEnvelope(Guid.NewGuid(), VaultKeyEnvelopeKind.Private, header.VaultId, privatePayload),
                TotpSettings = null,
                FidoFactors = []
            };
            await _repository.ReplaceSecurityMetadataAsync(updated, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public async Task<VaultSecurityMetadata> EnrolTotpAsync(VaultAccess access, ReadOnlyMemory<byte> secret,
        TotpParameters parameters, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        var header = access.Header;
        ArgumentNullException.ThrowIfNull(parameters);
        parameters.Validate();
        if (secret.Length < 16) throw new ArgumentException("A TOTP secret must be at least 128 bits.", nameof(secret));
        var metadata = await RequireMetadataAsync(header, cancellationToken).ConfigureAwait(false);
        var key = access.VaultKey.ToArray();
        VaultPrivateMetadata existing;
        try { existing = await ReadPrivateAsync(header, key, cancellationToken).ConfigureAwait(false); }
        finally { CryptographicOperations.ZeroMemory(key); }

        access.ThrowIfRevoked();
        var payload = Serialize(_crypto.Encrypt(secret.Span, access.VaultKey, Context(EnvelopePurpose.TotpSecret, header)));
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(existing with { Totp = parameters });
        try
        {
            var privatePayload = Serialize(_crypto.Encrypt(plaintext, access.VaultKey, Context(EnvelopePurpose.PrivateMetadata, header)));
            var updated = metadata with
            {
                Generation = metadata.Generation + 1,
                TotpEnvelope = new VaultKeyEnvelope(Guid.NewGuid(), VaultKeyEnvelopeKind.Totp, header.VaultId, payload),
                PrivateEnvelope = new VaultKeyEnvelope(Guid.NewGuid(), VaultKeyEnvelopeKind.Private, header.VaultId, privatePayload),
                TotpSettings = null,
                FidoFactors = []
            };
            await _repository.ReplaceSecurityMetadataAsync(updated, access, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    /// <summary>Devolve o segredo e a forma do código, ou nulo se não houver inscrição.</summary>
    public async Task<(byte[] Secret, TotpParameters Parameters)?> ReadTotpAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken = default)
    {
        var metadata = await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false);
        if (metadata?.TotpEnvelope is null) return null;
        var envelope = CryptoEnvelopeCodec.Deserialize(metadata.TotpEnvelope.Payload, header.VaultId);
        // O propósito faz parte do contexto autenticado de cada envelope: recusa um envelope válido do mesmo cofre que não seja o segredo TOTP.
        if (envelope.Context.Purpose != EnvelopePurpose.TotpSecret)
            throw new VaultFormatException("The TOTP envelope does not have the TOTP secret purpose.");
        var secret = _crypto.Decrypt(envelope, vaultKey.Span);
        var shape = (await ReadPrivateAsync(header, vaultKey, cancellationToken).ConfigureAwait(false)).Totp;
        return (secret, shape ?? TotpParameters.Default);
    }
    public async Task<bool> IsTotpEnrolledAsync(Guid vaultId, CancellationToken cancellationToken = default)
        => (await _repository.ReadSecurityMetadataAsync(vaultId, cancellationToken).ConfigureAwait(false))?.TotpEnvelope is not null;

    /// <summary>
    /// Remove a inscrição. A geração sobe, para que uma cópia antiga dos metadados não possa
    /// ser reposta em silêncio como se fosse o estado corrente.
    /// </summary>
    public async Task<VaultSecurityMetadata> RemoveTotpAsync(VaultHeader header, CancellationToken cancellationToken = default)
    {
        var metadata = await RequireMetadataAsync(header, cancellationToken).ConfigureAwait(false);
        var updated = metadata with { Generation = metadata.Generation + 1, TotpEnvelope = null, TotpSettings = null };
        await _repository.ReplaceSecurityMetadataAsync(updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<VaultSecurityMetadata> RemoveTotpAsync(VaultAccess access,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        access.ThrowIfRevoked();
        var metadata = await RequireMetadataAsync(access.Header, cancellationToken).ConfigureAwait(false);
        var updated = metadata with { Generation = metadata.Generation + 1, TotpEnvelope = null, TotpSettings = null };
        await _repository.ReplaceSecurityMetadataAsync(updated, access, cancellationToken).ConfigureAwait(false);
        return updated;
    }


    /// <summary>
    /// Lê os metadados privados, ou o equivalente vazio se ainda não existirem.
    /// </summary>
    /// <remarks>
    /// Um cofre escrito antes do ADR-0014 não tem este envelope e tem a forma do TOTP no bloco
    /// em claro. Aqui o claro é aceite como origem, para o cofre continuar a funcionar; a
    /// próxima escrita move-o e limpa o campo antigo. Migrar na leitura seria escrever no
    /// disco por causa de uma leitura.
    /// </remarks>
    public Task<VaultPrivateMetadata> ReadPrivateAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken = default)
        => new VaultPrivateMetadataStore(_repository, _crypto).ReadAsync(header, vaultKey, cancellationToken);

    /// <summary>
    /// Escreve os metadados privados e limpa os campos em claro que eles substituem.
    /// </summary>
    public Task<VaultSecurityMetadata> WritePrivateAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey, VaultPrivateMetadata privateMetadata, CancellationToken cancellationToken = default)
        => new VaultPrivateMetadataStore(_repository, _crypto).WriteAsync(header, vaultKey, privateMetadata, cancellationToken);

    public Task<VaultSecurityMetadata> WritePrivateAsync(VaultAccess access, VaultPrivateMetadata privateMetadata,
        CancellationToken cancellationToken = default)
        => new VaultPrivateMetadataStore(_repository, _crypto).WriteAsync(access, privateMetadata, cancellationToken);

    private async Task<VaultSecurityMetadata> RequireMetadataAsync(VaultHeader header, CancellationToken cancellationToken)
        => await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false)
           ?? throw new VaultFormatException("Este cofre não tem metadados de segurança. Foi criado por uma versão anterior e não pode inscrever um segundo fator.");

    private static EnvelopeContext Context(EnvelopePurpose purpose, VaultHeader header)
        => new(purpose, header.VaultKeyId, VaultEnvelopeBinding.Version, header.VaultId, header.VaultId);

    private static byte[] Serialize(CryptoEnvelope envelope) => CryptoEnvelopeCodec.Serialize(envelope);

    private static byte[] ComputeCheck(ReadOnlySpan<byte> recoveryKey, ReadOnlySpan<byte> salt, Guid vaultId)
    {
        var material = new byte[recoveryKey.Length + salt.Length + 16];
        recoveryKey.CopyTo(material);
        salt.CopyTo(material.AsSpan(recoveryKey.Length));
        vaultId.TryWriteBytes(material.AsSpan(recoveryKey.Length + salt.Length), bigEndian: true, out _);
        try { return SHA256.HashData(material); }
        finally { CryptographicOperations.ZeroMemory(material); }
    }

    private static byte[] CreateFactorSalt(Guid vaultId, ReadOnlySpan<byte> credentialId)
    {
        var material = new byte["PocketVault/FidoSalt/v1"u8.Length + 16 + credentialId.Length];
        "PocketVault/FidoSalt/v1"u8.CopyTo(material);
        vaultId.TryWriteBytes(material.AsSpan("PocketVault/FidoSalt/v1"u8.Length), bigEndian: true, out _);
        credentialId.CopyTo(material.AsSpan("PocketVault/FidoSalt/v1"u8.Length + 16));
        try { return SHA256.HashData(material); }
        finally { CryptographicOperations.ZeroMemory(material); }
    }
}
