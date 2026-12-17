// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http.Headers;
using System.Text;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>Acrescenta a credencial bearer efémera a um pedido de sincronização.</summary>
/// <remarks>
/// Só o projecto Sync fala HTTP. O handler não aceita autorização nem cookies fornecidos pelo
/// chamador: cada pedido é autenticado exclusivamente pela credencial obtida para a sessão
/// desbloqueada. O valor que a API HTTP materializa no cabeçalho não é persistido nem registado.
/// </remarks>
public sealed class SyncBearerHandler(ISyncCredentialProvider credentials) : DelegatingHandler
{
    private readonly ISyncCredentialProvider _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Headers.Authorization is not null || request.Headers.Contains("Cookie"))
            throw new SyncTransportException("The sync request is not valid.");

        using var credential = await _credentials.AcquireAsync(cancellationToken).ConfigureAwait(false);
        if (credential is null) throw new SyncTransportException("The sync session is not authorised for this vault.");

        // HttpHeaders recebe texto; estes bytes já foram restringidos ao subconjunto ASCII pelo
        // contrato do cofre e a string vive só dentro deste pedido, nunca no armazenamento local.
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Encoding.ASCII.GetString(credential.Token.Span));
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
