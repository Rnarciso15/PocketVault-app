// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Logging;

namespace PocketVault.Web.Application.Auth;

/// <summary>Conta ativa cujo email nunca foi verificado e que passou o prazo; <see cref="PasswordHash"/> é o que o caminho de eliminação exige.</summary>
public sealed record ExpiredUnverifiedAccount(Guid AccountId, string PasswordHash);

public interface IUnverifiedAccountStore
{
    /// <summary>
    /// Contas de registo público ou por convite, ativas, com o email por verificar, criadas até <paramref name="createdBefore"/>,
    /// sem pagamento confirmado nem sessão de checkout. Nunca devolve a conta do proprietário nem contas herdadas sem credenciais.
    /// </summary>
    Task<IReadOnlyList<ExpiredUnverifiedAccount>> FindExpiredAsync(DateTimeOffset createdBefore, int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Apaga ao fim de 7 dias as contas cujo email nunca foi verificado (ADR-0091 adenda (iii)), pelo mesmo caminho atómico da
/// eliminação de conta (ADR-0080).
/// </summary>
public sealed class UnverifiedAccountCleanupService(
    IUnverifiedAccountStore candidates,
    IAccountDeletionStore deletion,
    TimeProvider? time = null,
    ILogger<UnverifiedAccountCleanupService>? logger = null)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    public const int BatchSize = 50;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <returns>O número de contas eliminadas nesta ronda.</returns>
    public async Task<int> CleanAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var expired = await candidates.FindExpiredAsync(now - Lifetime, BatchSize, cancellationToken).ConfigureAwait(false);
        var deleted = 0;
        var skipped = 0;
        foreach (var account in expired)
        {
            try
            {
                var outcome = await deletion.DeleteAsync(account.AccountId, account.PasswordHash, null, now, cancellationToken).ConfigureAwait(false);
                if (outcome == AccountDeletionStoreOutcome.Deleted) deleted++; else skipped++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                // Falha transitória (lock, deadlock, faturação indisponível): a conta fica para a ronda seguinte.
                // Regista-se só o tipo da exceção: nunca a mensagem, o identificador da conta nem outros dados.
                logger?.LogWarning(new EventId(4553, "UnverifiedAccountCleanupFailure"),
                    "Falha ao limpar uma conta por verificar; fica para a próxima ronda. Tipo={ExceptionType}", exception.GetType().Name);
                skipped++;
            }
        }
        if (logger is not null && (deleted > 0 || skipped > 0))
            logger.LogInformation(new EventId(4552, "UnverifiedAccountCleanup"),
                "Limpeza de contas por verificar: {Deleted} eliminadas, {Skipped} ignoradas.", deleted, skipped);
        return deleted;
    }
}
