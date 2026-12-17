// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Auth;

/// <summary>
/// Limite de verificações de password simultâneas por processo. Cada início de sessão custa cerca de 77 ms de CPU (hash
/// PBKDF2 do ASP.NET Identity; medição de 2026-12-16 em docs/performance): numa rajada distribuída acima do que o CPU
/// aguenta, as verificações ocupavam todo o pool e as leituras de quem já estava ligado davam timeout (17 ms → 30 s).
/// Com o gate, no máximo <see cref="MaximumConcurrent"/> verificações correm ao mesmo tempo, as restantes esperam uma
/// fila curta (<see cref="QueueTimeout"/>, no máximo <see cref="MaximumQueued"/> à espera) e o excedente recebe 503 +
/// <c>Retry-After</c>, sem tocar na base de dados nem no hash. A recusa não depende da conta nem da password, por isso
/// não revela nada sobre contas. Configuração: <c>PocketVault:Auth:MaxConcurrentPasswordChecks</c> (1 a 64; por omissão
/// o número de CPU do processo, entre 1 e 16); um valor inválido impede o arranque.
/// </summary>
internal sealed class PasswordVerificationGate : PocketVault.Web.Application.Auth.IPasswordVerificationLimiter
{
    public const string SettingName = "PocketVault:Auth:MaxConcurrentPasswordChecks";
    public const int AbsoluteMaximum = 64;
    public static readonly TimeSpan DefaultQueueTimeout = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _slots;
    private int _queued;

    public PasswordVerificationGate(int maximumConcurrent, TimeSpan? queueTimeout = null)
    {
        if (maximumConcurrent is < 1 or > AbsoluteMaximum) throw new ArgumentOutOfRangeException(nameof(maximumConcurrent));
        MaximumConcurrent = maximumConcurrent;
        MaximumQueued = maximumConcurrent * 8;
        QueueTimeout = queueTimeout ?? DefaultQueueTimeout;
        _slots = new SemaphoreSlim(maximumConcurrent, maximumConcurrent);
    }

    public int MaximumConcurrent { get; }
    public int MaximumQueued { get; }
    public TimeSpan QueueTimeout { get; }

    public static PasswordVerificationGate FromConfiguration(IConfiguration configuration)
    {
        var text = configuration[SettingName];
        if (text is null) return new PasswordVerificationGate(Math.Clamp(Environment.ProcessorCount, 1, 16));
        if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
            || value is < 1 or > AbsoluteMaximum)
            throw new InvalidOperationException($"The setting {SettingName} must be an integer between 1 and {AbsoluteMaximum}.");
        return new PasswordVerificationGate(value);
    }

    /// <summary>Espera uma vaga (fila limitada, tempo limitado). <c>false</c> = ocupado; quem recebe <c>true</c> chama <see cref="Exit"/>.</summary>
    public async Task<bool> TryEnterAsync(CancellationToken cancellationToken)
    {
        if (_slots.Wait(0)) return true;
        if (Interlocked.Increment(ref _queued) > MaximumQueued) { Interlocked.Decrement(ref _queued); return false; }
        try { return await _slots.WaitAsync(QueueTimeout, cancellationToken).ConfigureAwait(false); }
        finally { Interlocked.Decrement(ref _queued); }
    }

    public void Exit() => _slots.Release();
}
