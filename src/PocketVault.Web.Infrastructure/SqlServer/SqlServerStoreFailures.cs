// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.ExceptionServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Métricas das falhas SQL repetíveis (sem identificadores de conta, cofre ou registo).</summary>
internal static class SqlServerTelemetry
{
    internal const string MeterName = "PocketVault.Web.Sql";
    private static readonly System.Diagnostics.Metrics.Meter Meter = new(MeterName);

    /// <summary>
    /// Uma transação de escrita foi escolhida como vítima de deadlock (1205) e repetida. Cada repetição é um deadlock real
    /// que o utilizador não viu: o contador torna-os mensuráveis e testáveis sem depender do error log da instância.
    /// </summary>
    internal static readonly System.Diagnostics.Metrics.Counter<long> DeadlockRetries =
        Meter.CreateCounter<long>("pocketvault.sql.deadlock_retries");
}

internal static class SqlServerStoreFailures
{
    /// <summary>
    /// Qualquer falha da base de dados (<see cref="SqlException"/> ou <see cref="TimeoutException"/>, mesmo embrulhada pelo EF),
    /// incluindo violações de chave/FK/CHECK. Usado onde o store <b>mascara</b> deliberadamente o erro atrás de uma exceção de
    /// domínio sanitizada (administração, faturação, feedback): duplicados e falhas de auditoria não podem vazar detalhes nem
    /// quebrar o pedido. Para a classificação estrita de indisponibilidade use <see cref="IsUnavailable"/>.
    /// </summary>
    internal static bool IsDatabaseFailure(Exception error)
    {
        while (error is DbUpdateException or InvalidOperationException)
        {
            if (error.InnerException is not { } inner) return false;
            error = inner;
        }
        return error is SqlException or TimeoutException;
    }

    internal static bool IsUnavailable(Exception error)
    {
        // A estratégia EF pode envolver DbUpdateException noutro InvalidOperationException.
        while (error is DbUpdateException or InvalidOperationException)
        {
            if (error.InnerException is not { } inner) return false;
            error = inner;
        }
        return error is TimeoutException || error is SqlException sql && IsUnavailableSql(sql);
    }

    // Só falhas de ligação, tempo esgotado, deadlock/lock e recursos do servidor são «indisponibilidade» (503 sanitizado).
    // Violações de chave/FK/CHECK, truncagem, conversão, sintaxe e objetos inexistentes são erros de dados ou de programação:
    // não se escondem atrás de um 503 que faria o cliente repetir para sempre.
    private static readonly HashSet<int> UnavailableSqlNumbers =
    [
        -2, 1222,                                                    // timeout do comando / do lock
        -1, 2, 53, 64, 121, 233, 258, 1231, 10053, 10054, 10060, 10061, 11001, // ligação e rede
        1204, 1205,                                                  // recurso de locks / vítima de deadlock
        904, 921, 926, 927, 983, 4060, 4063, 18401, 18456,           // base de dados inacessível ou em arranque; login recusado
        701, 802, 1105, 8645, 8651, 9002,                            // memória, buffer pool, espaço, log cheio
        10928, 10929, 40143, 40197, 40501, 40613, 49918, 49919, 49920 // limites e falhas transitórias na nuvem
    ];

    private static bool IsUnavailableSql(SqlException error) =>
        error.Class >= 20 || error.Errors.Cast<SqlError>().Any(x => UnavailableSqlNumbers.Contains(x.Number))
        || UnavailableSqlNumbers.Contains(error.Number);

    /// <summary>Vítima de deadlock (1205), mesmo embrulhada pelo EF: o servidor já desfez a transação.</summary>
    internal static bool IsDeadlock(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
            if (current is SqlException { Number: 1205 }) return true;
        return false;
    }

    /// <summary>
    /// Repete a operação (que abre a sua própria transação) quando é escolhida como vítima de deadlock. Só o 1205 garante
    /// rollback pelo servidor; qualquer outra falha propaga-se. Backoff curto e limite de repetições.
    /// </summary>
    internal static async Task<T> RetryOnDeadlockAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken,
        int maximumRetries = 3)
    {
        for (var retry = 0; ; retry++)
        {
            try { return await operation().ConfigureAwait(false); }
            catch (Exception error) when (IsDeadlock(error) && retry < maximumRetries)
            {
                SqlServerTelemetry.DeadlockRetries.Add(1);
                await Task.Delay(TimeSpan.FromMilliseconds(25 * (1 << retry)), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Uma leitura (não um comando de escrita) cancelada enquanto espera por um lock chega do SqlClient como SqlException
    /// «Operation cancelled by user»; os adaptadores prometem <see cref="OperationCanceledException"/> ao chamador cancelado.
    /// </summary>
    internal static async Task<T> PreservingCancellationAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        try { return await operation().ConfigureAwait(false); }
        catch (Exception error) when (cancellationToken.IsCancellationRequested && error is not OperationCanceledException && IsUnavailable(error))
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    /// <summary>
    /// Guarda as alterações e deixa a falha do servidor chegar ao chamador como <see cref="SqlException"/> (que o EF embrulha em
    /// <see cref="DbUpdateException"/>), mantendo o tipo, o número e a stack.
    /// <para>
    /// Uso restrito aos stores cujo contrato público é a <see cref="SqlException"/> crua (registos cifrados e reservas de quota).
    /// Nos restantes não é necessário: <see cref="IsUnavailable"/> e <see cref="IsDeadlock"/> desembrulham a <see cref="DbUpdateException"/>,
    /// e onde o código lê o número nela (chave duplicada ou FK) desembrulhar quebraria o <c>catch</c>.
    /// </para>
    /// </summary>
    internal static async Task SaveChangesAsync(DbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException sql)
        {
            ExceptionDispatchInfo.Capture(sql).Throw();
            throw; // inalcançável
        }
    }
}
