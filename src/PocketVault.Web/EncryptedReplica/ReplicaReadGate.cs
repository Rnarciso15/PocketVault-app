// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.EncryptedReplica;

/// <summary>
/// Limite de leituras simultâneas da réplica por processo (achado I4, revisão .NET de 2026-11-18). Cada leitura constrói o cofre
/// (até <c>DefaultMaximumEnvelopeBytes</c>) em memória, em base64 e em JSON: a medição de 2026-11-18 deu cerca de 10 a 20 vezes
/// o tamanho em memória privada e três leitores de 12 MiB levaram o perfil de 512 MB a ≈ 310 MB. O limite é por processo
/// (uma instância); ocupado, o pedido recebe 503 + <c>Retry-After</c> em vez de esgotar a memória do alojamento.
/// Configuração: <c>PocketVault:Replica:MaxConcurrentReads</c> (1 a 16, por omissão 2); um valor inválido impede o arranque.
/// </summary>
internal sealed class ReplicaReadGate
{
    public const string SettingName = "PocketVault:Replica:MaxConcurrentReads";
    public const int DefaultMaximumConcurrentReads = 2;
    public const int AbsoluteMaximumConcurrentReads = 16;

    private readonly SemaphoreSlim _slots;

    public ReplicaReadGate(int maximumConcurrentReads = DefaultMaximumConcurrentReads)
    {
        if (maximumConcurrentReads is < 1 or > AbsoluteMaximumConcurrentReads)
            throw new ArgumentOutOfRangeException(nameof(maximumConcurrentReads));
        MaximumConcurrentReads = maximumConcurrentReads;
        _slots = new SemaphoreSlim(maximumConcurrentReads, maximumConcurrentReads);
    }

    public int MaximumConcurrentReads { get; }

    public static ReplicaReadGate FromConfiguration(IConfiguration configuration)
    {
        var text = configuration[SettingName];
        if (text is null) return new ReplicaReadGate();
        if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
            || value is < 1 or > AbsoluteMaximumConcurrentReads)
            throw new InvalidOperationException($"The setting {SettingName} must be an integer between 1 and {AbsoluteMaximumConcurrentReads}.");
        return new ReplicaReadGate(value);
    }

    /// <summary>Tenta ocupar uma vaga sem esperar. Quem recebe <c>true</c> tem de chamar <see cref="Exit"/> (try/finally).</summary>
    public bool TryEnter() => _slots.Wait(0);

    public void Exit() => _slots.Release();
}
