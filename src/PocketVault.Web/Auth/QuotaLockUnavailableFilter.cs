// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.Auth;

/// <summary>
/// Traduz a espera esgotada pelo lock por conta da quota em 503 (repetível). Sem este filtro, uma espera transitória
/// seria devolvida como «quota excedida» (413) ou «conflito» (409) e a chave de idempotência repetiria essa resposta.
/// </summary>
internal sealed class QuotaLockUnavailableFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try { return await next(context); }
        catch (CloudQuotaLockUnavailableException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
        // Lease do upload perdida (expirou ou foi tomada): repetível, nunca uma resposta de negócio guardada (ADR-0076).
        catch (PocketVault.Web.Application.Vault.DocumentUploadLeaseLostException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
    }
}
