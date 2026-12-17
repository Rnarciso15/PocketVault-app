// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Regista uma instalação e guarda o bearer exclusivamente no envelope privado do cofre.</summary>
/// <remarks>
/// A rede não decorre sob o portão da VEK: primeiro lê apenas a identidade pública do cofre,
/// depois do pedido voltar entra novamente no portão para persistir o bearer. Se houver lock
/// entre os dois momentos, a resposta é limpa e não é guardada.
/// <para>
/// O pedido é autorizado pela <b>ligação da conta do Desktop</b> (token de dispositivo, ADR-0062): sem ligação válida neste
/// computador não há pedido de rede (<see cref="SyncAccountLinkRequiredException"/>). O Desktop nunca recebe email nem
/// password da conta; o único dado escrito pelo utilizador é o código TOTP. Se o servidor recusar a ligação, volta a confirmá-la
/// (o que retira a credencial local se estiver revogada) para o aviso de renovação aparecer.
/// </para>
/// </remarks>
public sealed class DesktopSyncRegistrationService(VaultSyncCredentialStore credentials,
    Func<CancellationToken, Task<DesktopAccountCredential?>> getAccountCredential,
    Func<CancellationToken, Task>? recheckAccountLink = null)
{
    private readonly VaultSyncCredentialStore _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));

    public async Task RegisterAsync(IVaultSession session, IDesktopSyncRegistrationGateway gateway,
        string displayName, string code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        var ownedSession = session as VaultSession
            ?? throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        var vaultId = await ownedSession.RunWithAccessAsync(
            (access, _) => Task.FromResult(access.Header.VaultId), cancellationToken).ConfigureAwait(false);
        var clientId = NewClientId();
        var link = await getAccountCredential(cancellationToken).ConfigureAwait(false)
            ?? throw new SyncAccountLinkRequiredException();
        var request = new DesktopSyncRegistrationRequest(vaultId, clientId, displayName.Trim(), code, link.AccessToken);
        request.Validate();

        DesktopSyncRegistration registration;
        try { registration = await gateway.RegisterAsync(request, cancellationToken).ConfigureAwait(false); }
        catch (SyncAccountLinkRejectedException)
        {
            await RecheckAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (IsUncertainRegistrationFailure(exception))
        {
            // O pedido saiu e a resposta não chegou: o servidor pode ter criado o cliente e o TOTP (de uso único) pode estar gasto.
            // Tenta retirar o cliente órfão (o ClientId é nosso) e diz ao utilizador que o resultado é incerto.
            await CleanUpOrphanAsync(gateway, request.ClientId, link.AccessToken).ConfigureAwait(false);
            if (exception is OperationCanceledException) throw;
            throw new SyncRegistrationOutcomeUnknownException();
        }
        using var ownedRegistration = registration;
        if (ownedRegistration.ClientId != request.ClientId)
        {
            await CleanUpOrphanAsync(gateway, ownedRegistration.ClientId, link.AccessToken).ConfigureAwait(false);
            throw new SyncRegistrationProtocolException();
        }

        try
        {
            await ownedSession.RunWithAccessAsync(async (access, token) =>
            {
                if (access.Header.VaultId != vaultId) throw new VaultLockedException();
                var vaultKey = access.VaultKey.ToArray();
                try
                {
                    await _credentials.SaveAsync(access.Header, vaultKey, ownedRegistration.Token, ownedRegistration.ClientId,
                        ownedRegistration.ExpiresUtc, token).ConfigureAwait(false);
                }
                finally { CryptographicOperations.ZeroMemory(vaultKey); }
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            // O servidor já criou o cliente e o código foi gasto, mas a ligação não ficou guardada aqui (cofre bloqueado a meio,
            // disco). O bearer recebido é limpo pelo `using`; o cliente órfão ocupava uma vaga, por isso tenta retirá-lo.
            await CleanUpOrphanAsync(gateway, ownedRegistration.ClientId, link.AccessToken).ConfigureAwait(false);
            if (exception is OperationCanceledException) throw;
            throw new SyncRegistrationNotSavedException();
        }
    }

    /// <summary>Recusas definitivas, erros de validação local e falhas fatais não deixam cliente órfão nem incerteza sobre o TOTP.</summary>
    private static bool IsUncertainRegistrationFailure(Exception exception) =>
        exception is not (ISyncRegistrationRefusal or ArgumentException or VaultLockedException) && IsRecoverable(exception);

    private static bool IsRecoverable(Exception exception) =>
        exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    // Melhor esforço, com tempo-limite próprio (o pedido do utilizador pode já estar cancelado) e sem nunca mascarar o erro principal.
    // Nada do que falha aqui — endereços, tokens, mensagens — é registado.
    private static async Task CleanUpOrphanAsync(IDesktopSyncRegistrationGateway gateway, Guid clientId, string accountAccessToken)
    {
        if (gateway is not IDesktopSyncClientCleanupGateway cleanup) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await cleanup.RevokeClientAsync(clientId, accountAccessToken, timeout.Token).ConfigureAwait(false); }
        catch (Exception exception) when (IsRecoverable(exception)) { }
    }

    // Só confirma o estado local da ligação; nunca altera o resultado nem esconde o motivo original da recusa.
    private async Task RecheckAsync(CancellationToken cancellationToken)
    {
        if (recheckAccountLink is null) return;
        try { await recheckAccountLink(cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (exception is not OperationCanceledException) { }
    }

    private static Guid NewClientId() => new(RandomNumberGenerator.GetBytes(16), bigEndian: true);
}

