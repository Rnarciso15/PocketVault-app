// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Recovery;

/// <summary>Prepara e confirma a credencial independente que recupera a VEK offline.</summary>
public sealed class RecoveryKitService
{
    private readonly IRecoveryKitStore _store;
    private readonly IRecoveryKitCryptography _kitCryptography;
    private readonly IKeyDerivationService _keyDerivation;
    private readonly ICryptoService _crypto;
    private readonly VaultPrivateMetadataStore _privateMetadata;
    private readonly RecoveryKitMigrationService _migration;
    private readonly IClock _clock;

    public RecoveryKitService(IRecoveryKitStore store, IRecoveryKitCryptography kitCryptography,
        IKeyDerivationService keyDerivation, ICryptoService crypto, VaultPrivateMetadataStore privateMetadata,
        RecoveryKitMigrationService migration, IClock clock)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _kitCryptography = kitCryptography ?? throw new ArgumentNullException(nameof(kitCryptography));
        _keyDerivation = keyDerivation ?? throw new ArgumentNullException(nameof(keyDerivation));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _privateMetadata = privateMetadata ?? throw new ArgumentNullException(nameof(privateMetadata));
        _migration = migration ?? throw new ArgumentNullException(nameof(migration));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<RecoveryKitPreparation> BeginPreparationAsync(VaultAccess access,
        ReadOnlyMemory<byte> currentPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        if (currentPassword.IsEmpty) throw new ArgumentException("A master password is required.", nameof(currentPassword));
        access.ThrowIfRevoked();
        var expected = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (!HeadersEqual(expected.Header, access.Header)) throw new VaultConcurrencyException();
        ValidateSchemaAndKit(expected);

        byte[]? masterKey = null;
        byte[]? vaultKey = null;
        byte[]? currentAad = null;
        byte[]? verifiedVaultKey = null;
        try
        {
            currentAad = VaultHeaderContextCodec.Create(expected.Header);
            var currentEnvelope = CryptoEnvelopeCodec.Deserialize(expected.Header.WrappedVaultKey, expected.Header.VaultId);
            var context = WrappedKeyContext(expected.Header);
            if (currentEnvelope.Context != context) throw new VaultFormatException("The wrapped vault key context is invalid.");
            masterKey = await DeriveKeyAsync(currentPassword, expected.Header.Salt, expected.Header.KdfParameters, cancellationToken).ConfigureAwait(false);
            verifiedVaultKey = _crypto.Decrypt(currentEnvelope, masterKey, currentAad);
            if (verifiedVaultKey.Length != CryptoSizes.KeySize ||
                !CryptographicOperations.FixedTimeEquals(verifiedVaultKey, access.VaultKey))
                throw new VaultAuthenticationException();
            vaultKey = verifiedVaultKey.ToArray();
            await EnsureLocalOnlyAsync(expected.Header, vaultKey, cancellationToken).ConfigureAwait(false);

            var replacementHeader = expected.Header.SchemaVersion == VaultHeaderContextCodec.RecoveryKitSchemaVersion
                ? expected.Header
                : RewrapHeader(expected.Header, VaultHeaderContextCodec.RecoveryKitSchemaVersion, masterKey, vaultKey);
            return CreatePreparation(expected, replacementHeader, expected.Security, vaultKey, recoveryCompletion: false);
        }
        finally
        {
            if (masterKey is not null) CryptographicOperations.ZeroMemory(masterKey);
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
            if (currentAad is not null) CryptographicOperations.ZeroMemory(currentAad);
            if (verifiedVaultKey is not null) CryptographicOperations.ZeroMemory(verifiedVaultKey);
        }
    }

