// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Cria identidades independentes para uma operação local e para o retry remoto.</summary>
internal static class SyncIntentFactory
{
    public static SyncOutboxItem Create(VaultRecordType recordType, SyncOperationKind operationKind,
        Guid recordId, long? expectedRevision, long revision, byte[]? envelope) =>
        new(NewId(), recordType, operationKind, recordId, expectedRevision, revision, envelope,
            NewId(), DateTimeOffset.UtcNow);

    private static Guid NewId()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        return new Guid(bytes, bigEndian: true);
    }
}
