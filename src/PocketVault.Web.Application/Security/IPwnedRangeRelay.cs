// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Security;

/// <summary>
/// Reencaminha o prefixo de 5 caracteres do SHA-1 para o serviço Pwned Passwords (ADR-0113). O browser não pode chamar o
/// serviço (a CSP mantém <c>connect-src 'self'</c>), por isso o servidor faz de intermediário: vê o prefixo e a origem do
/// pedido, nunca a password nem o hash completo. Nunca regista o prefixo.
/// </summary>
public interface IPwnedRangeRelay
{
    /// <summary>Texto <c>SUFIXO:CONTAGEM</c> por linha. Lança em qualquer falha (o cliente nunca a lê como «segura»).</summary>
    Task<string> GetRangeAsync(string prefix, CancellationToken cancellationToken);
}