    /// <summary>
    /// Confirma, sem alterar nada, que a password dada é a principal deste cofre: desembrulha a VEK com ela e compara com a da
    /// sessão desbloqueada. Serve para pedir a password outra vez antes de operações que tiram dados do cofre em claro.
    /// </summary>
    public Task<bool> VerifyCurrentPasswordAsync(IVaultSession session, ReadOnlyMemory<byte> password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (password.IsEmpty) return Task.FromResult(false);
        if (session is not VaultSession concrete) throw new VaultLockedException();
        return concrete.RunWithAccessAsync(async (access, token) =>
        {
            byte[]? masterKey = null, aad = null, unwrapped = null;
            try
            {
                var state = await _store.ReadAsync(token).ConfigureAwait(false);
                if (!HeadersEqual(state.Header, access.Header)) throw new VaultConcurrencyException();
                aad = VaultHeaderContextCodec.Create(state.Header);
                var envelope = CryptoEnvelopeCodec.Deserialize(state.Header.WrappedVaultKey, state.Header.VaultId);
                masterKey = await DeriveKeyAsync(password, state.Header.Salt, state.Header.KdfParameters, token).ConfigureAwait(false);
                try { unwrapped = _crypto.Decrypt(envelope, masterKey, aad); }
                catch (VaultAuthenticationException) { return false; }
                catch (System.Security.Cryptography.CryptographicException) { return false; }
                return unwrapped.Length == CryptoSizes.KeySize && CryptographicOperations.FixedTimeEquals(unwrapped, access.VaultKey);
            }
            finally
            {
                if (masterKey is not null) CryptographicOperations.ZeroMemory(masterKey);
                if (aad is not null) CryptographicOperations.ZeroMemory(aad);
                if (unwrapped is not null) CryptographicOperations.ZeroMemory(unwrapped);
            }
        }, cancellationToken);
    }

    public Task<RecoveryKitState> ReadStateAsync(CancellationToken cancellationToken = default) =>
        _store.ReadAsync(cancellationToken);

