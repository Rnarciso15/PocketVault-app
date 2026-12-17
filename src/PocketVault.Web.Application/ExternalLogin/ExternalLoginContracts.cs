// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.ExternalLogin;

/// <summary>Fornecedores de identidade externa (ADR-0111; só o Google por decisão do proprietário). Os valores são persistidos: nunca reutilizar nem renumerar.</summary>
public enum ExternalProvider : short
{
    Google = 1
}

public enum ExternalLoginPurpose : short
{
    /// <summary>Entrar numa conta cujo fornecedor já foi ligado; o segundo fator continua obrigatório.</summary>
    SignIn = 1,
    /// <summary>Ligar o fornecedor à conta já autenticada (nunca por coincidência de email).</summary>
    Link = 2
}

public enum ExternalLinkResult
{
    Linked,
    AlreadyLinkedToThisAccount,
    LinkedToAnotherAccount,
    AccountAlreadyHasProvider
}

/// <summary>Armazenamento das identidades externas ligadas. Guarda só fornecedor + <c>sub</c>; nunca email, nome nem tokens.</summary>
public interface IExternalIdentityStore
{
    Task<Guid?> FindAccountAsync(ExternalProvider provider, string subject, CancellationToken cancellationToken);
    Task<ExternalLinkResult> LinkAsync(Guid accountId, ExternalProvider provider, string subject, DateTimeOffset now, CancellationToken cancellationToken);
    Task<bool> UnlinkAsync(Guid accountId, ExternalProvider provider, CancellationToken cancellationToken);
    Task<IReadOnlyList<ExternalProvider>> ListAsync(Guid accountId, CancellationToken cancellationToken);
}

/// <summary>Um fornecedor OIDC (código de autorização + PKCE). Sem URLs vindos do cliente: os destinos são constantes.</summary>
public interface IExternalIdentityProvider
{
    ExternalProvider Provider { get; }
    bool IsConfigured { get; }
    string BuildAuthorizationUrl(string redirectUri, string state, string nonce, string codeChallenge);
    /// <summary>Troca o código e devolve o identificador estável (<c>sub</c>) validado, ou <c>null</c> se algo não bater.</summary>
    Task<string?> ExchangeForSubjectAsync(string code, string redirectUri, string codeVerifier, string nonce, CancellationToken cancellationToken);
}
