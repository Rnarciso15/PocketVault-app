// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.EncryptedReplica;

public static class EncryptedReplicaHttp
{
    public static IResult Unavailable() => Results.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Vault data is unavailable.",
        extensions: null);

    /// <summary>
    /// 413 em JSON: o cofre excede o limite da réplica numa só resposta; usar o snapshot paginado. Leva o cabeçalho cifrado do
    /// cofre (o mesmo da réplica, sem registos nem segredos) porque o cliente Web não tem outra rota para o obter (I3).
    /// </summary>
    public static IResult TooLarge(PocketVault.Web.Application.Replica.EncryptedVaultHeader? header = null) => Results.Problem(
        statusCode: StatusCodes.Status413PayloadTooLarge,
        title: "Vault is too large for a single replica response.",
        detail: "Use the paginated snapshot and the change feed.",
        extensions: header is null
            ? new Dictionary<string, object?> { ["error"] = "replica-too-large" }
            : new Dictionary<string, object?>
            {
                ["error"] = "replica-too-large",
                ["header"] = PocketVault.Web.Application.Replica.EncryptedReplicaDocument.ToResponse(header)
            });

    /// <summary>503 em JSON: já há leituras da réplica em curso no máximo configurado (I4); repetir depois de <c>Retry-After</c>.</summary>
    public static IResult Busy(HttpContext context)
    {
        context.Response.Headers.RetryAfter = "2";
        return Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Vault replica reads are busy.",
            extensions: new Dictionary<string, object?> { ["error"] = "replica-busy" });
    }
}
