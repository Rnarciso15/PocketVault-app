// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Auth;

/// <summary>What a gated write produced: an HTTP status and, for the ones that answer with one, a small JSON body.</summary>
/// <remarks>Never an envelope or any decrypted content: the store only ever keeps an id, a revision, or nothing.</remarks>
internal readonly record struct IdempotentOutcome(int Status, object? Body = null)
{
    public static IdempotentOutcome NoContent { get; } = new(StatusCodes.Status204NoContent);
}

/// <summary>
/// Torna uma escrita repetível (ADR-0036, decisão 6): a mesma <c>Idempotency-Key</c> com o mesmo pedido devolve a
/// resposta da primeira vez em vez de repetir a escrita; com outro pedido é um erro do cliente.
/// </summary>
/// <remarks>
/// O que conta como «o mesmo pedido» é o que a rota, o método e os campos do corpo já validado dizem — não os
/// bytes crus do corpo, que variam com detalhes de serialização sem importância nenhuma (ADR-0036: «um hash sobre
/// o que importa»). Cada chamador descreve isso numa única linha de texto (<paramref name="descriptor"/> em
/// <see cref="ExecuteAsync"/>), sempre no formato <c>MÉTODO caminho\ncampo1\ncampo2...</c>.
/// </remarks>
internal static class IdempotencyGate
{
    public const string HeaderName = "Idempotency-Key";

    // A resposta guardada tem de conservar o contrato HTTP normal da aplicação. A serialização
    // sem opções usa nomes PascalCase, enquanto Results.Json e os clientes usam camelCase.
    private static readonly JsonSerializerOptions ResponseJsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Lê e valida a <c>Idempotency-Key</c> do pedido. <see langword="null"/> quando falta ou não é um GUID — quem
    /// chama devolve 400 nesse caso, sem tocar no armazém.
    /// </summary>
    public static Guid? ReadKey(HttpContext context) =>
        context.Request.Headers.TryGetValue(HeaderName, out var values) && values.Count == 1 &&
        Guid.TryParse(values[0], out var key) && key != Guid.Empty
            ? key
            : null;

    /// <summary>
    /// Corre <paramref name="operation"/> sob a chave <paramref name="key"/>, ou devolve o que já se respondeu, ou
    /// recusa um pedido diferente com a mesma chave. Um pedido em curso (a primeira chamada ainda não acabou) devolve
    /// 409, tal como um pedido diferente: para quem repete, os dois só se distinguem por poderem resultar em sucesso
    /// mais tarde, mas nenhum se resolve tentando outra vez de imediato.
    /// </summary>
    public static async Task<IResult> ExecuteAsync(IIdempotencyStore store, Guid vaultId, Guid key, string descriptor,
        Func<CancellationToken, Task<IdempotentOutcome>> operation, CancellationToken cancellationToken)
    {
        try
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(descriptor));
            var decision = await store.BeginAsync(vaultId, key, hash, cancellationToken);
            switch (decision.State)
            {
                case IdempotencyState.Mismatch:
                    return Results.Conflict(new { error = "idempotency-mismatch" });
                case IdempotencyState.InProgress:
                    return Results.Conflict(new { error = "idempotency-in-progress" });
                case IdempotencyState.Replay:
                    return ToResult(decision.Status!.Value, decision.Body);
            }

            IdempotentOutcome outcome;
            try
            {
                outcome = await operation(cancellationToken);
            }
            catch
            {
                // O pedido nunca chegou a responder: esquece a chave, para uma repetição a sério poder tentar de novo
                // em vez de ficar presa em "em curso" até à limpeza das 24 horas.
                // Token próprio: se o pedido foi cancelado, o token do pedido já está cancelado e esta limpeza falharia,
                // deixando a chave «em curso» (409 durante até 24 h para a repetição legítima).
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await store.AbandonAsync(vaultId, key, cleanup.Token); }
                catch (Exception) { /* a falha da limpeza não pode esconder a exceção original do pedido */ }
                throw;
            }

            var body = outcome.Body is null ? null : JsonSerializer.SerializeToUtf8Bytes(outcome.Body, ResponseJsonOptions);
            // Nunca deveria acontecer para as respostas destas rotas (um id e uma revisão); melhor perder o corpo
            // guardado para uma futura repetição do que recusar um pedido que já foi aceite.
            var stored = body is { Length: > IdempotencyPolicy.MaximumBodyBytes } ? null : body;
            await store.CompleteAsync(vaultId, key, outcome.Status, stored, cancellationToken);
            return ToResult(outcome.Status, body);
        }
        catch (IdempotencyUnavailableException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
    }

    private static IResult ToResult(int status, byte[]? body)
    {
        if (body is null) return Results.StatusCode(status);
        using var document = JsonDocument.Parse(body);
        return Results.Json(document.RootElement.Clone(), statusCode: status);
    }
}
