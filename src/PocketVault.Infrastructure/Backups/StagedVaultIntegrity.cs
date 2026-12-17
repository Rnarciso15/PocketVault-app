// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.Infrastructure.Backups;

/// <summary>
/// Autentica todo o material cifrado de uma cópia preparada antes de ela poder substituir o cofre.
/// </summary>
/// <remarks>
/// <para>A verificação estrutural do SQLite e o cabeçalho não olham para os envelopes dos registos;
/// sem isto, uma cópia com bytes estragados seria promovida e o cofre saudável ficaria ilegível.</para>
///
/// <para><b>Autentica</b> (sem mudar formato): <c>vault_header.wrapped_vault_key</c> (já por
/// <see cref="VaultService.OpenAsync"/>), cada entrada (<c>DecryptEntry</c>), cada nota
/// (<see cref="VaultNoteService"/>), os metadados dos documentos (<see cref="VaultDocumentService.ReadAllAsync"/>,
/// chamado depois pelo restauro) e, em <c>vault_security.metadata</c>, os envelopes privado e TOTP.</para>
///
/// <para><b>Só valida a forma</b> do que o restauro não tem chave para abrir: envelopes de
/// recuperação, FIDO e do dispositivo, e os campos em claro do bloco de segurança. A tabela
/// <c>migrations</c> é metadado em claro.</para>
///
/// <para>Um registo de cada vez; o segredo TOTP decifrado é zerado aqui e nada vai para registos ou mensagens.</para>
/// </remarks>
internal static class StagedVaultIntegrity
{
    public static async Task VerifyAsync(SqliteVaultRepository repository, VaultService vault, VaultAccess access,
        ICryptoService crypto, IKeyDerivationService keyDerivation, Action<int>? progress, CancellationToken cancellationToken)
    {
        var header = access.Header;
        // O progresso conta registos verificados, sem total: contá-los antes seria ler tudo duas vezes.
        var entries = await vault.VerifyEntriesAsync(access, done => progress?.Invoke(done), cancellationToken).ConfigureAwait(false);
        await new VaultNoteService(repository, crypto).VerifyNotesAsync(access, done => progress?.Invoke(entries + done), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        VaultSecurityMetadata? metadata;
        try { metadata = await repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (IsDamage(exception)) { throw new BackupIntegrityException("metadados de segurança", 0, exception); }
        if (metadata is null) return;

        var vaultKey = access.VaultKey.ToArray();
        try
        {
            try { _ = await new VaultPrivateMetadataStore(repository, crypto).ReadAsync(header, vaultKey, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (IsDamage(exception)) { throw new BackupIntegrityException("metadados privados", 0, exception); }

            try
            {
                var security = new VaultSecurityService(repository, keyDerivation, crypto, new MfaKeyDerivationService(), new RecoveryKeyService());
                if (await security.ReadTotpAsync(header, vaultKey, cancellationToken).ConfigureAwait(false) is { } totp)
                    CryptographicOperations.ZeroMemory(totp.Secret);
            }
            catch (Exception exception) when (IsDamage(exception)) { throw new BackupIntegrityException("segundo fator", 0, exception); }

            // Forma apenas: sem a chave que os cifrou, não há como os autenticar.
            var shapes = new List<VaultKeyEnvelope?>(metadata.FidoEnvelopes) { metadata.DeviceEnvelope, metadata.RecoveryEnvelope };
            for (var index = 0; index < shapes.Count; index++)
            {
                if (shapes[index] is not { } envelope) continue;
                try { _ = CryptoEnvelopeCodec.Deserialize(envelope.Payload, header.VaultId); }
                catch (Exception exception) when (IsDamage(exception)) { throw new BackupIntegrityException("envelope de chave", index, exception); }
            }
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    public static bool IsDamage(Exception exception) =>
        exception is VaultAuthenticationException or VaultFormatException or JsonException or CryptographicException
            or ArgumentException or FormatException or InvalidDataException or InvalidOperationException or OverflowException;
}
