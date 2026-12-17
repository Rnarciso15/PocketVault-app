// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.Auth.Onboarding;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed partial class SqlServerAuthStore
{
    public Task<PendingAccountRegistration?> CreateAcademicPendingRegistrationAsync(string emailNormalized, string passwordHash,
        DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) =>
        CreateAcademicPendingRegistrationAsync(emailNormalized, passwordHash, now, expiresUtc, null, cancellationToken);

    public async Task<PendingAccountRegistration?> CreateAcademicPendingRegistrationAsync(string emailNormalized, string passwordHash,
        DateTimeOffset now, DateTimeOffset expiresUtc, string? displayName, CancellationToken cancellationToken)
    {
        if (displayName is not null && !AccountDisplayName.IsValid(displayName)) return null;
        if (AccountEmail.Normalize(emailNormalized) != emailNormalized
            || string.IsNullOrWhiteSpace(passwordHash) || passwordHash.Length > 2048 || expiresUtc <= now) return null;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = await SqlServerBetaAccessStore.ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
            // Registos por provar não ocupam vaga (qualquer origem os podia encher): o teto aplica-se aqui só às contas ativas
            // e volta a verificar-se ao confirmar o segundo fator.
            if (settings.EmergencyStop
                || await db.Accounts.CountedAgainstCeiling().CountAsync(cancellationToken).ConfigureAwait(false) >= settings.MaxActiveAccounts
                || await UnverifiedCeilingReachedAsync(db, cancellationToken).ConfigureAwait(false)) return null;
            if (await db.Accounts.AnyAsync(x => x.EmailNormalized == emailNormalized, cancellationToken).ConfigureAwait(false)
                || await db.Registrations.AnyAsync(x => x.EmailNormalized == emailNormalized && x.ConsumedUtc == null && x.ExpiresUtc > now, cancellationToken).ConfigureAwait(false))
                return new(NewRandomGuid(), NewRandomGuid(), expiresUtc, Decoy: true);
            await db.Enrollments.Where(x => db.Registrations.Any(p => p.RegistrationId == x.RegistrationId && p.ExpiresUtc <= now && p.ConsumedUtc == null))
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Registrations.Where(x => x.ExpiresUtc <= now && x.ConsumedUtc == null).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            var registrationId = NewRandomGuid(); var accountId = NewRandomGuid();
            db.Registrations.Add(new PendingRegistrationRow { RegistrationId = registrationId, AccountId = accountId,
                EmailNormalized = emailNormalized, PasswordHash = passwordHash, CreatedUtc = now, ExpiresUtc = expiresUtc, AcademicPlan = 0, DisplayName = displayName });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new(registrationId, accountId, expiresUtc);
        }
        catch (Exception error) when (IsDuplicate(error) || IsDeadlock(error)) { return null; }
    }

    private async Task<Guid?> CompleteAcademicRegistrationAsync(Guid registrationId, Guid enrollmentId, long acceptedStep,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        byte[]? protectedSecret = null;
        try
        {
            var settings = await SqlServerBetaAccessStore.ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
            if (settings.EmergencyStop || await db.Accounts.CountedAgainstCeiling().CountAsync(cancellationToken).ConfigureAwait(false) >= settings.MaxActiveAccounts
                || await UnverifiedCeilingReachedAsync(db, cancellationToken).ConfigureAwait(false)) return null;
            var available = db.Registrations.Where(x => x.RegistrationId == registrationId && x.AcademicPlan != null && x.ConsumedUtc == null && x.ExpiresUtc > now);
            if (await available.ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;
            var pending = await available.SingleAsync(cancellationToken).ConfigureAwait(false);
            if (await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId && x.RegistrationId == registrationId
                    && x.AccountId == null && x.ConsumedUtc == null && x.ExpiresUtc > now)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
            protectedSecret = await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId).Select(x => x.SecretProtected)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            var accountId = pending.AccountId; var vaultId = NewRandomGuid();
            db.Accounts.Add(new AccountRow { AccountId = accountId, CreatedUtc = now, DisplayName = pending.DisplayName ?? pending.EmailNormalized[..Math.Min(128, pending.EmailNormalized.Length)],
                Status = AccountStatus.Active, EmailNormalized = pending.EmailNormalized, PasswordHash = pending.PasswordHash });
            db.Vaults.Add(new VaultRootRow { VaultId = vaultId });
            db.Memberships.Add(new VaultMembershipRow { AccountId = accountId, VaultId = vaultId, Role = VaultRole.Owner });
            db.TotpCredentials.Add(new TotpCredentialRow { AccountId = accountId, SecretProtected = protectedSecret, ConfirmedUtc = now, LastStep = acceptedStep });
            db.AcademicOnboardings.Add(new AcademicOnboardingRow { AccountId = accountId, Plan = 0, MfaConfirmed = true });
            if (await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false) != 5) return null;
            db.ChangeTracker.Clear();
            if (await db.Registrations.Where(x => x.RegistrationId == registrationId && x.ConsumedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return accountId;
        }
        catch (Exception error) when (IsDuplicate(error) || IsDeadlock(error)) { return null; }
        finally { if (protectedSecret is not null) CryptographicOperations.ZeroMemory(protectedSecret); }
    }
}
