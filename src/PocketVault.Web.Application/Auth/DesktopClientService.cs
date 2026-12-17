// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

public enum DesktopClientRegistrationOutcome { Registered, Rejected, Locked, LimitReached }

public sealed record DesktopClientRegistration(DesktopClientRegistrationOutcome Outcome, string? Token,
    DesktopClientSession? Session);

/// <summary>
/// Regista um cliente de sincronização de uma instalação Desktop (ADR-0062, adenda de 2026-11-18). A <b>conta e o
/// dispositivo vêm sempre do token de dispositivo validado pelo servidor</b> (ligação da conta do Desktop: PKCE, 30 dias,
/// prova de email atual e conta ativa), nunca do pedido. Depois, <b>por esta ordem</b>: o cofre tem de pertencer a essa conta
/// (antes de qualquer TOTP, para um cofre alheio não gastar falhas) e o TOTP da <b>mesma</b> conta é o segundo fator
/// (o token de dispositivo vive num ficheiro DPAPI legível por qualquer processo do mesmo utilizador do Windows e não prova
/// a posse atual do segundo fator; esta credencial dá acesso de escrita à réplica cifrada). Um TOTP anónimo nunca escolhe a
/// conta. Não conhece HTTP; recebe a origem como chave opaca.
/// </summary>
public sealed class DesktopClientService(TotpAccountService totp, VaultAuthorizationService authorization,
    IDesktopClientStore clients, TotpOriginGuard originGuard)
{
    public async Task<DesktopClientRegistration> RegisterAsync(Guid accountId, Guid accountDeviceId, Guid vaultId, Guid clientId,
        string? displayName, string? code, CancellationToken cancellationToken, string origin = "unknown")
    {
        var name = displayName?.Trim();
        if (accountId == Guid.Empty || accountDeviceId == Guid.Empty || vaultId == Guid.Empty || clientId == Guid.Empty
            || string.IsNullOrEmpty(name)
            || name.Length > DesktopClientPolicy.MaximumDisplayNameLength || name.Any(char.IsControl))
            return Rejected();

        // 1) O cofre pertence à conta do token ANTES de qualquer tentativa de TOTP: um cofre alheio não gasta falhas da conta.
        if (!await authorization.RequiresOwnerAsync(accountId, vaultId, cancellationToken).ConfigureAwait(false))
            return RejectedAfterDummy(code);

        // 2) Falhas por origem+conta antes de tocar no contador da conta.
        if (originGuard.IsBlocked(origin, accountId))
            return new DesktopClientRegistration(DesktopClientRegistrationOutcome.Locked, null, null);
        var authentication = await totp.AuthenticateAccountAsync(accountId, code, cancellationToken).ConfigureAwait(false);
        if (authentication.Outcome == TotpSignInOutcome.Locked)
            return new DesktopClientRegistration(DesktopClientRegistrationOutcome.Locked, null, null);
        if (authentication.Outcome != TotpSignInOutcome.Signed || authentication.AccountId != accountId)
        {
            originGuard.RecordFailure(origin, accountId);
            return Rejected();
        }
        originGuard.Reset(origin, accountId);

        (string Token, DesktopClientSession Session)? created;
        try
        {
            // O dispositivo é o do token: o armazém confirma que continua válido na mesma transação da emissão.
            created = await clients.CreateAsync(accountId, vaultId, clientId, name,
                cancellationToken, accountDeviceId);
        }
        catch (DesktopClientLimitReachedException)
        {
            return new DesktopClientRegistration(DesktopClientRegistrationOutcome.LimitReached, null, null);
        }
        return created is null
            ? Rejected()
            : new DesktopClientRegistration(DesktopClientRegistrationOutcome.Registered, created.Value.Token,
                created.Value.Session);
    }

    // Recusa sem revelar se foi o cofre ou o código; gasta o trabalho de um TOTP para não ser mais rápida.
    private static DesktopClientRegistration RejectedAfterDummy(string? code)
    {
        _ = TotpVerification.FindMatchingStep(System.Security.Cryptography.RandomNumberGenerator.GetBytes(20), code, 0);
        return Rejected();
    }

    private static DesktopClientRegistration Rejected() =>
        new(DesktopClientRegistrationOutcome.Rejected, null, null);
}