    public Task<RecoveryKitPreparation> BeginPreparationAsync(IVaultSession session,
        ReadOnlyMemory<byte> currentPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not VaultSession concrete) throw new VaultLockedException();
        return concrete.RunWithAccessAsync((access, token) =>
            BeginPreparationAsync(access, currentPassword, token), cancellationToken);
    }

    /// <summary>
    /// Verifica, sem alterar nada, que o código que a pessoa guardou abre o kit ativo deste cofre.
    /// Só lê o estado, desembrulha a VEK em memória e compara-a com a da sessão desbloqueada; não
    /// grava, não substitui chaves e não devolve nem regista o código.
    /// </summary>
    public Task<bool> VerifyActiveKitAsync(IVaultSession session, ReadOnlyMemory<char> recoveryCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not VaultSession concrete) throw new VaultLockedException();
        return concrete.RunWithAccessAsync((access, token) => VerifyActiveKitAsync(access, recoveryCode, token), cancellationToken);
    }

    public async Task<bool> VerifyActiveKitAsync(VaultAccess access, ReadOnlyMemory<char> recoveryCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        access.ThrowIfRevoked();
        var parsed = new byte[CryptoSizes.KeySize];
        try
        {
            if (!RecoveryKitKeyCodec.TryParse(recoveryCode.Span, parsed)) return false;
            var snapshot = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
            ValidateSchemaAndKit(snapshot);
            if (snapshot.Kit is null || snapshot.Header.SchemaVersion != VaultHeaderContextCodec.RecoveryKitSchemaVersion) return false;
            using var unwrapped = _kitCryptography.Unwrap(snapshot.Header, snapshot.Kit, parsed);
            return CryptographicOperations.FixedTimeEquals(unwrapped.Span, access.VaultKey);
        }
        catch (VaultAuthenticationException) { return false; }
        finally { CryptographicOperations.ZeroMemory(parsed); }
    }

    public async Task<VaultRecoverySession> BeginRecoveryAsync(ReadOnlyMemory<char> recoveryCode,
        CancellationToken cancellationToken = default)
    {
        var recoveryKey = new byte[CryptoSizes.KeySize];
        try
        {
            if (!RecoveryKitKeyCodec.TryParse(recoveryCode.Span, recoveryKey)) throw new VaultAuthenticationException();
            var snapshot = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
            ValidateSchemaAndKit(snapshot);
            if (snapshot.Header.SchemaVersion != VaultHeaderContextCodec.RecoveryKitSchemaVersion || snapshot.Kit is null)
                throw new VaultAuthenticationException();
            var vaultKey = _kitCryptography.Unwrap(snapshot.Header, snapshot.Kit, recoveryKey);
            try
            {
                var copy = vaultKey.Span.ToArray();
                try { await EnsureLocalOnlyAsync(snapshot.Header, copy, cancellationToken).ConfigureAwait(false); }
                finally { CryptographicOperations.ZeroMemory(copy); }
                return new VaultRecoverySession(snapshot, vaultKey, _clock.UtcNow + VaultRecoverySession.Lifetime);
            }
            catch { vaultKey.Dispose(); throw; }
        }
        finally { CryptographicOperations.ZeroMemory(recoveryKey); }
    }

    public async Task<RecoveryKitPreparation> PrepareCompletionAsync(VaultRecoverySession session,
        ReadOnlyMemory<byte> newPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (newPassword.IsEmpty) throw new ArgumentException("A master password is required.", nameof(newPassword));
        session.ThrowIfUnavailable(_clock.UtcNow);
        var snapshot = session.Snapshot;
        ValidateSchemaAndKit(snapshot);
        if (snapshot.Kit is null || snapshot.Header.SchemaVersion != VaultHeaderContextCodec.RecoveryKitSchemaVersion)
            throw new VaultFormatException("O cofre não tem um kit de recuperação ativo.");

        byte[]? vaultKey = null;
        byte[]? salt = null;
        byte[]? masterKey = null;
        byte[]? aad = null;
        byte[]? wrapped = null;
        try
        {
            vaultKey = session.CopyVaultKey(_clock.UtcNow);
            salt = RandomNumberGenerator.GetBytes(16);
            var provisional = snapshot.Header with
            {
                KdfParameters = KdfParameters.Recommended,
                Salt = salt,
                WrappedVaultKey = snapshot.Header.WrappedVaultKey.ToArray()
            };
            aad = VaultHeaderContextCodec.Create(provisional);
            masterKey = await DeriveKeyAsync(newPassword, salt, provisional.KdfParameters, cancellationToken).ConfigureAwait(false);
            wrapped = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(vaultKey, masterKey,
                WrappedKeyContext(provisional), aad));
            var replacementHeader = provisional with { WrappedVaultKey = wrapped };
            var replacementSecurity = await PrepareReplacementSecurityAsync(snapshot, vaultKey, cancellationToken).ConfigureAwait(false);
            return CreatePreparation(snapshot, replacementHeader, replacementSecurity, vaultKey, recoveryCompletion: true);
        }
        finally
        {
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
            if (salt is not null) CryptographicOperations.ZeroMemory(salt);
            if (masterKey is not null) CryptographicOperations.ZeroMemory(masterKey);
            if (aad is not null) CryptographicOperations.ZeroMemory(aad);
            if (wrapped is not null) CryptographicOperations.ZeroMemory(wrapped);
        }
    }

    public async Task<bool> ConfirmPreparationAsync(RecoveryKitPreparation preparation, VaultAccess access,
        ReadOnlyMemory<char> confirmation, ReadOnlyMemory<byte> currentPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        ArgumentNullException.ThrowIfNull(access);
        if (preparation.IsRecoveryCompletion) throw new InvalidOperationException("Esta preparação pertence a uma recuperação.");
        if (_clock.UtcNow >= preparation.ExpiresUtc) throw new VaultLockedException();
        if (!preparation.TryBeginCommit()) throw new InvalidOperationException("A preparação já está a ser confirmada.");
        try
        {
            if (!ConfirmationMatches(preparation, confirmation, access.VaultKey)) return false;
            var committed = await _migration.CommitAsync(access, preparation.Expected, preparation.Replacement,
                currentPassword, cancellationToken).ConfigureAwait(false);
            if (!committed) throw new VaultConcurrencyException();
            if (committed) preparation.Dispose();
            return committed;
        }
        finally { preparation.EndCommit(); }
    }

    public async Task<bool> ConfirmPreparationAsync(RecoveryKitPreparation preparation, IVaultSession session,
        ReadOnlyMemory<char> confirmation, ReadOnlyMemory<byte> currentPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not VaultSession concrete) throw new VaultLockedException();
        try
        {
            return await concrete.RunWithAccessAsync((access, token) =>
                ConfirmPreparationAsync(preparation, access, confirmation, currentPassword, token), cancellationToken).ConfigureAwait(false);
        }
        catch (VaultLockedException)
        {
            // A lock can revoke the session immediately after the SQLite commit linearizes.
            // In that case the session wrapper discards the result even though the new kit is active.
            var current = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (HeadersEqual(current.Header, preparation.Replacement.Header) && current.Kit is not null
                && RecoveryKitCodec.Serialize(current.Kit).AsSpan().SequenceEqual(RecoveryKitCodec.Serialize(preparation.Replacement.Kit)))
                return true;
            throw;
        }
    }

    public async Task<bool> CompleteRecoveryAsync(VaultRecoverySession session, RecoveryKitPreparation preparation,
        ReadOnlyMemory<char> confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(preparation);
        if (!preparation.IsRecoveryCompletion) throw new InvalidOperationException("Esta preparação não pertence a uma recuperação.");
        if (_clock.UtcNow >= preparation.ExpiresUtc) throw new VaultLockedException();
        session.ThrowIfUnavailable(_clock.UtcNow);
        if (!preparation.TryBeginCommit()) throw new InvalidOperationException("A preparação já está a ser confirmada.");
        byte[]? vaultKey = null;
        try
        {
            vaultKey = session.CopyVaultKey(_clock.UtcNow);
            if (!ConfirmationMatches(preparation, confirmation, vaultKey)) return false;
            var committed = await _migration.CommitRecoveryAsync(session, preparation.Replacement,
                _clock.UtcNow, cancellationToken).ConfigureAwait(false);
            if (!committed) throw new VaultConcurrencyException();
            if (committed) preparation.Dispose();
            return committed;
        }
        finally
        {
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
            preparation.EndCommit();
        }
    }

    private RecoveryKitPreparation CreatePreparation(RecoveryKitState expected, VaultHeader replacementHeader,
        VaultSecurityMetadata? replacementSecurity, ReadOnlySpan<byte> vaultKey, bool recoveryCompletion)
    {
        var key = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize);
        try
        {
            var generation = expected.Kit is null ? 1UL : checked(expected.Kit.Generation + 1);
            if (generation > long.MaxValue) throw new VaultFormatException("A geração do kit de recuperação atingiu o limite.");
            var record = _kitCryptography.Wrap(replacementHeader, Guid.NewGuid(), generation, key, vaultKey);
            using (var proof = _kitCryptography.Unwrap(replacementHeader, record, key))
                if (!CryptographicOperations.FixedTimeEquals(proof.Span, vaultKey)) throw new VaultAuthenticationException();
            var ownedHeader = replacementHeader with
            {
                Salt = replacementHeader.Salt.ToArray(),
                WrappedVaultKey = replacementHeader.WrappedVaultKey.ToArray()
            };
            var ownedRecord = record with { WrappedVaultKey = record.WrappedVaultKey.ToArray() };
            var preparation = new RecoveryKitPreparation(expected,
                new RecoveryKitReplacement(ownedHeader, ownedRecord, replacementSecurity), key,
                RecoveryKitKeyCodec.Format(key), recoveryCompletion, _clock.UtcNow + VaultRecoverySession.Lifetime);
            key = null!;
            return preparation;
        }
        finally { if (key is not null) CryptographicOperations.ZeroMemory(key); }
    }

    private async Task<VaultSecurityMetadata?> PrepareReplacementSecurityAsync(RecoveryKitState snapshot,
        ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
    {
        if (snapshot.Security is null) return null;
        var metadata = snapshot.Security;
        var privateData = await _privateMetadata.ReadAsync(snapshot.Header, vaultKey, cancellationToken).ConfigureAwait(false);
        if (privateData.DesktopSyncCredential is not null)
            throw new VaultFormatException("A recuperação do kit só é suportada num cofre local.");
        var enrolledTotp = metadata.TotpEnvelope is not null || metadata.TotpSettings is not null || privateData.Totp is not null;
        var updatedPrivate = privateData with
        {
            Totp = null,
            FidoFactors = [],
            DesktopSyncCredential = null,
            RequiresTotpReenrollment = enrolledTotp
        };
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(updatedPrivate);
        byte[]? privateEnvelope = null;
        try
        {
            var context = new EnvelopeContext(EnvelopePurpose.PrivateMetadata, snapshot.Header.VaultKeyId,
                VaultEnvelopeBinding.Version, snapshot.Header.VaultId, snapshot.Header.VaultId);
            privateEnvelope = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(plaintext, vaultKey.Span, context));
            return metadata with
            {
                Generation = checked(metadata.Generation + 1),
                FidoEnvelopes = [], DeviceEnvelope = null, RecoveryEnvelope = null, FidoFactors = [],
                TotpEnvelope = null, TotpSettings = null,
                PrivateEnvelope = new VaultKeyEnvelope(Guid.NewGuid(), VaultKeyEnvelopeKind.Private, snapshot.Header.VaultId, privateEnvelope)
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (privateEnvelope is not null) CryptographicOperations.ZeroMemory(privateEnvelope);
        }
    }

    private async Task EnsureLocalOnlyAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
    {
        var privateData = await _privateMetadata.ReadAsync(header, vaultKey, cancellationToken).ConfigureAwait(false);
        if (privateData.DesktopSyncCredential is not null)
            throw new VaultFormatException("O kit de recuperação só pode ser preparado num cofre comprovadamente local.");
    }

    private bool ConfirmationMatches(RecoveryKitPreparation preparation, ReadOnlyMemory<char> confirmation,
        ReadOnlySpan<byte> expectedVaultKey)
    {
        var parsed = new byte[CryptoSizes.KeySize];
        try
        {
            if (!RecoveryKitKeyCodec.TryParse(confirmation.Span, parsed)
                || !CryptographicOperations.FixedTimeEquals(parsed, preparation.Key)) return false;
            using var unwrapped = _kitCryptography.Unwrap(preparation.Replacement.Header,
                preparation.Replacement.Kit, parsed);
            return CryptographicOperations.FixedTimeEquals(unwrapped.Span, expectedVaultKey);
        }
        catch (VaultAuthenticationException) { return false; }
        finally { CryptographicOperations.ZeroMemory(parsed); }
    }

    private VaultHeader RewrapHeader(VaultHeader header, uint schema, ReadOnlySpan<byte> masterKey, ReadOnlySpan<byte> vaultKey)
    {
        var replacement = header with { SchemaVersion = schema, WrappedVaultKey = header.WrappedVaultKey.ToArray() };
        var aad = VaultHeaderContextCodec.Create(replacement);
        byte[]? wrapped = null;
        try
        {
            wrapped = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(vaultKey, masterKey, WrappedKeyContext(replacement), aad));
            return replacement with { WrappedVaultKey = wrapped.ToArray() };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(aad);
            if (wrapped is not null) CryptographicOperations.ZeroMemory(wrapped);
        }
    }

    private async Task<byte[]> DeriveKeyAsync(ReadOnlyMemory<byte> password, byte[] salt,
        KdfParameters parameters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await Task.Run(() => _keyDerivation.DeriveKey(password.Span, salt, parameters, CryptoSizes.KeySize), CancellationToken.None)
            .ConfigureAwait(false);
        if (!cancellationToken.IsCancellationRequested) return result;
        CryptographicOperations.ZeroMemory(result);
        throw new OperationCanceledException(cancellationToken);
    }

    private static EnvelopeContext WrappedKeyContext(VaultHeader header) =>
        new(EnvelopePurpose.WrappedVaultKey, header.VaultKeyId, VaultEnvelopeBinding.Version, header.VaultId, header.VaultId);

    private static void ValidateSchemaAndKit(RecoveryKitState state)
    {
        VaultHeaderContextCodec.ValidateHeaderFields(state.Header);
        if (state.Header.SchemaVersion is not (1 or 2 or VaultHeaderContextCodec.RecoveryKitSchemaVersion)
            || (state.Header.SchemaVersion == VaultHeaderContextCodec.RecoveryKitSchemaVersion) != (state.Kit is not null)
            || (state.Kit is not null && (state.Kit.VaultId != state.Header.VaultId || state.Kit.VaultKeyId != state.Header.VaultKeyId)))
            throw new VaultFormatException("O estado do kit não corresponde ao esquema do cofre.");
    }

    private static bool HeadersEqual(VaultHeader left, VaultHeader right) => left.FormatVersion == right.FormatVersion
        && left.SchemaVersion == right.SchemaVersion && left.VaultId == right.VaultId && left.VaultKeyId == right.VaultKeyId
        && left.KdfAlgorithm == right.KdfAlgorithm && left.KdfParameters == right.KdfParameters
        && left.Salt.AsSpan().SequenceEqual(right.Salt) && left.WrappedVaultKey.AsSpan().SequenceEqual(right.WrappedVaultKey);
}
