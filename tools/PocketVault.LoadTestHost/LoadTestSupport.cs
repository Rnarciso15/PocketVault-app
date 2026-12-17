// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PocketVault.Core.Licensing;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.LoadTestHost;

/// <summary>Estado partilhado do processo de carga: ligação SQL, contadores de erros do servidor e pedido de paragem.</summary>
public sealed class LoadTestControl(long quotaBytes)
{
    private readonly TaskCompletionSource _shutdown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ConcurrentDictionary<string, int> ServerErrorLogs { get; } = new();
    public long QuotaBytes { get; } = quotaBytes;
    public string ConnectionString { get; set; } = "";
    public string DocumentsPath { get; set; } = "";
    public Task ShutdownRequested => _shutdown.Task;
    public void RequestShutdown() => _shutdown.TrySetResult();
}

/// <summary>Entitlement Pro Cloud ativo e sintético com a quota pedida: só existe neste processo de teste.</summary>
internal sealed class LoadTestEntitlementSource(long quotaBytes) : ICloudEntitlementSource
{
    public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Active,
            new EntitlementState(false, new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1)), quotaBytes)));
    }
}

/// <summary>Conta exceções de nível Error por tipo (nunca guarda mensagens), para a verificação final.</summary>
internal sealed class ErrorCountingLoggerProvider(LoadTestControl control) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new CountingLogger(control);
    public void Dispose() { }

    private sealed class CountingLogger(LoadTestControl control) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        // Só o tipo e, se existir, o número do erro SQL (1205 = deadlock, -2 = timeout...). Nunca mensagens nem dados.
        private static string Key(Exception? exception, EventId eventId)
        {
            if (exception is null) return "LogError:" + eventId.Id;
            for (var current = exception; current is not null; current = current.InnerException)
                if (current is SqlException sql) return $"{exception.GetType().Name}>SqlException#{sql.Number}";
            return exception.GetType().Name;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel < LogLevel.Error) return;
            control.ServerErrorLogs.AddOrUpdate(Key(exception, eventId), 1, (_, count) => count + 1);
        }
    }
}

internal sealed class LoadTestStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseMiddleware<LoadTestMiddleware>();
        app.Use(async (context, nextMiddleware) =>
        {
            if (context.Request.Path.StartsWithSegments("/__openapi") && !System.Net.IPAddress.IsLoopback(context.Connection.RemoteIpAddress ?? System.Net.IPAddress.None))
            { context.Response.StatusCode = 404; return; }
            await nextMiddleware(context);
        });
        next(app);
        // Documento OpenAPI gerado das rotas reais, só para DAST/fuzzing em teste (Schemathesis, ZAP); só responde a loopback.
        app.UseEndpoints(endpoints => endpoints.MapOpenApi("/__openapi/v1.json"));
    };
}

/// <summary>
/// Regista, para o ensaio de falha da base de dados, a cadeia de TIPOS da exceção de cada falha não tratada (e o número do
/// erro SQL), nunca mensagens nem dados. Devolve <c>false</c>: não trata nada, o tratador do produto continua a responder.
/// </summary>
internal sealed class ExceptionKindObserver(LoadTestControl control) : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(Microsoft.AspNetCore.Http.HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var chain = new List<string>();
        for (var current = exception; current is not null && chain.Count < 6; current = current.InnerException)
            chain.Add(current is SqlException sql ? $"{current.GetType().Name}#{sql.Number}" : current.GetType().Name);
        control.ServerErrorLogs.AddOrUpdate("Exc:" + string.Join(">", chain), 1, (_, count) => count + 1);
        return ValueTask.FromResult(false);
    }
}
