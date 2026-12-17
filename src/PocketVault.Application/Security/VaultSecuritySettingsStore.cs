// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;

namespace PocketVault.Application.Security;

/// <summary>
/// Guarda as definições de bloqueio dentro do cofre, cifradas com a chave do cofre.
/// </summary>
/// <remarks>
/// Antes viviam num `config/security.json` legível; o ADR-0014 move-as para o blob privado.
/// Com o cofre bloqueado devolve os valores por omissão (o bloqueio automático só importa com o cofre aberto).
/// </remarks>
public sealed class VaultSecuritySettingsStore : ISecuritySettingsStore
{
    private readonly IVaultRepository _repository;
    private readonly VaultSecurityService _security;
    private readonly Func<IVaultSession?> _session;
    private readonly ILegacySecuritySettingsFile _legacy;

    public VaultSecuritySettingsStore(IVaultRepository repository, VaultSecurityService security, Func<IVaultSession?> session, ILegacySecuritySettingsFile legacy)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _security = security ?? throw new ArgumentNullException(nameof(security));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _legacy = legacy ?? throw new ArgumentNullException(nameof(legacy));
    }

    public async Task<AutoLockSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        var session = Live();
        if (session is null) return new AutoLockSettings();
        return await session.RunWithAccessAsync(async (access, token) =>
        {
            var header = await _repository.ReadHeaderAsync(token).ConfigureAwait(false);
            var stored = (await ReadPrivateAsync(access, header, token).ConfigureAwait(false)).AutoLock;
            if (stored is not null) return Valid(stored);

            // Migração: o ficheiro antigo entra no cofre uma vez e é apagado do disco.
            var legacy = ReadLegacy();
            if (legacy is null) return new AutoLockSettings();
            await SaveInternalAsync(access, header, legacy, token).ConfigureAwait(false);
            DeleteLegacy();
            return legacy;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(AutoLockSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var session = Live() ?? throw new VaultLockedException();
        await session.RunWithAccessAsync(async (access, token) =>
        {
            var header = await _repository.ReadHeaderAsync(token).ConfigureAwait(false);
            await SaveInternalAsync(access, header, settings, token).ConfigureAwait(false);
            DeleteLegacy();
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveInternalAsync(VaultAccess access, VaultHeader header, AutoLockSettings settings, CancellationToken cancellationToken)
    {
        var key = CopyVaultKey(access);
        VaultPrivateMetadata existing;
        try
        {
            existing = await _security.ReadPrivateAsync(header, key, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(key); }

        await _security.WritePrivateAsync(access, existing with { AutoLock = settings }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<VaultPrivateMetadata> ReadPrivateAsync(VaultAccess access, VaultHeader header, CancellationToken cancellationToken)
    {
        var key = CopyVaultKey(access);
        try { return await _security.ReadPrivateAsync(header, key, cancellationToken).ConfigureAwait(false); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>
    /// The one place this class is allowed to copy the vault key.
    /// </summary>
    /// <remarks>
    /// A cópia só existe durante a leitura assíncrona e é apagada antes de qualquer escrita.
    /// As escritas recebem <see cref="VaultAccess"/> para verificar a revogação na fronteira
    /// de persistência, conforme ADR-0016.
    /// </remarks>
    private static byte[] CopyVaultKey(VaultAccess access) => access.VaultKey.ToArray();

    private AutoLockSettings? ReadLegacy()
    {
        var settings = _legacy.Read();
        return settings is null ? null : Valid(settings);
    }

    private void DeleteLegacy() => _legacy.Delete();

    private static AutoLockSettings Valid(AutoLockSettings settings)
    {
        try { settings.Validate(); return settings; }
        catch (ArgumentOutOfRangeException) { return new AutoLockSettings(); }
    }

    private VaultSession? Live()
    {
        var session = _session();
        return session is VaultSession live && live.IsUnlocked ? live : null;
    }
}
