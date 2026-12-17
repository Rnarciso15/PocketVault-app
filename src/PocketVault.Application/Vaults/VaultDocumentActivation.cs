// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Backups;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

public enum DocumentActivationOutcome
{
    /// <summary>O cofre subiu de esquema nesta chamada.</summary>
    Activated,

    /// <summary>Já estava. Não se escreveu nada.</summary>
    AlreadyActive
}

public interface IVaultDocumentActivation
{
    bool IsActive(VaultAccess access);

    Task<DocumentActivationOutcome> ActivateAsync(VaultAccess access, ReadOnlyMemory<byte> masterPassword,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A subida para o esquema dos documentos: explícita, uma vez, e com password.
/// </summary>
/// <remarks>
/// <para><b>Não acontece no desbloqueio:</b> quem nunca usar documentos nunca sobe de esquema e o
/// cofre continua a abrir em versões anteriores.</para>
///
/// <para><b>Pede a password outra vez:</b> o novo AAD do cabeçalho autentica a VEK embrulhada e
/// reembrulhá-la exige a chave-mestra, que não se guarda desde o desbloqueio.</para>
///
/// <para><b>Só a VEK é reembrulhada:</b> entradas, notas e envelopes de segurança levam
/// <see cref="VaultEnvelopeBinding.Version"/> (imóvel) e não são tocados.</para>
///
/// <para><b>Ordem:</b> deriva, desembrulha, confere com a sessão, reembrulha em memória, cria e valida
/// o `.pvbak` (sem promover) e só então abre a transação que cria a tabela e grava o cabeçalho.
/// Qualquer falha antes do commit deixa o cofre no esquema 1, utilizável.</para>
/// </remarks>
public sealed class VaultDocumentActivation : IVaultDocumentActivation
{
    private readonly IVaultRepository _repository;
    private readonly IKeyDerivationService _keyDerivation;
    private readonly ICryptoService _crypto;
    private readonly IPreMigrationBackupService _backups;
    private readonly IVaultRestoreCoordinator _restore;

    public VaultDocumentActivation(IVaultRepository repository, IKeyDerivationService keyDerivation, ICryptoService crypto,
        IPreMigrationBackupService backups, IVaultRestoreCoordinator restore)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _keyDerivation = keyDerivation ?? throw new ArgumentNullException(nameof(keyDerivation));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _restore = restore ?? throw new ArgumentNullException(nameof(restore));
    }

    public bool IsActive(VaultAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        return access.Header.SchemaVersion >= VaultHeaderContextCodec.DocumentsSchemaVersion;
    }

    public async Task<DocumentActivationOutcome> ActivateAsync(VaultAccess access, ReadOnlyMemory<byte> masterPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        if (masterPassword.IsEmpty) throw new ArgumentException("A master password is required.", nameof(masterPassword));
        access.ThrowIfRevoked();

        var header = access.Header;
        VaultHeaderContextCodec.ValidateHeaderFields(header);
        if (IsActive(access)) return DocumentActivationOutcome.AlreadyActive;
        if (header.SchemaVersion != VaultHeaderContextCodec.NewVaultSchemaVersion)
            throw new VaultFormatException("Este cofre não está num esquema que esta ativação saiba subir.");

        byte[]? masterKey = null;
        byte[]? currentAad = null;
        byte[]? migratedAad = null;
        byte[]? unwrapped = null;
        byte[]? wrapped = null;
        try
        {
            currentAad = VaultHeaderContextCodec.Create(header);
            var currentEnvelope = CryptoEnvelopeCodec.Deserialize(header.WrappedVaultKey, header.VaultId);
            var context = new EnvelopeContext(EnvelopePurpose.WrappedVaultKey, header.VaultKeyId,
                VaultEnvelopeBinding.Version, header.VaultId, header.VaultId);
            if (currentEnvelope.Context != context) throw new VaultFormatException("The wrapped vault key context is invalid.");

            masterKey = await DeriveMasterKeyAsync(masterPassword, header.Salt, header.KdfParameters, cancellationToken).ConfigureAwait(false);
            unwrapped = _crypto.Decrypt(currentEnvelope, masterKey, currentAad);

            // A password pode ser certa para o cofre mas não a da sessão aberta; reembrulhar sob outra chave mudaria a password.
            if (unwrapped.Length != CryptoSizes.KeySize ||
                !CryptographicOperations.FixedTimeEquals(unwrapped, access.VaultKey))
                throw new VaultAuthenticationException();

            var migrated = header with { SchemaVersion = VaultHeaderContextCodec.DocumentsSchemaVersion };
            migratedAad = VaultHeaderContextCodec.Create(migrated);
            wrapped = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(unwrapped, masterKey, context, migratedAad));
            migrated = migrated with { WrappedVaultKey = wrapped };

            access.ThrowIfRevoked();
            await _backups.CreateAndValidateAsync(async (backup, token) =>
            {
                if (string.IsNullOrWhiteSpace(backup.FileName)
                    || !string.Equals(backup.FileName, Path.GetFileName(backup.FileName), StringComparison.Ordinal)
                    || !string.Equals(Path.GetExtension(backup.FileName), ".pvbak", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O serviço de cópias não devolveu um ficheiro .pvbak válido.");

                await using var prepared = await _restore.PrepareForValidationAsync(
                    backup.FileName, masterPassword, access, token).ConfigureAwait(false);
                if (!prepared.Plan.IsComplete || prepared.Plan.VaultId != header.VaultId)
                    throw new InvalidDataException("A cópia pré-migração não representa integralmente este cofre.");
            }, cancellationToken).ConfigureAwait(false);

            access.ThrowIfRevoked();
            if (!await _repository.MigrateToDocumentsSchemaAsync(migrated, cancellationToken).ConfigureAwait(false))
                return DocumentActivationOutcome.AlreadyActive;

            access.ReplaceHeader(migrated);
            wrapped = null;
            return DocumentActivationOutcome.Activated;
        }
        finally
        {
            if (masterKey is not null) CryptographicOperations.ZeroMemory(masterKey);
            if (currentAad is not null) CryptographicOperations.ZeroMemory(currentAad);
            if (migratedAad is not null) CryptographicOperations.ZeroMemory(migratedAad);
            if (unwrapped is not null) CryptographicOperations.ZeroMemory(unwrapped);
            if (wrapped is not null) CryptographicOperations.ZeroMemory(wrapped);
        }
    }

    /// <summary>O mesmo desenho do <see cref="VaultService"/>: fora do dispatcher, sem cancelar a meio.</summary>
    private async Task<byte[]> DeriveMasterKeyAsync(ReadOnlyMemory<byte> password, byte[] salt, KdfParameters parameters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await Task.Run(
            () => _keyDerivation.DeriveKey(password.Span, salt, parameters, CryptoSizes.KeySize),
            CancellationToken.None).ConfigureAwait(false);
        if (!cancellationToken.IsCancellationRequested) return result;
        CryptographicOperations.ZeroMemory(result);
        throw new OperationCanceledException(cancellationToken);
    }
}
