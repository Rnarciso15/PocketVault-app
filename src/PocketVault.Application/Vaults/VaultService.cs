// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

public sealed class VaultService : IVaultService
{
    private const uint SchemaVersion = VaultHeaderContextCodec.NewVaultSchemaVersion;
    private readonly IVaultRepository _repository;
    private readonly IKeyDerivationService _keyDerivation;
    private readonly ICryptoService _crypto;

    public VaultService(IVaultRepository repository, IKeyDerivationService keyDerivation, ICryptoService crypto)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _keyDerivation = keyDerivation ?? throw new ArgumentNullException(nameof(keyDerivation));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
    }

    public async Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default)
    {
        if (masterPassword.IsEmpty) throw new ArgumentException("A master password is required.", nameof(masterPassword));
        var salt = RandomNumberGenerator.GetBytes(16);
        var vaultKey = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize);
        var vaultId = NewGuid();
        var vaultKeyId = NewGuid();
        byte[]? masterKey = null;
        byte[]? aad = null;
        byte[]? wrapped = null;
        try
        {
            var provisionalHeader = new VaultHeader(CryptoEnvelope.CurrentVersion, SchemaVersion, vaultId, KdfAlgorithm.Argon2id,
                KdfParameters.Recommended, salt, vaultKeyId, [1]);
            aad = VaultHeaderContextCodec.Create(provisionalHeader);
            masterKey = await DeriveMasterKeyAsync(masterPassword, salt, KdfParameters.Recommended, cancellationToken).ConfigureAwait(false);
            var context = new EnvelopeContext(EnvelopePurpose.WrappedVaultKey, vaultKeyId, VaultEnvelopeBinding.Version, vaultId, vaultId);
            wrapped = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(vaultKey, masterKey, context, aad));
            var header = provisionalHeader with { WrappedVaultKey = wrapped };
            await _repository.CreateAsync(header, cancellationToken);
            wrapped = null; // Repository owns a copied SQLite value after a successful write.
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(vaultKey);
            if (masterKey is not null) CryptographicOperations.ZeroMemory(masterKey);
            if (aad is not null) CryptographicOperations.ZeroMemory(aad);
            if (wrapped is not null) CryptographicOperations.ZeroMemory(wrapped);
        }
    }

    public async Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default)
    {
        if (masterPassword.IsEmpty) throw new ArgumentException("A master password is required.", nameof(masterPassword));
        // Um esquema demasiado recente é recusado ao validar o cabeçalho, antes de gastar Argon2id.
        var header = await _repository.ReadHeaderAsync(cancellationToken);
        byte[]? masterKey = null;
        byte[]? aad = null;
        byte[]? vaultKey = null;
        try
        {
            aad = VaultHeaderContextCodec.Create(header);
            var envelope = CryptoEnvelopeCodec.Deserialize(header.WrappedVaultKey, header.VaultId);
            EnsureWrappedKeyContext(envelope, header);
            masterKey = await DeriveMasterKeyAsync(masterPassword, header.Salt, header.KdfParameters, cancellationToken).ConfigureAwait(false);
            vaultKey = _crypto.Decrypt(envelope, masterKey, aad);
            if (vaultKey.Length != CryptoSizes.KeySize) throw new VaultFormatException("The wrapped vault key has an invalid length.");
            var access = new VaultAccess(header, new SensitiveBuffer(vaultKey));
            vaultKey = null;
            return access;
        }
        finally
        {
            if (masterKey is not null) CryptographicOperations.ZeroMemory(masterKey);
            if (aad is not null) CryptographicOperations.ZeroMemory(aad);
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    public async Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default)
    {
        var current = ValidateAccess(access);
        if (currentMasterPassword.IsEmpty) throw new ArgumentException("The current master password is required.", nameof(currentMasterPassword));
        if (newMasterPassword.IsEmpty) throw new ArgumentException("A master password is required.", nameof(newMasterPassword));
        byte[]? currentMasterKey = null;
        byte[]? currentAad = null;
        byte[]? verifiedVaultKey = null;
        byte[]? newSalt = null;
        byte[]? newMasterKey = null;
        byte[]? newAad = null;
        byte[]? wrapped = null;
        try
        {
            // Authenticate the current credential before building or writing any replacement header.
            currentAad = VaultHeaderContextCodec.Create(current);
            var currentEnvelope = CryptoEnvelopeCodec.Deserialize(current.WrappedVaultKey, current.VaultId);
            EnsureWrappedKeyContext(currentEnvelope, current);
            currentMasterKey = await DeriveMasterKeyAsync(currentMasterPassword, current.Salt, current.KdfParameters, cancellationToken).ConfigureAwait(false);
            verifiedVaultKey = _crypto.Decrypt(currentEnvelope, currentMasterKey, currentAad);
            if (verifiedVaultKey.Length != CryptoSizes.KeySize ||
                !CryptographicOperations.FixedTimeEquals(verifiedVaultKey, access.VaultKey))
                throw new VaultAuthenticationException();

            newSalt = RandomNumberGenerator.GetBytes(16);
            var provisional = current with { Salt = newSalt, KdfParameters = KdfParameters.Recommended, WrappedVaultKey = [1] };
            newAad = VaultHeaderContextCodec.Create(provisional);
            newMasterKey = await DeriveMasterKeyAsync(newMasterPassword, newSalt, provisional.KdfParameters, cancellationToken).ConfigureAwait(false);
            var context = new EnvelopeContext(EnvelopePurpose.WrappedVaultKey, current.VaultKeyId, VaultEnvelopeBinding.Version, current.VaultId, current.VaultId);
            wrapped = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(access.VaultKey, newMasterKey, context, newAad));
            var updated = provisional with { WrappedVaultKey = wrapped };
            access.ThrowIfRevoked();
            await _repository.UpdateHeaderAsync(updated, cancellationToken);
            access.ReplaceHeader(updated);
            newSalt = null; // Ownership transferred to the authenticated header held by VaultAccess.
            wrapped = null;
        }
        finally
        {
            if (currentMasterKey is not null) CryptographicOperations.ZeroMemory(currentMasterKey);
            if (currentAad is not null) CryptographicOperations.ZeroMemory(currentAad);
            if (verifiedVaultKey is not null) CryptographicOperations.ZeroMemory(verifiedVaultKey);
            if (newSalt is not null) CryptographicOperations.ZeroMemory(newSalt);
            if (newMasterKey is not null) CryptographicOperations.ZeroMemory(newMasterKey);
            if (newAad is not null) CryptographicOperations.ZeroMemory(newAad);
            if (wrapped is not null) CryptographicOperations.ZeroMemory(wrapped);
        }
    }

    public async Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        var encryptedEntries = await _repository.ReadEntriesAsync(cancellationToken);
        var entries = new List<LoginEntry>(encryptedEntries.Count);
        foreach (var encrypted in encryptedEntries)
            entries.Add(DecryptEntry(header, access.VaultKey, encrypted));
        return entries;
    }

    /// <summary>
    /// Autentica e decifra cada entrada (uma de cada vez) e deita fora o resultado, para validar
    /// uma cópia antes de a restaurar. A primeira que falhe lança <see cref="BackupIntegrityException"/> com a posição.
    /// </summary>
    public async Task<int> VerifyEntriesAsync(VaultAccess access, Action<int>? verified, CancellationToken cancellationToken)
    {
        var header = ValidateAccess(access);
        var encryptedEntries = await _repository.ReadEntriesAsync(cancellationToken);
        for (var index = 0; index < encryptedEntries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { _ = DecryptEntry(header, access.VaultKey, encryptedEntries[index]); }
            catch (Exception exception) when (exception is VaultAuthenticationException or VaultFormatException or ArgumentException or FormatException or InvalidOperationException)
            {
                throw new PocketVault.Core.Backups.BackupIntegrityException("entrada", index, exception);
            }
            verified?.Invoke(index + 1);
        }
        return encryptedEntries.Count;
    }

    public async Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        var encrypted = await _repository.ReadEntryAsync(entryId, cancellationToken);
        return encrypted is null ? null : DecryptEntry(header, access.VaultKey, encrypted);
    }

    /// <summary>Revisão nova, aleatória; a definição é partilhada com o Web em <see cref="VaultRecordRevision"/>.</summary>
    private static long NextRevision(long previous = 0) => VaultRecordRevision.Next(previous);

    public async Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        if (entry.Id == Guid.Empty) entry = entry with { Id = NewGuid() };
        var created = entry with { Revision = NextRevision() };
        var encrypted = EncryptEntry(header, access.VaultKey, created);
        try
        {
            access.ThrowIfRevoked();
            if (await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false))
            {
                var intent = SyncIntentFactory.Create(VaultRecordType.Entry, SyncOperationKind.Create,
                    encrypted.EntryId, null, encrypted.Revision, encrypted.Envelope);
                await _repository.CreateEntryWithSyncIntentAsync(encrypted, intent, cancellationToken).ConfigureAwait(false);
            }
            else await _repository.CreateEntryAsync(encrypted, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(encrypted.Envelope); }
        return created;
    }

    public async Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        var header = ValidateAccess(access);

        var chunk = new List<EncryptedEntry>(batchSize);
        var total = 0;
        try
        {
            await foreach (var entry in entries.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                // The span is never held across an await: plaintext residency stays at one entry.
                var identified = entry.Id == Guid.Empty ? entry with { Id = NewGuid() } : entry;
                chunk.Add(EncryptEntry(header, access.VaultKey, identified with { Revision = NextRevision() }));
                if (chunk.Count < batchSize) continue;
                total += await FlushAsync(access, chunk).ConfigureAwait(false);
                written?.Report(total);
            }

            if (chunk.Count > 0)
            {
                total += await FlushAsync(access, chunk).ConfigureAwait(false);
                written?.Report(total);
            }
            return total;
        }
        finally
        {
            foreach (var pending in chunk) CryptographicOperations.ZeroMemory(pending.Envelope);
        }
    }

    /// <summary>
    /// Writes one batch. The cancellation token is deliberately not passed on: cancellation is
    /// honoured between batches, so an import is atomic per batch.
    /// </summary>
    /// <remarks>
    /// Since the token stops here, the explicit revocation check is what prevents a batch encrypted
    /// with a possibly-zeroed key from reaching the database.
    /// </remarks>
    private async Task<int> FlushAsync(VaultAccess access, List<EncryptedEntry> chunk)
    {
        var count = chunk.Count;
        try
        {
            access.ThrowIfRevoked();
            if (await _repository.HasSyncSchemaAsync(CancellationToken.None).ConfigureAwait(false))
            {
                var intents = chunk.Select(entry =>
                    (entry, SyncIntentFactory.Create(VaultRecordType.Entry, SyncOperationKind.Create,
                        entry.EntryId, null, entry.Revision, entry.Envelope))).ToArray();
                await _repository.CreateEntriesWithSyncIntentsAsync(intents, CancellationToken.None).ConfigureAwait(false);
            }
            else await _repository.CreateEntriesAsync(chunk, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            foreach (var stored in chunk) CryptographicOperations.ZeroMemory(stored.Envelope);
            chunk.Clear();
        }
        return count;
    }

    public async Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        if (entry.Id == Guid.Empty || entry.Revision < 1) throw new VaultFormatException("The entry revision is invalid.");
        var updated = entry with { Revision = NextRevision(entry.Revision) };
        var unknown = await ReadUnknownMembersAsync(header, access, entry, cancellationToken).ConfigureAwait(false);
        var encrypted = EncryptEntry(header, access.VaultKey, updated, unknown);
        try
        {
            access.ThrowIfRevoked();
            var updatedWithIntent = await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false)
                ? await _repository.UpdateEntryWithSyncIntentAsync(encrypted, entry.Revision,
                    SyncIntentFactory.Create(VaultRecordType.Entry, SyncOperationKind.Update, encrypted.EntryId,
                        entry.Revision, encrypted.Revision, encrypted.Envelope), cancellationToken).ConfigureAwait(false)
                : await _repository.UpdateEntryAsync(encrypted, entry.Revision, cancellationToken).ConfigureAwait(false);
            if (!updatedWithIntent)
                throw new VaultConcurrencyException();
        }
        finally { CryptographicOperations.ZeroMemory(encrypted.Envelope); }
        return updated;
    }

    public async Task<IReadOnlyList<LoginEntry>> UpdateEntriesAsync(VaultAccess access,
        IReadOnlyList<LoginEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0) return [];
        var requested = entries.ToArray();
        var header = ValidateAccess(access);
        var ids = new HashSet<Guid>();
        var updated = new List<LoginEntry>(requested.Length);
        var encrypted = new List<EncryptedEntry>(requested.Length);
        try
        {
            foreach (var entry in requested)
            {
                if (entry.Id == Guid.Empty || entry.Revision < 1 || !ids.Add(entry.Id))
                    throw new VaultFormatException("The entry batch is invalid.");
                var changed = entry with { Revision = NextRevision(entry.Revision) };
                var unknown = await ReadUnknownMembersAsync(header, access, entry, cancellationToken).ConfigureAwait(false);
                updated.Add(changed);
                encrypted.Add(EncryptEntry(header, access.VaultKey, changed, unknown));
            }

            access.ThrowIfRevoked();
            var hasSyncSchema = await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false);
            access.ThrowIfRevoked();
            bool committed;
            if (hasSyncSchema)
            {
                var batch = encrypted.Select((item, index) => (Entry: item, ExpectedRevision: requested[index].Revision,
                    SyncIntentFactory.Create(VaultRecordType.Entry, SyncOperationKind.Update, item.EntryId,
                        requested[index].Revision, item.Revision, item.Envelope))).ToArray();
                committed = await _repository.UpdateEntriesWithSyncIntentsAsync(batch, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var batch = encrypted.Select((item, index) => (Entry: item, ExpectedRevision: requested[index].Revision)).ToArray();
                committed = await _repository.UpdateEntriesAsync(batch, cancellationToken).ConfigureAwait(false);
            }

            if (!committed) throw new VaultConcurrencyException();
            return updated;
        }
        finally
        {
            foreach (var item in encrypted) CryptographicOperations.ZeroMemory(item.Envelope);
        }
    }

    public async Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision, CancellationToken cancellationToken = default)
    {
        _ = ValidateAccess(access);
        if (entryId == Guid.Empty || expectedRevision < 1) throw new VaultFormatException("The entry revision is invalid.");
        access.ThrowIfRevoked();
        var tombstoneRevision = NextRevision(expectedRevision);
        var deleted = await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false)
            ? await _repository.DeleteEntryWithSyncIntentAsync(entryId, expectedRevision,
                SyncIntentFactory.Create(VaultRecordType.Entry, SyncOperationKind.Delete, entryId, expectedRevision,
                    tombstoneRevision, null), cancellationToken).ConfigureAwait(false)
            : await _repository.DeleteEntryAsync(entryId, expectedRevision, cancellationToken).ConfigureAwait(false);
        if (!deleted)
            throw new VaultConcurrencyException();
    }

    /// <summary>Decifra um envelope de conflito exclusivamente dentro de uma sessão desbloqueada.</summary>
    internal LoginEntry DecryptSyncConflictEntry(VaultAccess access, EncryptedEntry encrypted) =>
        DecryptSyncConflictEntry(access, encrypted, out _);

    /// <summary>
    /// Como acima, devolvendo também os membros desconhecidos da versão decifrada, que a escolha de conflito tem de reescrever.
    /// </summary>
    internal LoginEntry DecryptSyncConflictEntry(VaultAccess access, EncryptedEntry encrypted, out UnknownPayloadMembers? unknown)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        return DecryptEntry(ValidateAccess(access), access.VaultKey, encrypted, out unknown);
    }

    /// <summary>Recifra a escolha de conflito já normalizada pela aplicação.</summary>
    internal EncryptedEntry EncryptSyncConflictEntry(VaultAccess access, LoginEntry entry, UnknownPayloadMembers? unknown = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return EncryptEntry(ValidateAccess(access), access.VaultKey, entry, unknown);
    }

    /// <summary>
    /// Lê o registo guardado e devolve os membros desconhecidos do seu payload, para uma atualização os preservar.
    /// </summary>
    /// <remarks>
    /// Registo em falta ou com revisão diferente falha já com a exceção de concorrência. Um registo ilegível
    /// não bloqueia a atualização (nada a preservar; sobrescreve-se).
    /// </remarks>
    private async Task<UnknownPayloadMembers?> ReadUnknownMembersAsync(VaultHeader header, VaultAccess access,
        LoginEntry entry, CancellationToken cancellationToken)
    {
        var stored = await _repository.ReadEntryAsync(entry.Id, cancellationToken).ConfigureAwait(false);
        if (stored is null || stored.Revision != entry.Revision) throw new VaultConcurrencyException();
        try
        {
            DecryptEntry(header, access.VaultKey, stored, out var unknown);
            return unknown;
        }
        catch (VaultFormatException) { return null; }
        catch (CryptographicException) { return null; }
    }

    private EncryptedEntry EncryptEntry(VaultHeader header, ReadOnlySpan<byte> vaultKey, LoginEntry entry,
        UnknownPayloadMembers? unknown = null)
    {
        byte[]? plaintext = null;
        byte[]? envelope = null;
        try
        {
            plaintext = VaultEntryPayloadCodec.Serialize(entry, unknown);
            var context = new EnvelopeContext(EnvelopePurpose.VaultEntry, header.VaultKeyId, VaultEnvelopeBinding.Version, entry.Id, header.VaultId);
            envelope = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(plaintext, vaultKey, context));
            return new EncryptedEntry(entry.Id, entry.Revision, envelope);
        }
        finally
        {
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private LoginEntry DecryptEntry(VaultHeader header, ReadOnlySpan<byte> vaultKey, EncryptedEntry encrypted) =>
        DecryptEntry(header, vaultKey, encrypted, out _);

    private LoginEntry DecryptEntry(VaultHeader header, ReadOnlySpan<byte> vaultKey, EncryptedEntry encrypted,
        out UnknownPayloadMembers? unknown)
    {
        unknown = null;
        byte[]? plaintext = null;
        try
        {
            var envelope = CryptoEnvelopeCodec.Deserialize(encrypted.Envelope, header.VaultId);
            var expected = new EnvelopeContext(EnvelopePurpose.VaultEntry, header.VaultKeyId, VaultEnvelopeBinding.Version, encrypted.EntryId, header.VaultId);
            if (envelope.Context != expected) throw new VaultFormatException("The encrypted entry context is invalid.");
            plaintext = _crypto.Decrypt(envelope, vaultKey);
            var entry = VaultEntryPayloadCodec.Deserialize(plaintext, encrypted.Revision, out unknown);
            if (entry.Id != encrypted.EntryId) throw new VaultFormatException("The encrypted entry identifier is invalid.");
            return entry;
        }
        finally
        {
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static VaultHeader ValidateAccess(VaultAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        VaultHeaderContextCodec.ValidateHeaderFields(access.Header);
        if (access.VaultKey.Length != CryptoSizes.KeySize) throw new VaultFormatException("The vault key is invalid.");
        return access.Header;
    }

    private static void EnsureWrappedKeyContext(CryptoEnvelope envelope, VaultHeader header)
    {
        var expected = new EnvelopeContext(EnvelopePurpose.WrappedVaultKey, header.VaultKeyId, VaultEnvelopeBinding.Version, header.VaultId, header.VaultId);
        if (envelope.Context != expected) throw new VaultFormatException("The wrapped vault key context is invalid.");
    }

    private static Guid NewGuid() => new(RandomNumberGenerator.GetBytes(16), bigEndian: true);

    /// <summary>
    /// Argon2id is synchronous in its adapter; it runs on the thread pool to keep the dispatcher
    /// responsive. A run cannot be interrupted; a late cancellation zeroes the result before use.
    /// </summary>
    private async Task<byte[]> DeriveMasterKeyAsync(ReadOnlyMemory<byte> password, byte[] salt, KdfParameters parameters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await Task.Run(
            () => _keyDerivation.DeriveKey(password.Span, salt, parameters, CryptoSizes.KeySize),
            CancellationToken.None).ConfigureAwait(false);
        if (!cancellationToken.IsCancellationRequested) return result;
        CryptographicOperations.ZeroMemory(result);
        cancellationToken.ThrowIfCancellationRequested();
        throw new OperationCanceledException(cancellationToken);
    }
}
