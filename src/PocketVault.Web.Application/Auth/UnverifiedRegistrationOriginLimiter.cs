// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace PocketVault.Web.Application.Auth;

/// <summary>
/// Limite de contas por verificar CRIADAS por origem (IP, ou /64 em IPv6; chave de <c>ClientOrigin</c>) numa janela
/// (ADR-0091, adenda 2026-11-18 (ii), achado I2): sem ele, um só script esgotava o teto global de contas por verificar.
/// Reserva antes de criar e devolve a reserva se a conta não for criada, para que pedidos concorrentes não passem todos
/// o mesmo teste. Memória do processo (uma instância), limitada; guarda só (origem, instantes), nunca emails.
/// Não responde de forma diferente de qualquer outra recusa do registo (anti-enumeração mantida pelo chamador).
/// </summary>
public sealed class UnverifiedRegistrationOriginLimiter(int maximumPerOrigin, TimeSpan window, TimeProvider? time = null,
    int maximumOrigins = 50_000)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, List<DateTimeOffset>> _origins = new();

    /// <summary>Número de origens em memória (limitado por <c>maximumOrigins</c>); visível aos testes.</summary>
    public int OriginCount => _origins.Count;

    /// <summary>
    /// Reserva, executa a criação e devolve a reserva se esta não produzir resultado <b>ou lançar</b> (achado M1, revisão
    /// .NET de 2026-11-18: uma exceção a meio da confirmação gastava a reserva da origem sem conta criada).
    /// Devolve <c>null</c> quando a origem esgotou o limite (sem chamar <paramref name="create"/>) ou a criação foi recusada.
    /// </summary>
    public async Task<T?> RunReservedAsync<T>(string origin, Func<Task<T?>> create) where T : struct
    {
        ArgumentNullException.ThrowIfNull(create);
        if (!TryReserve(origin)) return null;
        var created = false;
        try
        {
            var result = await create().ConfigureAwait(false);
            created = result is not null;
            return result;
        }
        finally { if (!created) Release(origin); }
    }

    public bool TryReserve(string origin)
    {
        var now = _time.GetUtcNow();
        if (_origins.Count >= maximumOrigins) Purge(now);
        var list = _origins.GetOrAdd(origin, _ => []);
        lock (list)
        {
            list.RemoveAll(at => now - at >= window);
            if (list.Count >= maximumPerOrigin) return false;
            list.Add(now);
            return true;
        }
    }

    /// <summary>Devolve a reserva mais recente quando a conta afinal não foi criada.</summary>
    public void Release(string origin)
    {
        if (!_origins.TryGetValue(origin, out var list)) return;
        lock (list) { if (list.Count > 0) list.RemoveAt(list.Count - 1); }
    }

    private void Purge(DateTimeOffset now)
    {
        foreach (var pair in _origins)
            lock (pair.Value)
                if (pair.Value.All(at => now - at >= window)) _origins.TryRemove(pair.Key, out _);
        // Ainda cheia (nenhuma origem expirou, p. ex. uma inundação de endereços): descarta as mais antigas, como o
        // TotpOriginGuard. Perder um balde só reabre um balde; o teto global de contas por verificar continua a valer.
        if (_origins.Count < maximumOrigins) return;
        var oldest = _origins.Select(pair => { lock (pair.Value) return (pair.Key, Last: pair.Value.Count == 0 ? DateTimeOffset.MinValue : pair.Value[^1]); })
            .OrderBy(item => item.Last).Take(Math.Max(1, maximumOrigins / 10));
        foreach (var item in oldest.ToList()) _origins.TryRemove(item.Key, out _);
    }
}

/// <summary>Alerta estruturado (sem emails nem identificadores) quando a pool de contas por verificar passa de 70% do teto.</summary>
public sealed class UnverifiedPoolAlert(ILogger<UnverifiedPoolAlert> log, TimeProvider? time = null)
{
    public const int ThresholdPercent = 70;
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long _lastTicks;
    private long _lastEvaluationTicks;

    /// <summary>Intervalo mínimo entre leituras do uso da pool (cada leitura são várias consultas à base de dados).</summary>
    public static readonly TimeSpan EvaluationInterval = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Decide se vale a pena ler agora o uso da pool: no máximo uma vez por <see cref="EvaluationInterval"/> e nunca durante o
    /// arrefecimento do alerta (achado M2: eram 8 consultas em cada confirmação de registo). Atómico entre pedidos.
    /// </summary>
    public bool TryBeginEvaluation()
    {
        var now = _time.GetUtcNow().UtcTicks;
        var lastAlert = Interlocked.Read(ref _lastTicks);
        if (lastAlert != 0 && now - lastAlert < Cooldown.Ticks) return false;
        var last = Interlocked.Read(ref _lastEvaluationTicks);
        if (last != 0 && now - last < EvaluationInterval.Ticks) return false;
        return Interlocked.CompareExchange(ref _lastEvaluationTicks, now, last) == last;
    }

    /// <returns><c>true</c> se o alerta foi emitido (no máximo um a cada 10 minutos).</returns>
    public bool Evaluate(int unverified, int ceiling)
    {
        if (ceiling <= 0 || (long)unverified * 100 < (long)ceiling * ThresholdPercent) return false;
        var now = _time.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _lastTicks);
        if (last != 0 && now - last < Cooldown.Ticks) return false;
        if (Interlocked.CompareExchange(ref _lastTicks, now, last) != last) return false;
        log.LogWarning(new EventId(4554, "UnverifiedAccountPoolHigh"),
            "Unverified account pool above {ThresholdPercent}% of the ceiling. Unverified {Unverified} of {Ceiling}",
            ThresholdPercent, unverified, ceiling);
        return true;
    }
}
