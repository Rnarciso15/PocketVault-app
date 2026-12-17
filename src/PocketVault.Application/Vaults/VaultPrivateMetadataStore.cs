// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// O envelope privado do cofre: ler e escrever, e num sítio só.
/// </summary>
/// <remarks>
/// Separado do <see cref="VaultSecurityService"/> para o restauro (que guarda aqui a marca de
/// restauro incompleto) não arrastar a maquinaria FIDO/recuperação; o contexto do envelope é construído só aqui.
/// </remarks>
public sealed class VaultPrivateMetadataStore
{
    private readonly IVaultRepository _repository;
    private readonly ICryptoService _crypto;

    public VaultPrivateMetadataStore(IVaultRepository repository, ICryptoService crypto)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
    }

    /// <summary>
    /// Lê os metadados privados, ou o equivalente vazio se ainda não existirem.
    /// </summary>
    /// <remarks>
    /// Um cofre anterior ao ADR-0014 tem a forma do TOTP em claro; aceita-se como origem e a próxima
    /// escrita move-a (não se migra na leitura).
    /// </remarks>
    public async Task<VaultPrivateMetadata> ReadAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken = default)
    {
        var metadata = await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false);
        if (metadata is null) return VaultPrivateMetadata.Empty;
        if (metadata.PrivateEnvelope is null)
            return new VaultPrivateMetadata(metadata.TotpSettings, metadata.FidoFactors);

        var envelope = CryptoEnvelopeCodec.Deserialize(metadata.PrivateEnvelope.Payload, header.VaultId);
        // Ver ReadTotpAsync: o propósito autenticado tem de ser o dos metadados privados.
        if (envelope.Context.Purpose != EnvelopePurpose.PrivateMetadata)
            throw new VaultFormatException("The private metadata envelope does not have the private metadata purpose.");
        var plaintext = _crypto.Decrypt(envelope, vaultKey.Span);
        try
        {
            return JsonSerializer.Deserialize<VaultPrivateMetadata>(plaintext) ?? VaultPrivateMetadata.Empty;
        }
        catch (JsonException) { throw new VaultFormatException("The private vault metadata is invalid."); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    /// <summary>
    /// Escreve os metadados privados e limpa os campos em claro que eles substituem.
    /// </summary>
    /// <remarks>Exige metadados de segurança existentes: o bloco nasce com a chave de recuperação e não se inventa um sem ela.</remarks>
    public async Task<VaultSecurityMetadata> WriteAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey,
        VaultPrivateMetadata privateMetadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(privateMetadata);
        var metadata = await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false)
            ?? throw new VaultFormatException("Este cofre não tem metadados de segurança. Foi criado por uma versão anterior e não pode inscrever um segundo fator.");

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(privateMetadata);
        try
        {
            var context = new EnvelopeContext(EnvelopePurpose.PrivateMetadata, header.VaultKeyId,
                VaultEnvelopeBinding.Version, header.VaultId, header.VaultId);
            var payload = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(plaintext, vaultKey.Span, context));
            var updated = metadata with
            {
                Generation = metadata.Generation + 1,
                PrivateEnvelope = new VaultKeyEnvelope(Guid.NewGuid(), VaultKeyEnvelopeKind.Private, header.VaultId, payload),
                TotpSettings = null,
                FidoFactors = []
            };
            await _repository.ReplaceSecurityMetadataAsync(updated, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public async Task<VaultSecurityMetadata> WriteAsync(VaultAccess access, VaultPrivateMetadata privateMetadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(privateMetadata);
        var header = access.Header;
        var metadata = await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false)
            ?? throw new VaultFormatException("Este cofre não tem metadados de segurança. Foi criado por uma versão anterior e não pode inscrever um segundo fator.");

        access.ThrowIfRevoked();
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(privateMetadata);
        try
        {
            var context = new EnvelopeContext(EnvelopePurpose.PrivateMetadata, header.VaultKeyId,
                VaultEnvelopeBinding.Version, header.VaultId, header.VaultId);
            var payload = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(plaintext, access.VaultKey, context));
            var updated = metadata with
            {
                Generation = metadata.Generation + 1,
                PrivateEnvelope = new VaultKeyEnvelope(Guid.NewGuid(), VaultKeyEnvelopeKind.Private, header.VaultId, payload),
                TotpSettings = null,
                FidoFactors = []
            };
            await _repository.ReplaceSecurityMetadataAsync(updated, access, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }
}
