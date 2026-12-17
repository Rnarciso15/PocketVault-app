// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Ajustes de ligação que o produto aplica sem exigir alterações à configuração do alojamento.</summary>
public static partial class SqlServerConnectionStrings
{
    /// <summary>
    /// Por omissão o SqlClient bloqueia o pool durante 5 a 60 s (espera exponencial) depois de uma falha de ligação a um SQL
    /// Server que não é Azure: com a base de volta, todos os pedidos continuavam a falhar de imediato. O ensaio de falha da base
    /// de dados de 2026-12-16 (corte de 30 s com 10 000 utilizadores) mediu a recuperação em ≈ 70 s com o bloqueio e em ≈ 18 s
    /// com <c>PoolBlockingPeriod=NeverBlock</c>. Acrescenta-se a opção só se a cadeia não a definir; se o proprietário a
    /// escolher, prevalece. Uma cadeia inválida volta inalterada (o erro continua a surgir onde já surgia).
    /// </summary>
    public static string WithNeverBlockingPool(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString) || ExplicitBlockingPeriod().IsMatch(connectionString)) return connectionString;
        try { return new SqlConnectionStringBuilder(connectionString) { PoolBlockingPeriod = PoolBlockingPeriod.NeverBlock }.ConnectionString; }
        catch (ArgumentException) { return connectionString; }
    }

    [GeneratedRegex(@"pool\s*blocking\s*period", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExplicitBlockingPeriod();
}
