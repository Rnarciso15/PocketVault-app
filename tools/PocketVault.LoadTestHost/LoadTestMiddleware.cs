// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using PocketVault.Web.Application.Auth;

namespace PocketVault.LoadTestHost;

/// <summary>
/// Endpoints de apoio ao teste de carga, registados por este host e não pelo produto: <c>POST /__loadtest/seed</c>,
/// <c>GET /__loadtest/verify</c>, <c>GET /__loadtest/ping</c> e <c>POST /__loadtest/shutdown</c>. Só respondem a
/// pedidos cuja origem é loopback; qualquer outra origem recebe 403, e fora de /__loadtest/ o middleware não faz nada.
/// </summary>
internal sealed class LoadTestMiddleware(RequestDelegate next, LoadTestControl control)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/__loadtest", out var rest)) { await next(context); return; }
        if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var path = rest.Value ?? "";
        var method = context.Request.Method;
        if (method == "GET" && path == "/ping") await Write(context, new { ok = true, environment = "Testing" });
        else if (method == "POST" && path == "/seed") await SeedAsync(context);
        else if (method == "GET" && path == "/verify") await VerifyAsync(context);
        else if (method == "POST" && path == "/shutdown") { context.Response.StatusCode = StatusCodes.Status202Accepted; control.RequestShutdown(); }
        else context.Response.StatusCode = StatusCodes.Status404NotFound;
    }

    private async Task SeedAsync(HttpContext context)
    {
        var count = Query(context, "n", 100, 1, 1000);
        var records = Query(context, "records", 10, 0, 2000);
        var seeder = new LoadTestSeeder(control.ConnectionString, context.RequestServices.GetRequiredService<IAuthStore>(),
            context.RequestServices.GetRequiredService<IEncryptedVaultRecordStore>(), control.QuotaBytes);
        // login=1: as contas ficam com uma password real (hash do produto, calculado uma vez) e credencial TOTP fictícia, para o
        // cenário de rajada de logins. A password é aleatória, só existe nesta corrida e volta apenas na resposta (loopback).
        string? password = null, hash = null;
        if (Query(context, "login", 0, 0, 1) == 1)
        {
            // Uma só password (e um só hash) por processo: todos os lotes da semente partilham o mesmo segredo sintético.
            lock (LoginSecretGate)
            {
                _loginPassword ??= Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
                _loginHash ??= context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<AccountIdentity>>()
                    .HashPassword(new AccountIdentity(Guid.Empty, null, null, false), _loginPassword);
                (password, hash) = (_loginPassword, _loginHash);
            }
        }
        await Write(context, await seeder.SeedAsync(count, records, Query(context, "warmLocks", 1, 0, 1) == 1, Query(context, "parallel", 1, 1, 16), Query(context, "envelope", 160, 1, 1_048_576), context.RequestAborted, password, hash));
    }

    private async Task VerifyAsync(HttpContext context)
    {
        await using var connection = new SqlConnection(control.ConnectionString);
        await connection.OpenAsync(context.RequestAborted);
        var report = new Dictionary<string, object?>();

        async Task<long> Scalar(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            var value = await command.ExecuteScalarAsync(context.RequestAborted);
            return value is null or DBNull ? 0 : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        async Task<long?> NullableScalar(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            var value = await command.ExecuteScalarAsync(context.RequestAborted);
            return value is null or DBNull ? null : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        report["accounts"] = await Scalar("SELECT COUNT(*) FROM accounts;");
        report["webSessions"] = await Scalar("SELECT COUNT(*) FROM web_sessions;");
        report["liveRecords"] = await Scalar("SELECT COUNT(*) FROM encrypted_vault_records WHERE is_deleted=0;");
        var liveRecordBytes = await Scalar("SELECT ISNULL(SUM(CONVERT(bigint,DATALENGTH(envelope))),0) FROM encrypted_vault_records WHERE is_deleted=0 AND envelope IS NOT NULL;");
        report["liveRecordBytes"] = liveRecordBytes;
        report["contentsUploading"] = await Scalar("SELECT COUNT(*) FROM document_contents WHERE state=1;");
        report["contentsCommitted"] = await Scalar("SELECT COUNT(*) FROM document_contents WHERE state=2;");
        report["contentsAborted"] = await Scalar("SELECT COUNT(*) FROM document_contents WHERE state=3;");
        var committedCiphertextBytes = await Scalar("SELECT ISNULL(SUM(ciphertext_bytes),0) FROM document_contents WHERE state=2 AND ciphertext_bytes IS NOT NULL;");
        report["committedCiphertextBytes"] = committedCiphertextBytes;
        var reservedBytes = await Scalar("SELECT ISNULL(SUM(reserved_bytes),0) FROM cloud_quota_reservations;");
        report["reservedBytes"] = reservedBytes;
        var computedStorageBytes = checked(liveRecordBytes + committedCiphertextBytes + reservedBytes);
        var counterStorageBytes = await NullableScalar("SELECT used_bytes FROM cloud_storage_usage WHERE singleton=1;");
        report["storageCounterBytes"] = counterStorageBytes;
        report["storageComputedBytes"] = computedStorageBytes;
        report["storageCounterMatches"] = counterStorageBytes == computedStorageBytes;
        report["reservationsTotal"] = await Scalar("SELECT COUNT(*) FROM cloud_quota_reservations;");
        report["reservationsActive"] = await Scalar("SELECT COUNT(*) FROM cloud_quota_reservations WHERE expires_utc>SYSDATETIMEOFFSET();");
        // Reserva presa: ainda ativa mas o conteúdo já não está em upload (confirmado, abortado ou inexistente).
        report["reservationsStuck"] = await Scalar("""
            SELECT COUNT(*) FROM cloud_quota_reservations r
            LEFT JOIN document_contents c ON c.vault_id=r.vault_id AND c.content_id=r.reservation_id
            WHERE r.expires_utc>SYSDATETIMEOFFSET() AND (c.content_id IS NULL OR c.state<>1);
            """);
        report["leasesTotal"] = await Scalar("SELECT COUNT(*) FROM document_upload_leases;");
        report["leasesActive"] = await Scalar("SELECT COUNT(*) FROM document_upload_leases WHERE expires_utc>SYSDATETIMEOFFSET();");
        report["idempotencyRows"] = await Scalar("SELECT COUNT(*) FROM write_idempotency;");
        report["documentFilesOnDisk"] = Directory.Exists(control.DocumentsPath)
            ? Directory.EnumerateFiles(control.DocumentsPath, "*", SearchOption.AllDirectories).Count() : 0;
        try
        {
            report["sqlDeadlocksTotal"] = await Scalar("SELECT ISNULL(MAX(cntr_value),0) FROM sys.dm_os_performance_counters WHERE counter_name LIKE 'Number of Deadlocks/sec%' AND instance_name='_Total';");
            report["sqlLockTimeoutsTotal"] = await Scalar("SELECT ISNULL(MAX(cntr_value),0) FROM sys.dm_os_performance_counters WHERE counter_name LIKE 'Lock Timeouts/sec%' AND instance_name='_Total';");
        }
        catch (SqlException) { report["sqlCountersUnavailable"] = true; }
        report["serverErrorLogs"] = control.ServerErrorLogs.ToDictionary(pair => pair.Key, pair => pair.Value);
        await Write(context, report);
    }

    private static readonly object LoginSecretGate = new();
    private static string? _loginPassword, _loginHash;

    private static int Query(HttpContext context, string name, int fallback, int minimum, int maximum) =>
        int.TryParse(context.Request.Query[name], out var value) && value >= minimum && value <= maximum ? value : fallback;

    private static async Task Write(HttpContext context, object value)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(value, Json));
    }
}
