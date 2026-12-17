// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;

namespace PocketVault.Core.Vaults;

/// <summary>
/// O que só é lido depois do cofre abrir, e que por isso não tem de estar em claro na pen.
/// </summary>
/// <remarks>
/// O bloco `vault_security.metadata` é JSON legível no disco, pelo que a forma do TOTP e os nomes
/// das chaves FIDO (que revelariam o segundo fator) ficam aqui, cifrados. Fora ficam o salt de
/// recuperação (necessário antes da chave) e a geração.
/// </remarks>
public sealed record VaultPrivateMetadata(
    TotpParameters? Totp = null,
    IReadOnlyList<FidoFactorRecord>? FidoFactors = null,
    AutoLockSettings? AutoLock = null,
    VaultRestoreHealth? RestoreHealth = null,
    VaultSyncCredential? DesktopSyncCredential = null,
    bool RequiresTotpReenrollment = false)
{
    public static VaultPrivateMetadata Empty { get; } = new();

    public IReadOnlyList<FidoFactorRecord> Factors => FidoFactors ?? [];
}

/// <summary>Credencial opaca emitida pelo servidor para o cliente Desktop.</summary>
/// <remarks>Token em bytes UTF-8 para o consumidor o limpar; só vive no envelope privado e nunca vai para logs ou erros.</remarks>
public sealed record VaultSyncCredential(byte[] Token, Guid ClientId, DateTimeOffset ExpiresUtc)
{
    public const int MaxTokenBytes = 512;

    public void Validate()
    {
        if (Token is null || Token.Length is 0 or > MaxTokenBytes)
            throw new ArgumentException("A credencial de sincronização tem um tamanho inválido.", nameof(Token));
        if (Token.Any(value => value is < 0x21 or > 0x7E))
            throw new ArgumentException("A credencial de sincronização tem um formato inválido.", nameof(Token));
        if (ClientId == Guid.Empty)
            throw new ArgumentException("A credencial de sincronização não tem cliente.", nameof(ClientId));
        if (ExpiresUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("A expiração da credencial deve estar em UTC.", nameof(ExpiresUtc));
    }
}

/// <summary>
/// A marca de que este cofre veio de um restauro incompleto.
/// </summary>
/// <remarks>
/// Vive no envelope privado: viaja com o cofre, é cifrada e só se vê depois de desbloquear.
/// É escrita na base de dados <b>preparada</b>, antes da troca (último passo irreversível).
/// Ao desbloquear é <b>recalculada</b>; uma entrada só sai quando o conteúdo aparece ou o
/// documento deixa de existir. Não há «dispensar».
/// </remarks>
public sealed record VaultRestoreHealth(
    Guid BackupId,
    DateTimeOffset RestoredUtc,
    IReadOnlyList<MissingDocument> Missing)
{
    public IReadOnlyList<MissingDocument> MissingDocuments => Missing ?? [];
    public bool IsResolved => MissingDocuments.Count == 0;
}

/// <summary>Um documento que o cofre refere e que o restauro não trouxe.</summary>
public sealed record MissingDocument(Guid DocumentId, Guid ContentId, string FileName, long SizeBytes);
