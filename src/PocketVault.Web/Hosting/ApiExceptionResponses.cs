// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Hosting;

/// <summary>
/// Falhas inesperadas nas rotas <c>/api</c> e <c>/connect</c> respondem em JSON (ProblemDetails), nunca com a página HTML
/// <c>/Error</c>. O tratador por reexecução (<c>ExceptionHandlingPath</c>) repete o pedido original no caminho de erro: um
/// PUT ou POST que falhava chegava a uma página só GET e saía como 405 com HTML, escondendo um erro de servidor de qualquer
/// monitorização por código. A resposta não inclui texto de exceção, só o código, um título fixo e o identificador do pedido.
/// </summary>
internal static class ApiExceptionResponses
{
    /// <summary>Tempo sugerido (segundos) para repetir um pedido recusado por indisponibilidade transitória da base.</summary>
    internal const int TransientRetryAfterSeconds = 2;

    internal static bool IsApiRequest(HttpContext context) =>
        context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/connect");

    internal static async Task WriteAsync(HttpContext context)
    {
        var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        var transient = error is not null && IsTransientDatabaseFailure(error);
        var status = transient ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status500InternalServerError;

        context.Response.StatusCode = status;
        if (transient) context.Response.Headers.RetryAfter = TransientRetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Results.Problem(
            statusCode: status,
            title: transient ? "Serviço temporariamente indisponível." : "Ocorreu um erro inesperado.",
            detail: transient ? "A operação não pôde ser concluída agora. Tenta novamente dentro de instantes." : null,
            extensions: new Dictionary<string, object?> { ["traceId"] = System.Diagnostics.Activity.Current?.Id ?? context.TraceIdentifier })
            .ExecuteAsync(context).ConfigureAwait(false);
    }

    /// <summary>
    /// Falhas repetíveis e sem efeitos parciais: vítima de deadlock (1205), tempo esgotado do comando ou do lock (-2, 1222),
    /// ligação à base cortada ou recusada (<see cref="System.Net.Sockets.SocketException"/>, ou <see cref="IOException"/> com
    /// ela dentro, e os números SQL de transporte -1, 2, 53, 64, 233, 10053, 10054, 10060, mais <c>SqlException.IsTransient</c>)
    /// e o pool de ligações esgotado (<see cref="InvalidOperationException"/> do SqlClient que fala do «pool»). O ensaio de
    /// falha da base de dados (2026-12-16) mostrou que, sem estes casos, um corte da base dava 500 em vez de 503 com
    /// <c>Retry-After</c>. Qualquer outra exceção, incluindo um <see cref="IOException"/> sem socket (disco), é um 500.
    /// </summary>
    internal static bool IsTransientDatabaseFailure(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException or System.Net.Sockets.SocketException) return true;
            if (current is InvalidOperationException && IsSqlClientPoolExhaustion(current)) return true;
            if (current is SqlException sql && (IsTransientSql(sql) || sql.Errors.Cast<SqlError>().Any(item => IsTransientNumber(item.Number))))
                return true;
        }
        return false;
    }

    private static bool IsTransientSql(SqlException sql) => sql.IsTransient || IsTransientNumber(sql.Number);

    private static bool IsTransientNumber(int number) =>
        number is 1205 or 1222 or -2 or -1 or 2 or 53 or 64 or 233 or 10053 or 10054 or 10060;

    private static bool IsSqlClientPoolExhaustion(Exception error) =>
        string.Equals(error.Source, "Microsoft.Data.SqlClient", StringComparison.Ordinal)
        && error.Message.Contains("pool", StringComparison.OrdinalIgnoreCase);
}
