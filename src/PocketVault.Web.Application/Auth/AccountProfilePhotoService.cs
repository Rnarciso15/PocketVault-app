// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Web.Application.Auth;

public sealed class AccountProfilePhotoService(IAccountProfilePhotoProcessor processor, IAccountProfilePhotoStore store)
{
    public Task<byte[]?> ReadAsync(Guid accountId, CancellationToken cancellationToken) => store.ReadAsync(accountId, cancellationToken);

    public async Task<bool> ReplaceAsync(Guid accountId, Stream source, CancellationToken cancellationToken)
    {
        var photo = await processor.ProcessAsync(source, cancellationToken).ConfigureAwait(false);
        try { return await store.ReplaceAsync(accountId, photo, cancellationToken).ConfigureAwait(false); }
        finally { CryptographicOperations.ZeroMemory(photo); }
    }

    public Task RemoveAsync(Guid accountId, CancellationToken cancellationToken) => store.RemoveAsync(accountId, cancellationToken);
}
