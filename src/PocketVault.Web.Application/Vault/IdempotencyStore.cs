// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Vault;

public enum IdempotencyState
{
    /// <summary>Chave nova: quem chama executa a escrita e depois <c>CompleteAsync</c>.</summary>
    New,

    /// <summary>Mesma chave e mesmo pedido, já concluído: devolve-se o que se respondeu da primeira vez.</summary>
    Replay,

    /// <summary>Mesma chave com um pedido diferente. É um erro do cliente, nunca se executa.</summary>
    Mismatch,

    /// <summary>Mesma chave e mesmo pedido, mas o primeiro ainda não acabou.</summary>
    InProgress
}

public sealed record IdempotencyDecision(IdempotencyState State, int? Status = null, byte[]? Body = null);

public sealed class IdempotencyUnavailableException() : Exception("Idempotent write storage is unavailable.");

public static class IdempotencyPolicy
{
    /// <summary>Uma repetição depois de um corte de rede chega em segundos ou minutos; um dia sobra.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    /// <summary>A resposta guardada é pequena (um id e uma revisão). Não é sítio para conteúdo.</summary>
    public const int MaximumBodyBytes = 4096;

    public const int RequestHashBytes = 32;
}

/// <summary>Repetir uma escrita com segurança (ADR-0036): sem isto, repetir após uma resposta perdida criava duplicados ou um falso conflito.</summary>
/// <remarks>
/// A chave é escolhida pelo cliente (um GUID por operação) e vale por cofre. O pedido é identificado por um hash de
/// 32 bytes que quem chama calcula sobre o que importa (método, rota e corpo): a mesma chave com outro hash é um erro,
/// não uma repetição. O corpo guardado nunca leva envelopes nem conteúdo.
/// </remarks>
public interface IIdempotencyStore
{
    Task<IdempotencyDecision> BeginAsync(Guid vaultId, Guid key, byte[] requestHash, CancellationToken cancellationToken);

    Task CompleteAsync(Guid vaultId, Guid key, int status, byte[]? body, CancellationToken cancellationToken);

    /// <summary>Esquece uma chave que não chegou a concluir (o pedido falhou antes de escrever), para o cliente poder tentar de novo.</summary>
    Task AbandonAsync(Guid vaultId, Guid key, CancellationToken cancellationToken);

    /// <summary>
    /// Apaga as chaves mais velhas do que <paramref name="olderThan"/>, no máximo <paramref name="maximum"/> por chamada
    /// (lotes curtos: sem bloquear as escritas com um DELETE enorme). Devolve quantas.
    /// </summary>
    Task<int> PurgeAsync(TimeSpan olderThan, CancellationToken cancellationToken, int maximum = int.MaxValue);
}
