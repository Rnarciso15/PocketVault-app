// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// TOTP através de uma sessão viva. Controlo da aplicação, não proteção do cofre: ver ADR-0011.
/// </summary>
public sealed class SessionTotpService : IVaultTotpService
{
    private const int SecretBytes = 20;
    private readonly object _verificationSync = new();
    private Guid? _verifiedVault;

    /// <summary>
    /// Esquece a confirmação do segundo fator. A confiança vive só em memória do processo e não expira por tempo
    /// (ADR-0110, substitui a janela de cinco horas da ADR-0011): bloquear com a palavra-passe não a perde; fechar a aplicação,
    /// desativar o TOTP ou a revogação explícita, sim.
    /// </summary>
    public void RevokeVerification()
    {
        lock (_verificationSync) _verifiedVault = null;
    }

    private void RememberVerification(Guid vaultId)
    {
        lock (_verificationSync) _verifiedVault = vaultId;
    }

    public async Task<bool> IsVerificationRequiredAsync(IVaultSession session, CancellationToken cancellationToken = default)
    {
        var header = await _repository.ReadHeaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await _security.IsTotpEnrolledAsync(header.VaultId, cancellationToken).ConfigureAwait(false))
        {
            RevokeVerification();
            return false;
        }
        lock (_verificationSync) return _verifiedVault != header.VaultId;
    }
    private readonly IVaultRepository _repository;
    private readonly VaultSecurityService _security;
    private readonly IClock _clock;

    public SessionTotpService(IVaultRepository repository, VaultSecurityService security, IClock clock)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _security = security ?? throw new ArgumentNullException(nameof(security));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<bool> IsEnrolledAsync(IVaultSession session, CancellationToken cancellationToken = default)
    {
        var header = await _repository.ReadHeaderAsync(cancellationToken).ConfigureAwait(false);
        return await _security.IsTotpEnrolledAsync(header.VaultId, cancellationToken).ConfigureAwait(false);
    }

    public Task<TotpEnrolment> BeginEnrolmentAsync(IVaultSession session, CancellationToken cancellationToken = default)
    {
        var secret = RandomNumberGenerator.GetBytes(SecretBytes);
        var text = Base32.Encode(secret);
        var parameters = TotpParameters.Default;
        // Rótulo e emissor fixos e não secretos: o URI acaba num QR que pode ser fotografado, nada identifica o utilizador.
        var uri = $"otpauth://totp/PocketVault?secret={text}&issuer=PocketVault" +
                  $"&algorithm=SHA1&digits={parameters.Digits}&period={parameters.PeriodSeconds}";
        return Task.FromResult(new TotpEnrolment(secret, text, uri, parameters));
    }

    public async Task<bool> ConfirmEnrolmentAsync(IVaultSession session, TotpEnrolment enrolment, string? code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(enrolment);
        if (!Totp.Verify(enrolment.Secret, code, Now(), enrolment.Parameters)) return false;
        await Access(session).RunWithAccessAsync(async (access, token) =>
        {
            var header = await _repository.ReadHeaderAsync(token).ConfigureAwait(false);
            if (header.VaultId != access.Header.VaultId) throw new VaultFormatException("The active session belongs to a different vault.");
            await _security.EnrolTotpAsync(access, enrolment.Secret, enrolment.Parameters, token).ConfigureAwait(false);
            RememberVerification(header.VaultId);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public Task<bool> VerifyAsync(IVaultSession session, string? code, CancellationToken cancellationToken = default) =>
        Access(session).RunWithAccessAsync(async (access, token) =>
        {
            var header = await _repository.ReadHeaderAsync(token).ConfigureAwait(false);
            // Cleared in a finally: revocation zeroes the session buffer, never a copy of it.
            var vaultKey = access.VaultKey.ToArray();
            (byte[] Secret, TotpParameters Parameters)? stored;
            try { stored = await _security.ReadTotpAsync(header, vaultKey, token).ConfigureAwait(false); }
            finally { CryptographicOperations.ZeroMemory(vaultKey); }
            if (stored is null) return true;   // Sem inscrição não há porta que fechar.
            try
            {
                if (!Totp.Verify(stored.Value.Secret, code, Now(), stored.Value.Parameters)) return false;
                RememberVerification(header.VaultId);
                return true;
            }
            finally { CryptographicOperations.ZeroMemory(stored.Value.Secret); }
        }, cancellationToken);

    public Task DisableAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        Access(session).RunWithAccessAsync(async (access, token) =>
        {
            var header = await _repository.ReadHeaderAsync(token).ConfigureAwait(false);
            if (header.VaultId != access.Header.VaultId) throw new VaultFormatException("The active session belongs to a different vault.");
            await _security.RemoveTotpAsync(access, token).ConfigureAwait(false);
            RevokeVerification();
            return true;
        }, cancellationToken);

    private long Now() => _clock.UtcNow.ToUnixTimeSeconds();

    private static VaultSession Access(IVaultSession session) =>
        session as VaultSession ?? throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
}
