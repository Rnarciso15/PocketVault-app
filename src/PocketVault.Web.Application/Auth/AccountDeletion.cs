// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Application.Auth;

public enum AccountDeletionStoreOutcome { Deleted, AlreadyDeleted, Rejected }

public enum AccountDeletionResult { Deleted, Rejected, Locked, Unavailable }

/// <summary>Eliminação atómica da conta e dos seus dados (ADR-0080); a conta fica como tombstone sem dados pessoais.</summary>
public interface IAccountDeletionStore
{
    Task<AccountDeletionStoreOutcome> DeleteAsync(Guid accountId, string expectedPasswordHash, TransactionalEmail? confirmation,
        DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Conclui as eliminações aceites mas interrompidas a meio (I7): a conta já está desativada e sem credenciais, falta apagar o
    /// resto do cofre em lotes e escrever o tombstone. Por omissão não há nada para retomar.
    /// </summary>
    /// <returns>O número de contas concluídas.</returns>
    Task<int> ResumeInterruptedAsync(DateTimeOffset now, int maximumAccounts, CancellationToken cancellationToken) => Task.FromResult(0);
}

public sealed record AccountDeletionRequest(string? CurrentPassword, string? TotpCode, string? RecoveryCode, string? Confirmation);

public sealed class AccountDeletionService(
    IAccountIdentityStore identities,
    IPasswordHasher<AccountIdentity> passwordHasher,
    TotpAccountService totp,
    AccountRecoveryCodeService recoveryCodes,
    IAccountDeletionStore store,
    TimeProvider? time = null,
    ILogger<AccountDeletionService>? logger = null)
{
    public const string ConfirmationPhrase = "ELIMINAR A MINHA CONTA";
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<AccountDeletionResult> DeleteAsync(Guid accountId, AccountDeletionRequest request, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || request is null || !PhraseMatches(request.Confirmation)) return AccountDeletionResult.Rejected;
        var hasTotp = !string.IsNullOrWhiteSpace(request.TotpCode);
        var hasRecovery = !string.IsNullOrWhiteSpace(request.RecoveryCode);
        if (hasTotp == hasRecovery) return AccountDeletionResult.Rejected;

        var identity = await identities.FindByAccountIdAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (identity?.PasswordHash is null || identity.EmailNormalized is null
            || string.IsNullOrEmpty(request.CurrentPassword) || request.CurrentPassword.Length > 256
            || passwordHasher.VerifyHashedPassword(identity, identity.PasswordHash, request.CurrentPassword)
                is not (PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded))
            return AccountDeletionResult.Rejected;

        var consumedAt = _time.GetUtcNow();
        if (hasTotp)
        {
            var proof = await totp.AuthenticateAccountAsync(accountId, request.TotpCode, cancellationToken).ConfigureAwait(false);
            if (proof.Outcome == TotpSignInOutcome.Locked) return AccountDeletionResult.Locked;
            if (proof.Outcome != TotpSignInOutcome.Signed || proof.AccountId != accountId) return AccountDeletionResult.Rejected;
        }
        else if (!await recoveryCodes.ConsumeAsync(accountId, request.RecoveryCode, cancellationToken).ConfigureAwait(false))
            return AccountDeletionResult.Rejected;

        var template = PocketVaultEmailCopy.Render(AccountEmailKind.Deleted, EmailLanguages.Fallback);
        var confirmation = new TransactionalEmail(identity.EmailNormalized, template.Subject, template.TextBody, template.HtmlBody, template.IncludeBrandLogo);
        AccountDeletionStoreOutcome outcome;
        try
        {
            outcome = await store.DeleteAsync(accountId, identity.PasswordHash, confirmation, _time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // O armazenamento abortou a transação; a prova consumida não pode impedir uma nova tentativa de eliminação.
            if (hasRecovery) await RestoreRecoveryCodeAsync(accountId, request.RecoveryCode, consumedAt).ConfigureAwait(false);
            throw;
        }

        if (outcome == AccountDeletionStoreOutcome.Rejected && hasRecovery)
            await RestoreRecoveryCodeAsync(accountId, request.RecoveryCode, consumedAt).ConfigureAwait(false);
        switch (outcome)
        {
            case AccountDeletionStoreOutcome.Deleted:
                if (logger is not null) AuthEvents.AccountDeleted(logger);
                return AccountDeletionResult.Deleted;
            case AccountDeletionStoreOutcome.AlreadyDeleted:
                return AccountDeletionResult.Deleted;
            default:
                return AccountDeletionResult.Rejected;
        }
    }

    private async Task RestoreRecoveryCodeAsync(Guid accountId, string? code, DateTimeOffset consumedAt)
    {
        var restored = false;
        // A janela conta a partir do instante do consumo (com 1 s de folga de relógio), não do da reposição: um fornecedor lento
        // não pode fazer expirar a janela e deixar o código gasto.
        try { restored = await recoveryCodes.RestoreRecentlyConsumedAsync(accountId, code, consumedAt.AddSeconds(-1), CancellationToken.None).ConfigureAwait(false); }
        catch (Exception) { /* A reposição é best-effort; o resultado fica no registo. */ }
        // Sem o código nem dados da conta: só o resultado.
        logger?.LogWarning(new EventId(4536, "AccountDeletionRecoveryCodeRestore"),
            "A eliminação de conta falhou; código de recuperação reposto: {Restored}.", restored);
    }

    private static bool PhraseMatches(string? value) =>
        value is { Length: <= 64 } && string.Equals(value.Trim(), ConfirmationPhrase, StringComparison.OrdinalIgnoreCase);
}
