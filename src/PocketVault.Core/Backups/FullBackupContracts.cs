// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Core.Backups;

/// <summary>
/// Os tetos do contentor, verificados <b>antes</b> de qualquer alocação guiada pelo ficheiro.
/// </summary>
/// <remarks>Um comprimento lido do ficheiro é um pedido de memória de quem o escreveu: sem teto, um campo hostil derruba o programa antes de validar.</remarks>
public static class FullBackupLimits
{
    /// <summary>Um manifesto com dez mil documentos ocupa cerca de 2,5 MB; isto é o triplo.</summary>
    public const int MaximumManifestBytes = 8 * 1024 * 1024;

    /// <summary>Dez mil documentos e uma base de dados.</summary>
    public const int MaximumMembers = 10_001;

    /// <summary>O maior `vault.db` aceite (os documentos vivem fora da base de dados).</summary>
    public const long MaximumDatabaseBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Um documento cifrado nunca é maior do que o limite de política mais a moldura.</summary>
    public const long MaximumDocumentMemberBytes = DocumentPolicy.MaximumBytes + (16L * 1024 * 1024);

    /// <summary>O contentor inteiro. Acima disto não é um backup, é outra coisa.</summary>
    public const long MaximumTotalBytes = 64L * 1024 * 1024 * 1024;

    /// <summary>Folga exigida no destino, para além do que o backup ocupa.</summary>
    public const long FreeSpaceHeadroomBytes = 32L * 1024 * 1024;
}

public enum FullBackupMemberKind
{
    Database = 1,
    Document = 2
}

/// <summary>Uma linha do manifesto. Descreve um membro; não o autentica.</summary>
/// <remarks>
/// O manifesto é só um índice: a validação usa o comprimento e o SHA-256 calculados sobre os
/// membros. <see cref="Name"/> é informativo; o caminho de preparação sai do <see cref="ContentId"/>,
/// nunca de um nome vindo do ficheiro.
/// </remarks>
public sealed record FullBackupMember(
    FullBackupMemberKind Kind,
    string Name,
    long Bytes,
    byte[] Sha256,
    Guid DocumentId = default,
    Guid ContentId = default);

public sealed record FullBackupManifest(
    int FormatVersion,
    Guid BackupId,
    Guid VaultId,
    DateTimeOffset CreatedUtc,
    uint SchemaVersion,
    IReadOnlyList<FullBackupMember> Members)
{
    public FullBackupMember Database =>
        Members.FirstOrDefault(member => member.Kind == FullBackupMemberKind.Database)
        ?? throw new FullBackupFormatException("O backup não declara uma base de dados.");

    public IEnumerable<FullBackupMember> Documents =>
        Members.Where(member => member.Kind == FullBackupMemberKind.Document);
}

/// <summary>O ficheiro não é um `.pvbak-full` legível por esta versão.</summary>
public sealed class FullBackupFormatException : Exception
{
    public FullBackupFormatException(string message) : base(message) { }
    public FullBackupFormatException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Um registo cifrado da cópia não autentica ou não se lê: a cópia está danificada.
/// </summary>
/// <remarks>
/// Lançada pela validação do restauro antes de qualquer promoção. Expõe só o tipo e a posição do
/// registo, nunca conteúdo nem identificadores. Distinta de Master Password errada (essa falha no cabeçalho).
/// </remarks>
public sealed class BackupIntegrityException : Exception
{
    public BackupIntegrityException(string recordKind, int ordinal, Exception inner)
        : base($"A cópia de segurança está danificada: um registo do tipo «{recordKind}» (n.º {ordinal + 1} na leitura) não autentica.", inner)
    {
        RecordKind = recordKind;
        Ordinal = ordinal;
    }

    public string RecordKind { get; }
    public int Ordinal { get; }
}

/// <summary>O restauro parou antes de promover seja o que for.</summary>
/// <remarks>Faltarem documentos não é um erro mas uma pergunta ao utilizador; traz a lista exata.</remarks>
public sealed class RestoreRefusedException : Exception
{
    public RestoreRefusedException(string message, IReadOnlyList<MissingDocument>? missing = null)
        : base(message) => Missing = missing ?? [];

    public IReadOnlyList<MissingDocument> Missing { get; }
}

/// <summary>O que o restauro encontrou depois de preparar e validar, e antes de promover.</summary>
/// <param name="DocumentsToReclaim">
/// Conteúdos no dispositivo que o cofre restaurado não vai referenciar; contados antes de apagar, para se poder perguntar.
/// </param>
public sealed record RestorePlan(
    Guid BackupId,
    Guid VaultId,
    int DocumentsReferenced,
    int DocumentsStaged,
    int DocumentsAlreadyPresent,
    int DocumentsToReclaim,
    IReadOnlyList<MissingDocument> Missing,
    IReadOnlyList<Guid> NotReferenced)
{
    public bool IsComplete => Missing.Count == 0;
}

/// <summary>O que o restauro fez.</summary>
/// <param name="DocumentsReclaimed">
/// Ficheiros que o cofre restaurado deixou de referenciar e que saíram do dispositivo (o que foi importado depois da cópia).
/// </param>
public sealed record RestoreOutcome(
    Guid BackupId,
    int DocumentsPromoted,
    int DocumentsAlreadyPresent,
    int DocumentsNotReferenced,
    int DocumentsReclaimed,
    IReadOnlyList<MissingDocument> Missing,
    string? PreservedBackupName)
{
    public bool WasPartial => Missing.Count > 0;
}

public enum RestorePhase
{
    /// <summary>A escrever os membros ao lado do cofre vivo.</summary>
    Staging = 1,

    /// <summary>A decifrar e autenticar todos os blocos de todos os documentos.</summary>
    Verifying = 2
}

/// <summary>Progresso do restauro, por documento e por bloco (a verificação profunda decifra o acervo inteiro).</summary>
public sealed record RestoreProgress(
    RestorePhase Phase,
    long BytesDone,
    long BytesTotal,
    int DocumentsDone,
    int DocumentsTotal,
    string? CurrentDocument)
{
    public double Fraction => BytesTotal <= 0 ? 0 : Math.Clamp((double)BytesDone / BytesTotal, 0, 1);
}
