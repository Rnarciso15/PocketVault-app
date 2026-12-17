// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Mail;
using System.Text;

namespace PocketVault.Web.Application.Auth;

public sealed record AccountIdentity(Guid AccountId, string? EmailNormalized, string? PasswordHash, bool HasTotp, bool EmailVerified = false);

/// <param name="Decoy">Resposta sem registo guardado (email já usado): o chamador devolve o mesmo formato sem enumerar contas.</param>
public sealed record PendingAccountRegistration(Guid RegistrationId, Guid AccountId, DateTimeOffset ExpiresUtc, bool Decoy = false);

public interface IAccountIdentityStore
{
    Task<PendingAccountRegistration?> CreateAcademicPendingRegistrationAsync(string emailNormalized, string passwordHash,
        DateTimeOffset now, DateTimeOffset expiresUtc,
        CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);

    /// <summary>Registo académico com o nome já validado (P-12). Os armazenamentos que não guardam o nome ignoram-no.</summary>
    Task<PendingAccountRegistration?> CreateAcademicPendingRegistrationAsync(string emailNormalized, string passwordHash,
        DateTimeOffset now, DateTimeOffset expiresUtc,
        string? displayName, CancellationToken cancellationToken) =>
        CreateAcademicPendingRegistrationAsync(emailNormalized, passwordHash, now, expiresUtc, cancellationToken);

    Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized,
        string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, string? displayName, CancellationToken cancellationToken) =>
        CreatePendingRegistrationAsync(initialVaultId, emailNormalized, passwordHash, now, expiresUtc, cancellationToken);

    Task<PendingAccountRegistration?> CreateInvitedPendingRegistrationAsync(byte[] inviteCodeHash, string emailNormalized,
        string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, string? displayName, CancellationToken cancellationToken) =>
        CreateInvitedPendingRegistrationAsync(inviteCodeHash, emailNormalized, passwordHash, now, expiresUtc, cancellationToken);

    Task<bool> CanClaimInitialOwnerAsync(Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized,
        string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken);

    /// <summary>Registo por convite (ADR-0078): valida o convite sem o consumir. Devolve <c>null</c> igual para qualquer recusa (convite inválido, teto de contas, email já registado).</summary>
    Task<PendingAccountRegistration?> CreateInvitedPendingRegistrationAsync(byte[] inviteCodeHash, string emailNormalized,
        string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) =>
        Task.FromResult<PendingAccountRegistration?>(null);

    Task<PendingAccountRegistration?> FindPendingRegistrationAsync(Guid registrationId, DateTimeOffset now,
        CancellationToken cancellationToken);

    Task<Guid?> CompletePendingRegistrationAsync(Guid registrationId, Guid enrollmentId, long acceptedStep,
        Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<AccountIdentity?> FindByEmailAsync(string emailNormalized, CancellationToken cancellationToken);

    Task<AccountIdentity?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken);

    Task<bool> HasCurrentEmailProofAsync(Guid accountId, CancellationToken cancellationToken);

    Task<bool> UpgradeLegacyAccountAsync(Guid accountId, Guid initialVaultId, string emailNormalized,
        string passwordHash, CancellationToken cancellationToken);

    Task<Guid?> CreateLoginChallengeAsync(Guid accountId, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken);

    Task<Guid?> CreatePasswordLoginChallengeAsync(Guid accountId, string expectedPasswordHash, DateTimeOffset now,
        DateTimeOffset expiresUtc, CancellationToken cancellationToken);

    Task<(string Token, AuthSession Session)?> CompleteLoginChallengeAsync(Guid challengeId, DateTimeOffset now,
        CancellationToken cancellationToken);

    Task<(string Token, AuthSession Session)?> CompleteRecoveryLoginChallengeAsync(Guid challengeId, byte[] recoveryCodeHash,
        DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<(string Token, AuthSession Session)?>(null);

    Task<Guid?> FindLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<Guid?> ConsumeLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken);
}

public interface IAccountPasskeyStore
{
    Task<bool> AddPasskeyForSessionAsync(AccountIdentity user, Microsoft.AspNetCore.Identity.UserPasskeyInfo passkey,
        string sessionToken, CancellationToken cancellationToken);

    Task<(string Token, AuthSession Session)?> UpdatePasskeyAndCreateSessionAsync(AccountIdentity user,
        Microsoft.AspNetCore.Identity.UserPasskeyInfo passkey, Guid challengeId, CancellationToken cancellationToken);
}

public interface IAccountRecoveryCodeStore
{
    Task ReplaceRecoveryCodeHashesAsync(Guid accountId, IReadOnlyList<byte[]> hashes, CancellationToken cancellationToken);
    Task<bool> ConsumeRecoveryCodeAsync(Guid accountId, string code, CancellationToken cancellationToken);

    /// <summary>
    /// Repõe um código consumido há instantes (<paramref name="consumedNotBefore"/>) quando a operação que o exigiu falhou por
    /// causa do fornecedor e nada foi alterado. Nunca repõe códigos gastos antes dessa janela. Por omissão não repõe.
    /// </summary>
    Task<bool> RestoreRecentlyConsumedRecoveryCodeAsync(Guid accountId, string code, DateTimeOffset consumedNotBefore,
        CancellationToken cancellationToken) => Task.FromResult(false);
}

public sealed record AccountEmailToken(Guid AccountId, string Purpose, string? TargetEmail, string Email);

public interface IAccountEmailStore
{
    Task<bool> CreateTokenAsync(Guid accountId, string purpose, string? targetEmail, byte[] tokenHash,
        DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken,
        PocketVault.Web.Application.Email.TransactionalEmail message,
        PocketVault.Web.Application.Email.TransactionalEmail? notice = null, string? expectedEmail = null,
        string? expectedPasswordHash = null, byte[]? recoveryCodeHash = null);
    Task<AccountEmailToken?> FindEmailTokenAsync(byte[] tokenHash, string purpose, DateTimeOffset now, CancellationToken cancellationToken);
    Task<bool> ApplyEmailTokenAsync(byte[] tokenHash, string purpose, string? expectedHash, string? newHash,
        DateTimeOffset now, CancellationToken cancellationToken,
        PocketVault.Web.Application.Email.TransactionalEmail? notice = null);
    Task<bool> ChangePasswordAsync(Guid accountId, string? expectedHash, string newHash, DateTimeOffset now,
        CancellationToken cancellationToken, PocketVault.Web.Application.Email.TransactionalEmail? notice = null);
}

public static class AccountEmail
{
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var candidate = value.Trim().Normalize(NormalizationForm.FormC);
        if (candidate.Length is < 3 or > 320 || candidate.Any(char.IsWhiteSpace)) return null;

        try
        {
            var parsed = new MailAddress(candidate);
            if (!string.IsNullOrEmpty(parsed.DisplayName)
                || !string.Equals(parsed.Address, candidate, StringComparison.OrdinalIgnoreCase)
                || parsed.User.Length is < 1 or > 64
                || parsed.Host.Length is < 1 or > 255)
                return null;
        }
        catch (FormatException)
        {
            return null;
        }

        return candidate.ToUpperInvariant();
    }
}
