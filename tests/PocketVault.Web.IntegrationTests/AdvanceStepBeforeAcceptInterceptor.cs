// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Simula a corrida «outro escritor avançou o contador TOTP entre a leitura e a aceitação». O lock da transação impede-a
/// noutra ligação, por isso o avanço corre na MESMA ligação e transação, imediatamente antes do UPDATE de aceitação
/// (identificado pelo padrão da coluna do passo atribuída a um parâmetro). Dispara uma só vez.
/// </summary>
internal sealed class AdvanceStepBeforeAcceptInterceptor(string acceptPattern, string advanceSql) : DbCommandInterceptor
{
    private readonly Regex _accept = new(acceptPattern, RegexOptions.CultureInvariant);
    public bool Fired { get; private set; }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (!Fired && _accept.IsMatch(command.CommandText))
        {
            Fired = true;
            await using var advance = command.Connection!.CreateCommand();
            advance.Transaction = command.Transaction;
            advance.CommandText = advanceSql;
            Assert.Equal(1, await advance.ExecuteNonQueryAsync(cancellationToken));
        }
        return await base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}
