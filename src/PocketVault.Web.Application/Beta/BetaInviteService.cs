// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Application.Beta;

public enum InviteDelivery { Email, Link }

public sealed record InviteCreation(InviteCreateOutcome Outcome, Guid InviteId, string? Link);

/// <summary>Cria convites de 256 bits: guarda o hash, envia a ligação por email ou devolve-a uma só vez ao administrador.</summary>
public sealed class BetaInviteService(IBetaAccessStore store, IBetaAccessGate gate, string publicOrigin)
{
    private readonly Uri _origin = ValidateOrigin(publicOrigin);

    public const int CodeLength = 43;

    public static bool IsWellFormedCode(string? code) => code is { Length: CodeLength }
        && code.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    public static byte[] HashCode(string code) => SHA256.HashData(Encoding.ASCII.GetBytes(code));

    /// <param name="inviteId">Identificador escolhido pelo cliente (chave de idempotência): repetir o pedido nunca cria um segundo convite.</param>
    public async Task<InviteCreation> CreateAsync(Guid inviteId, string? label, string? email, InviteDelivery delivery,
        AdminActionContext actor, Guid? replaces, CancellationToken cancellationToken)
    {
        var normalizedLabel = NormalizeLabel(label);
        var normalizedEmail = delivery == InviteDelivery.Email ? AccountEmail.Normalize(email) : null;
        if (inviteId == Guid.Empty || (delivery == InviteDelivery.Email && normalizedEmail is null))
            throw new ArgumentException("The invitation request is invalid.");
        if (!await gate.RegistrationOpenAsync(cancellationToken).ConfigureAwait(false))
            return new InviteCreation(InviteCreateOutcome.EmergencyStop, inviteId, null);

        var raw = RandomNumberGenerator.GetBytes(32);
        var code = Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        CryptographicOperations.ZeroMemory(raw);
        var hash = HashCode(code);
        try
        {
            var link = new UriBuilder(_origin) { Path = "/vault", Query = "", Fragment = $"invite={code}" }.Uri.ToString();
            TransactionalEmail? message = null;
            if (normalizedEmail is not null)
            {
                var template = PocketVaultEmailCopy.Render(AccountEmailKind.BetaInvite, EmailLanguages.Fallback, link, BetaAccessOptions.InviteLifetime);
                message = new TransactionalEmail(normalizedEmail, template.Subject, template.TextBody, template.HtmlBody, template.IncludeBrandLogo);
            }
            var outcome = await store.CreateInviteAsync(inviteId, hash, normalizedLabel, actor, actor.Now.Add(BetaAccessOptions.InviteLifetime),
                message, replaces, cancellationToken).ConfigureAwait(false);
            return new InviteCreation(outcome, inviteId, outcome == InviteCreateOutcome.Created && delivery == InviteDelivery.Link ? link : null);
        }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    public Task<bool> RevokeAsync(Guid inviteId, AdminActionContext actor, CancellationToken cancellationToken) =>
        inviteId == Guid.Empty ? Task.FromResult(false) : store.RevokeInviteAsync(inviteId, actor, cancellationToken);

    public static string? NormalizeLabel(string? label)
    {
        var text = label?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > BetaAccessOptions.MaximumLabelLength || text.Any(char.IsControl))
            throw new ArgumentException("The invitation label is invalid.");
        return text;
    }

    private static Uri ValidateOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, "pocketvault.pt", StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo) || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidOperationException("The invitation public origin must use the PocketVault HTTPS origin.");
        return uri;
    }
}
