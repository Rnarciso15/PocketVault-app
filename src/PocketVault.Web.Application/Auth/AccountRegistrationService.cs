// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Identity;
using PocketVault.Web.Application.Beta;

namespace PocketVault.Web.Application.Auth;

public sealed record AccountRegistrationStart(Guid RegistrationId, DateTimeOffset ExpiresUtc, TotpEnrollmentStart Totp);

/// <summary>Coordena a inscrição inicial sem criar uma conta utilizável antes do MFA.</summary>
public sealed class AccountRegistrationService(
    IAccountIdentityStore accounts,
    IPasswordHasher<AccountIdentity> passwordHasher,
    TotpAccountService totp,
    Guid initialVaultId,
    string? ownerBootstrapCode,
    TimeProvider? time = null,
    string? ownerBootstrapCodeExpiresUtc = null,
    IBetaAccessGate? betaGate = null,
    bool academicPublicRegistrationEnabled = false)
{
    private static readonly TimeSpan RegistrationLifetime = TimeSpan.FromMinutes(10);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<AccountRegistrationStart?> BeginAsync(string? email, string? password, string? bootstrapCode, CancellationToken cancellationToken,
        string? inviteCode = null, bool academic = false, string? displayName = null)
    {
        // Nome e Apelido são obrigatórios em todos os modos de registo (P-12). A recusa vem antes de qualquer hash de password
        // ou acesso a SQL e só depende do pedido: nunca revela se o email existe.
        if (!AccountDisplayName.IsValid(displayName)) return null;
        if (academic)
        {
            var normalized = AccountEmail.Normalize(email);
            if (!academicPublicRegistrationEnabled || normalized is null
                || password is null || password.Length is < 12 or > 256 || !string.IsNullOrEmpty(inviteCode)
                || !string.IsNullOrEmpty(bootstrapCode) || betaGate is null) return null;
            // O hash (caro) só se calcula com o registo aberto: um pedido recusado não custa CPU.
            if (!await betaGate.RegistrationOpenAsync(cancellationToken).ConfigureAwait(false)) return null;
            var academicNow = _time.GetUtcNow();
            var academicHash = passwordHasher.HashPassword(new AccountIdentity(Guid.Empty, normalized, null, false), password);
            var academicPending = await accounts.CreateAcademicPendingRegistrationAsync(normalized, academicHash, academicNow,
                academicNow.Add(RegistrationLifetime), displayName, cancellationToken).ConfigureAwait(false);
            if (academicPending is null) return null;
            // Email já registado: mesma resposta que um registo novo, sem guardar nada (sem enumeração de contas).
            var academicEnrollment = academicPending.Decoy
                ? totp.BeginDecoyRegistrationEnrollment()
                : await totp.BeginRegistrationEnrollmentAsync(academicPending.RegistrationId, cancellationToken).ConfigureAwait(false);
            return new(academicPending.RegistrationId, academicPending.ExpiresUtc, academicEnrollment);
        }
        if (!string.IsNullOrEmpty(inviteCode)) return await BeginInvitedAsync(email, password, inviteCode, displayName, cancellationToken).ConfigureAwait(false);
        var normalizedEmail = AccountEmail.Normalize(email);
        if (normalizedEmail is null || password is null || password.Length is < 12 or > 256
            || !OwnerBootstrapCodeValidator.Matches(ownerBootstrapCode, bootstrapCode, ownerBootstrapCodeExpiresUtc,
                _time.GetUtcNow())) return null;
        var now = _time.GetUtcNow();
        if (!await accounts.CanClaimInitialOwnerAsync(initialVaultId, now, cancellationToken).ConfigureAwait(false)) return null;
        var hash = passwordHasher.HashPassword(new AccountIdentity(Guid.Empty, normalizedEmail, null, false), password);
        var pending = await accounts.CreatePendingRegistrationAsync(initialVaultId, normalizedEmail, hash, now,
            now.Add(RegistrationLifetime), displayName, cancellationToken).ConfigureAwait(false);
        if (pending is null) return null;
        var enrollment = await totp.BeginRegistrationEnrollmentAsync(pending.RegistrationId, cancellationToken).ConfigureAwait(false);
        return new AccountRegistrationStart(pending.RegistrationId, pending.ExpiresUtc, enrollment);
    }

    private async Task<AccountRegistrationStart?> BeginInvitedAsync(string? email, string? password, string inviteCode, string? displayName, CancellationToken cancellationToken)
    {
        var normalizedEmail = AccountEmail.Normalize(email);
        if (normalizedEmail is null || password is null || password.Length is < 12 or > 256) return null;
        // O hash da password calcula-se antes de olhar para o convite: convite inválido e válido custam o mesmo.
        var now = _time.GetUtcNow();
        var hash = passwordHasher.HashPassword(new AccountIdentity(Guid.Empty, normalizedEmail, null, false), password);
        if (!BetaInviteService.IsWellFormedCode(inviteCode)
            || betaGate is not null && !await betaGate.RegistrationOpenAsync(cancellationToken).ConfigureAwait(false)) return null;
        var codeHash = BetaInviteService.HashCode(inviteCode);
        try
        {
            var pending = await accounts.CreateInvitedPendingRegistrationAsync(codeHash, normalizedEmail, hash, now,
                now.Add(RegistrationLifetime), displayName, cancellationToken).ConfigureAwait(false);
            if (pending is null) return null;
            var enrollment = await totp.BeginRegistrationEnrollmentAsync(pending.RegistrationId, cancellationToken).ConfigureAwait(false);
            return new AccountRegistrationStart(pending.RegistrationId, pending.ExpiresUtc, enrollment);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(codeHash); }
    }

    public Task<(string Token, AuthSession Session)?> ConfirmAsync(Guid registrationId, Guid enrollmentId, string? code,
        CancellationToken cancellationToken) =>
        totp.ConfirmPendingRegistrationAsync(registrationId, enrollmentId, code, accounts, initialVaultId, cancellationToken);

    public async Task<bool> UpgradeLegacyAsync(Guid accountId, string? email, string? password, CancellationToken cancellationToken)
    {
        var normalizedEmail = AccountEmail.Normalize(email);
        if (accountId == Guid.Empty || normalizedEmail is null || password is null || password.Length is < 12 or > 256)
            return false;
        var current = await accounts.FindByAccountIdAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (current is null || current.PasswordHash is not null || !current.HasTotp) return false;
        var hash = passwordHasher.HashPassword(new AccountIdentity(accountId, normalizedEmail, null, true), password);
        return await accounts.UpgradeLegacyAccountAsync(accountId, initialVaultId, normalizedEmail, hash, cancellationToken).ConfigureAwait(false);
    }
}
