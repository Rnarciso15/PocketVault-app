// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.Concurrent;

namespace PocketVault.Web.Application.Auth;

/// <summary>
/// Conta as falhas de segundo fator por <b>origem + conta</b> ANTES de o contador da própria conta ser tocado (ADR-0049,
/// achado I1 de 2026-11-18). O contador da conta (5 falhas, 15 minutos) é partilhado por todas as origens; sem este filtro,
/// uma só origem anónima gastava as 5 falhas e bloqueava o titular. Com o limite aqui <b>abaixo</b> do da conta, uma origem
/// esgota o seu balde e deixa de chegar à conta; só várias origens em conjunto conseguem bloqueá-la, o que o limitador por
/// origem (<c>auth</c>) e a prova prévia da conta (sessão Web ou password) já tornam inúteis a um anónimo.
/// Memória do processo (uma instância; conservador em várias), limitada, sem identificadores em claro: só (origem, conta).
/// </summary>
public sealed class TotpOriginGuard(TimeProvider? time = null, int maximumFailures = TotpOriginGuard.DefaultMaximumFailures,
    TimeSpan? window = null, int maximumEntries = 20_000)
{
    /// <summary>Estritamente menor que <see cref="TotpPolicy.MaximumFailures"/>: uma origem sozinha nunca bloqueia a conta.</summary>
    public const int DefaultMaximumFailures = TotpPolicy.MaximumFailures - 1;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _window = window ?? TotpPolicy.LockDuration;
    private readonly int _maximumFailures = maximumFailures > 0 && maximumFailures < TotpPolicy.MaximumFailures
        ? maximumFailures : throw new ArgumentOutOfRangeException(nameof(maximumFailures));
    private readonly ConcurrentDictionary<(string Origin, Guid Account), (int Failures, DateTimeOffset FirstUtc)> _entries = new();

    /// <summary>Verdadeiro quando a origem já esgotou as falhas desta conta na janela: o pedido deve ser recusado sem tocar na conta.</summary>
    public bool IsBlocked(string origin, Guid accountId)
    {
        if (!_entries.TryGetValue((origin, accountId), out var entry)) return false;
        if (_time.GetUtcNow() - entry.FirstUtc >= _window) { _entries.TryRemove((origin, accountId), out _); return false; }
        return entry.Failures >= _maximumFailures;
    }

    public void RecordFailure(string origin, Guid accountId)
    {
        var now = _time.GetUtcNow();
        if (_entries.Count >= maximumEntries) Purge(now);
        _entries.AddOrUpdate((origin, accountId), (1, now),
            (_, current) => now - current.FirstUtc >= _window ? (1, now) : (current.Failures + 1, current.FirstUtc));
    }

    public void Reset(string origin, Guid accountId) => _entries.TryRemove((origin, accountId), out _);

    private void Purge(DateTimeOffset now)
    {
        foreach (var pair in _entries)
            if (now - pair.Value.FirstUtc >= _window) _entries.TryRemove(pair.Key, out _);
        // Ainda cheia (muitas origens ativas): descarta as entradas mais antigas. Perder um balde só reabre um balde.
        if (_entries.Count < maximumEntries) return;
        foreach (var pair in _entries.OrderBy(p => p.Value.FirstUtc).Take(Math.Max(1, maximumEntries / 10)))
            _entries.TryRemove(pair.Key, out _);
    }
}
