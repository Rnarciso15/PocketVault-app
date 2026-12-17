// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Web.Application.Auth;

/// <summary>
/// Atraso crescente depois de várias passwords erradas para o mesmo email, <b>sem bloqueio duro</b> (achado menor de
/// 2026-11-18): não existe estado «conta bloqueada» que um anónimo possa provocar; o titular com a password certa continua
/// a entrar, só mais devagar (máximo <see cref="MaximumDelay"/> por tentativa). Aplica-se ao email normalizado, existente ou
/// não, para não criar oráculo; a chave é um HMAC com chave do processo, sem emails em claro. Memória do processo, limitada.
/// </summary>
public sealed class PasswordFailureDelay(TimeProvider? time = null, Func<TimeSpan, CancellationToken, Task>? delay = null,
    int maximumEntries = 20_000)
{
    public const int FreeAttempts = 3;
    public static readonly TimeSpan BaseDelay = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan MaximumDelay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Memory = TimeSpan.FromMinutes(15);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? ((span, ct) => Task.Delay(span, ct));
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly ConcurrentDictionary<string, (int Failures, DateTimeOffset LastUtc)> _entries = new();

    /// <summary>O atraso que a próxima tentativa deve esperar (zero até <see cref="FreeAttempts"/> falhas).</summary>
    public TimeSpan CurrentDelay(string? emailNormalized)
    {
        if (!_entries.TryGetValue(Key(emailNormalized), out var entry)) return TimeSpan.Zero;
        if (_time.GetUtcNow() - entry.LastUtc >= Memory) return TimeSpan.Zero;
        var excess = entry.Failures - FreeAttempts;
        if (excess <= 0) return TimeSpan.Zero;
        var milliseconds = BaseDelay.TotalMilliseconds * Math.Pow(2, Math.Min(excess - 1, 10));
        return TimeSpan.FromMilliseconds(Math.Min(milliseconds, MaximumDelay.TotalMilliseconds));
    }

    public Task WaitAsync(string? emailNormalized, CancellationToken cancellationToken)
    {
        var span = CurrentDelay(emailNormalized);
        return span > TimeSpan.Zero ? _delay(span, cancellationToken) : Task.CompletedTask;
    }

    public void RecordFailure(string? emailNormalized)
    {
        var now = _time.GetUtcNow();
        if (_entries.Count >= maximumEntries) Purge(now);
        _entries.AddOrUpdate(Key(emailNormalized), (1, now),
            (_, current) => now - current.LastUtc >= Memory ? (1, now) : (current.Failures + 1, now));
    }

    public void Reset(string? emailNormalized) => _entries.TryRemove(Key(emailNormalized), out _);

    private string Key(string? emailNormalized) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(emailNormalized ?? string.Empty)), 0, 16);

    private void Purge(DateTimeOffset now)
    {
        foreach (var pair in _entries)
            if (now - pair.Value.LastUtc >= Memory) _entries.TryRemove(pair.Key, out _);
        if (_entries.Count < maximumEntries) return;
        foreach (var pair in _entries.OrderBy(p => p.Value.LastUtc).Take(Math.Max(1, maximumEntries / 10)))
            _entries.TryRemove(pair.Key, out _);
    }
}
