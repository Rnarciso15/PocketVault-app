// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

/// <summary>
/// What the deployment must say explicitly about who the Web serves. Nothing here is inferred from a
/// request.
/// </summary>
/// <remarks>
/// The section is still called <c>PocketVault:WebAuthn</c>, the name it had when it also held the
/// passkey's relying-party id and origins (ADR-0033 removed them). Deployment files already use that
/// path, and a rename would break a running site to gain a tidier word. Any RpId or Origins still in a
/// deployment's configuration are ignored.
/// </remarks>
public sealed record WebAccountConfiguration
{
    public const string SectionName = "PocketVault:WebAuthn";
    public static Guid DevelopmentInitialVaultId { get; } = Guid.Parse("c82d1d6f-1d3b-4f49-8a6e-b65b9a202110");

    /// <summary>Canonical cryptographic vault identity selected only by server-side deployment configuration.</summary>
    public string InitialVaultId { get; init; } = string.Empty;

    public Guid RequireInitialVaultId()
    {
        if (!Guid.TryParse(InitialVaultId, out var vaultId) || vaultId == Guid.Empty)
            throw new InvalidOperationException("PocketVault Web authentication configuration is invalid.");
        return vaultId;
    }

    /// <summary>Resolve o cofre inicial; só Development pode usar o identificador local fixo.</summary>
    public Guid ResolveInitialVaultId(bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(InitialVaultId))
            return isDevelopment ? DevelopmentInitialVaultId : Guid.Empty;
        return RequireInitialVaultId();
    }

    public void Validate(bool production, string allowedHosts)
    {
        if (!production)
            return;

        _ = RequireInitialVaultId();

        // A wildcard host list would let any Host header reach the site, which is the one thing left
        // that pins a deployment to its own name now that the passkey's origin is gone.
        var hosts = allowedHosts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (hosts.Length == 0 || hosts.Contains("*"))
            throw new InvalidOperationException("PocketVault Web authentication configuration is incomplete.");
    }
}
