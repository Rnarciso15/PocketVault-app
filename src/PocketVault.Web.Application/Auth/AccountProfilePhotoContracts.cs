// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

public interface IAccountProfilePhotoProcessor
{
    Task<byte[]> ProcessAsync(Stream source, CancellationToken cancellationToken);
}

public interface IAccountProfilePhotoStore
{
    Task<byte[]?> ReadAsync(Guid accountId, CancellationToken cancellationToken);
    Task<bool> ReplaceAsync(Guid accountId, byte[] photo, CancellationToken cancellationToken);
    Task RemoveAsync(Guid accountId, CancellationToken cancellationToken);
}

public sealed class AccountProfilePhotoRejectedException(string message) : Exception(message);
public sealed class AccountProfilePhotoBusyException() : Exception("O processamento de imagens está ocupado. Tenta novamente.");
