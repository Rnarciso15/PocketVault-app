// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics.Metrics;
using PocketVault.Core.Vaults;

namespace PocketVault.Web.Auth;

/// <summary>Onde uma observação de capacidade é registada. Substituível nos testes para simular indisponibilidade.</summary>
internal interface IClientCapabilitySink
{
    void Record(string surface, string operation, string recordType, string declared);
}

/// <summary>
/// Contador de escritas por superfície, operação, tipo de registo e capacidade declarada (ADR-0063, modo observação).
/// Usa <see cref="Meter"/> do runtime (sem dependência nem exportador; sem ouvinte o custo é desprezável). Todas as
/// etiquetas têm cardinalidade fechada e nunca incluem tokens, identificadores, URLs nem conteúdo.
/// </summary>
internal sealed class ClientCapabilityMetrics : IClientCapabilitySink
{
    public const string MeterName = "PocketVault.Web.ClientCapability";
    public const string CounterName = "pocketvault.vault.write.attempts";

    public static readonly ClientCapabilityMetrics Default = new();

    private static readonly Meter Meter = new(MeterName, "1");
    private static readonly Counter<long> Attempts =
        Meter.CreateCounter<long>(CounterName, "{write}", "Escritas de registos cifrados autorizadas, por capacidade declarada pelo cliente.");

    public void Record(string surface, string operation, string recordType, string declared) =>
        Attempts.Add(1,
            new KeyValuePair<string, object?>("surface", surface),
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("record_type", recordType),
            new KeyValuePair<string, object?>("declared", declared));
}

internal static class ClientCapabilityObservation
{
    /// <summary>
    /// Observa o cabeçalho de capacidade depois de a autorização da escrita já ter passado. Nunca altera a resposta:
    /// qualquer falha ao ler ou registar é engolida de propósito, porque a observação não pode transformar um sucesso
    /// numa falha nem bloquear um cliente (inclui o antigo).
    /// </summary>
    public static RouteHandlerBuilder ObserveClientCapability(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            try { Observe(context.HttpContext); }
            catch (Exception) { /* telemetria indisponível: a escrita legítima segue sem alteração */ }
            return await next(context);
        });

    internal static void Observe(HttpContext http)
    {
        var reading = ClientCapability.Read(http.Request.Headers[ClientCapability.HeaderName]);
        var surface = WebAuthKeys.IsDesktopBearer(http) ? "desktop" : WebAuthKeys.IsWebCookie(http) ? "web" : "other";
        var operation = http.Request.Method switch
        {
            "POST" => "create",
            "PUT" => "update",
            "DELETE" => "delete",
            _ => "other"
        };
        var recordType = (http.Request.RouteValues["recordType"] as string) switch
        {
            "entries" => "entries",
            "notes" => "notes",
            "documents" => "documents",
            _ => "other"
        };
        var sink = http.RequestServices.GetService<IClientCapabilitySink>() ?? ClientCapabilityMetrics.Default;
        sink.Record(surface, operation, recordType, reading.Label);
    }
}
