// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

public interface IAccountProfileNameStore
{
    /// <summary>O nome guardado da conta (o texto bruto, que numa conta antiga pode ser o email), ou <c>null</c> se a conta não existir.</summary>
    Task<string?> ReadAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Atualiza só o nome de apresentação de uma conta ativa. <c>false</c> se a conta não existir ou não estiver ativa.</summary>
    Task<bool> UpdateAsync(Guid accountId, string displayName, CancellationToken cancellationToken);
}

/// <param name="DisplayName">O nome real, ou <c>null</c> se a conta ainda não tiver nome (regra de leitura, R-17).</param>
/// <param name="NameRequired">Verdadeiro quando o perfil deve pedir o nome (aviso não bloqueante; o convite de família exige-o).</param>
public sealed record AccountProfileName(string? DisplayName, bool NameRequired);

public enum AccountProfileNameOutcome { Saved, InvalidName, NotFound }

/// <summary>Perfil da conta: ler e completar Nome e Apelido. Nunca altera contas por si só (sem migração de dados).</summary>
public sealed class AccountProfileNameService(IAccountProfileNameStore store)
{
    public async Task<AccountProfileName?> ReadAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        var stored = await store.ReadAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (stored is null) return null;
        var missing = AccountDisplayName.IsMissing(stored);
        return new(missing ? null : stored.Trim(), missing);
    }

    public async Task<AccountProfileNameOutcome> SaveAsync(Guid accountId, string? firstName, string? lastName, CancellationToken cancellationToken)
    {
        if (!AccountDisplayName.TryCompose(firstName, lastName, out var displayName)) return AccountProfileNameOutcome.InvalidName;
        if (accountId == Guid.Empty) return AccountProfileNameOutcome.NotFound;
        return await store.UpdateAsync(accountId, displayName!, cancellationToken).ConfigureAwait(false)
            ? AccountProfileNameOutcome.Saved : AccountProfileNameOutcome.NotFound;
    }
}
