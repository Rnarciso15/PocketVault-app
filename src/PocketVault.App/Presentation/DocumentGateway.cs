// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Documents;
using System.IO;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>O sítio onde o utilizador escolhe ficheiros. Nenhum teste pode conduzir um destes.</summary>
public interface IDocumentFilePicker
{
    /// <summary>Um ficheiro para importar, ou null se desistir.</summary>
    string? PickToImport(string title);

    string? PickProfilePhoto() => PickToImport(Loc.Get("DocumentGateway_EscolherFotografiaDePerfil"));

    /// <summary>Onde gravar a exportação, ou null se desistir.</summary>
    string? PickExportDestination(string suggestedName);
}

/// <summary>O que a página de documentos precisa do cofre, e nada mais. Interface para a exercitar sem pen, Argon2id nem ficheiros reais.</summary>
public interface IDocumentGateway
{
    bool IsActivated { get; }

    /// <summary>Sobe o cofre para o esquema dos documentos. Uma vez, e com password.</summary>
    Task ActivateAsync(string masterPassword, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentListItem>> ListAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentListItem>> ListForEntryAsync(Guid entryId, CancellationToken cancellationToken = default);
    Task<DocumentMetadata> ImportForEntryAsync(Guid entryId, string path, IProgress<long>? progress, CancellationToken cancellationToken = default);
    Task<DocumentMetadata> LinkToEntryAsync(DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default);
    Task<DocumentMetadata> UnlinkFromEntryAsync(DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default);

    Task<DocumentMetadata> ImportAsync(string path, IProgress<long>? progress, CancellationToken cancellationToken = default);

    Task<DocumentMetadata> ReplaceAsync(DocumentMetadata document, string path, IProgress<long>? progress, CancellationToken cancellationToken = default);

    /// <summary>Altera apenas metadados cifrados; nunca volta a ler nem a escrever o conteúdo.</summary>
    Task<DocumentMetadata> UpdateAsync(DocumentMetadata document, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    Task ExportAsync(DocumentMetadata document, string destination, bool overwrite, IProgress<long>? progress, CancellationToken cancellationToken = default);

    /// <summary>Decifra para o fluxo dado. Serve a pré-visualização, que não quer ficheiros.</summary>
    Task ReadContentAsync(DocumentMetadata document, Stream destination, IProgress<long>? progress, CancellationToken cancellationToken = default);

    /// <summary>Materializa uma cópia temporária local em claro e entrega-a ao Windows.</summary>
    Task<TemporaryOpening> OpenOutsideAsync(DocumentMetadata document, CancellationToken cancellationToken = default);

    /// <summary>As cópias temporárias que ainda não se conseguiram apagar.</summary>
    IReadOnlyList<TemporaryOpening> PendingOpenings { get; }

    /// <summary>Tenta apagar as cópias temporárias. Idempotente, e um ficheiro em uso não é erro.</summary>
    TemporaryOpenSweep SweepTemporaryOpenings();

    /// <summary>Recupera o espaço dos `.pvdoc` órfãos. Uma vez por sessão, em segundo plano.</summary>
    Task<DocumentSweepReport> SweepOrphansAsync(CancellationToken cancellationToken = default);

    Task<DocumentDeletion> DeleteAsync(DocumentMetadata document, CancellationToken cancellationToken = default);
}

/// <summary>A ligação ao cofre real: abre o ficheiro, mede-o e passa-o em fluxo. O limite de 250 MB é verificado aqui, pelo tamanho declarado, antes de abrir o ficheiro.</summary>
public sealed class VaultDocumentGateway : IDocumentGateway
{
    private readonly SessionDocumentService _documents;
    private readonly ITemporaryOpenStore _temporary;
    private readonly IExternalFileLauncher _launcher;
    private readonly Func<IVaultSession?> _session;
    private bool _activated;

    public VaultDocumentGateway(SessionDocumentService documents, ITemporaryOpenStore temporary,
        IExternalFileLauncher launcher, Func<IVaultSession?> session)
    {
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));
        _temporary = temporary ?? throw new ArgumentNullException(nameof(temporary));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    /// <summary>O que se sabia da última vez que se olhou. Síncrona porque a interface a liga; vem da última listagem, que passou pela porta da sessão.</summary>
    public bool IsActivated => _activated;

    public async Task ActivateAsync(string masterPassword, CancellationToken cancellationToken = default)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(masterPassword);
        try
        {
            await _documents.ActivateAsync(Require(), bytes, cancellationToken).ConfigureAwait(true);
            _activated = true;
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    public async Task<IReadOnlyList<DocumentListItem>> ListAsync(CancellationToken cancellationToken = default)
    {
        var session = Require();
        _activated = await _documents.IsActivatedAsync(session, cancellationToken).ConfigureAwait(true);
        return _activated ? await _documents.ListAsync(session, cancellationToken).ConfigureAwait(true) : [];
    }

    public async Task<DocumentMetadata> ImportAsync(string path, IProgress<long>? progress, CancellationToken cancellationToken = default)
        => await ImportCoreAsync(path, [], progress, cancellationToken);

    public async Task<IReadOnlyList<DocumentListItem>> ListForEntryAsync(Guid entryId, CancellationToken cancellationToken = default)
    {
        RequireEntryId(entryId);
        return (await ListAsync(cancellationToken)).Where(item => item.Document.Links.Contains(entryId)).ToArray();
    }

    public Task<DocumentMetadata> ImportForEntryAsync(Guid entryId, string path, IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        RequireEntryId(entryId);
        return ImportCoreAsync(path, [entryId], progress, cancellationToken);
    }

    public Task<DocumentMetadata> LinkToEntryAsync(DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default)
    {
        RequireEntryId(entryId);
        ArgumentNullException.ThrowIfNull(document);
        return _documents.UpdateAsync(Require(), document with { LinkedEntryIds = document.Links.Append(entryId).Distinct().ToArray() }, cancellationToken);
    }

    public Task<DocumentMetadata> UnlinkFromEntryAsync(DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default)
    {
        RequireEntryId(entryId);
        ArgumentNullException.ThrowIfNull(document);
        return _documents.UpdateAsync(Require(), document with { LinkedEntryIds = document.Links.Where(id => id != entryId).ToArray() }, cancellationToken);
    }

    private static void RequireEntryId(Guid entryId)
    {
        if (entryId == Guid.Empty) throw new ArgumentException("A password tem de estar guardada.", nameof(entryId));
    }

    private async Task<DocumentMetadata> ImportCoreAsync(string path, IReadOnlyList<Guid> linkedEntryIds, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        var file = Measure(path);
        var content = Open(path);
        await using (content.ConfigureAwait(false))
            return await _documents.ImportAsync(Require(),
                new DocumentImportRequest(file.Name, MediaTypes.For(file.Name), LinkedEntryIds: linkedEntryIds), content, file.Length, progress, cancellationToken)
                .ConfigureAwait(true);
    }

    public async Task<DocumentMetadata> ReplaceAsync(DocumentMetadata document, string path, IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        var file = Measure(path);
        var content = Open(path);
        await using (content.ConfigureAwait(false))
            return await _documents.ReplaceContentAsync(Require(), document, content, file.Length, progress, cancellationToken).ConfigureAwait(true);
    }

    public Task<DocumentMetadata> UpdateAsync(DocumentMetadata document, CancellationToken cancellationToken = default) =>
        _documents.UpdateAsync(Require(), document, cancellationToken);

    public Task ExportAsync(DocumentMetadata document, string destination, bool overwrite, IProgress<long>? progress, CancellationToken cancellationToken = default) =>
        _documents.ExportAsync(Require(), document, destination, overwrite, progress, cancellationToken);

    public Task ReadContentAsync(DocumentMetadata document, Stream destination, IProgress<long>? progress, CancellationToken cancellationToken = default) =>
        _documents.ReadContentAsync(Require(), document, destination, progress, cancellationToken);

    public Task<DocumentDeletion> DeleteAsync(DocumentMetadata document, CancellationToken cancellationToken = default) =>
        _documents.DeleteAsync(Require(), document.DocumentId, document.Revision, cancellationToken);

    public IReadOnlyList<TemporaryOpening> PendingOpenings => _temporary.Pending;

    public TemporaryOpenSweep SweepTemporaryOpenings() => _temporary.Sweep();

    public Task<DocumentSweepReport> SweepOrphansAsync(CancellationToken cancellationToken = default) =>
        _documents.SweepOrphansAsync(Require(), cancellationToken);

    /// <summary>Decifra para uma cópia temporária local protegida por ACL e pede ao Windows que a abra. A recusa por tipo também acontece aqui: é o último sítio antes do <c>ShellExecute</c>.</summary>
    public async Task<TemporaryOpening> OpenOutsideAsync(DocumentMetadata document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var refusal = ShellExecutePolicy.Classify(document.FileName);
        if (refusal != ShellExecuteRefusal.None) throw new ShellExecuteRefusedException(document.FileName, refusal);

        var session = Require();
        var opening = await _temporary.MaterialiseAsync(document.FileName,
            (destination, token) => _documents.ReadContentAsync(session, document, destination, null, token),
            cancellationToken).ConfigureAwait(true);

        try { _launcher.Open(opening.Path); }
        catch
        {
            _temporary.Sweep();
            throw;
        }
        return opening;
    }

    private static FileInfo Measure(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("O ficheiro escolhido já não existe.", path);
        if (file.Length > DocumentPolicy.MaximumBytes)
            throw new DocumentTooLargeException(file.Name, file.Length);
        return file;
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private IVaultSession Require() => _session() ?? throw new VaultLockedException();
}

/// <summary>O ficheiro escolhido é maior do que o limite da V1.</summary>
public sealed class DocumentTooLargeException : Exception
{
    public DocumentTooLargeException(string fileName, long bytes)
        : base(Loc.Get("DocumentGateway_0Tem1MBE", fileName, bytes / (1024 * 1024), DocumentPolicy.MaximumBytes / (1024 * 1024)))
    {
        FileName = fileName;
        Bytes = bytes;
    }

    public string FileName { get; }
    public long Bytes { get; }
}

/// <summary>O tipo de conteúdo, adivinhado pela extensão e não pelo conteúdo, de propósito: ler bytes seria abrir o ficheiro antes de o utilizador confirmar. Serve só para ícone e nome sugerido.</summary>
internal static class MediaTypes
{
    public static string For(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".txt" or ".md" => "text/plain",
        ".csv" => "text/csv",
        ".json" => "application/json",
        ".xml" => "application/xml",
        ".zip" => "application/zip",
        ".doc" or ".docx" => "application/msword",
        ".xls" or ".xlsx" => "application/vnd.ms-excel",
        _ => "application/octet-stream"
    };
}

/// <summary>Entregar um ficheiro ao Windows. Fronteira do sistema operativo, e por isso uma interface.</summary>
public interface IExternalFileLauncher
{
    void Open(string path);
}

/// <summary>O PocketVault não abre isto pelo Windows, e diz porquê.</summary>
public sealed class ShellExecuteRefusedException : Exception
{
    public ShellExecuteRefusedException(string fileName, ShellExecuteRefusal refusal)
        : base(Loc.Get("DocumentGateway_0NaoPodeSerAberto", fileName, ShellExecuteExplanation.For(refusal)))
    {
        FileName = fileName;
        Refusal = refusal;
    }

    public string FileName { get; }
    public ShellExecuteRefusal Refusal { get; }
}
