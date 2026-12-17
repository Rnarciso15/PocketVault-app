// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.App.Presentation;

public sealed partial class DocumentsViewModel
{
    private DocumentPreview _preview = DocumentPreview.None;

    private CancellationTokenSource? _previewCancellation;

    /// <summary>
    /// A imagem do documento selecionado, se for uma imagem e couber.
    /// </summary>
    /// <remarks>
    /// Decifrada para memória e nunca para ficheiro. Trocar de seleção cancela a leitura em
    /// curso: sem isso, escolher três documentos seguidos deixaria três decifras a correr, e a
    /// que acabasse por último venceria — que pode ser a do documento que já não está escolhido.
    /// </remarks>
    public DocumentPreview Preview
    {
        get => _preview;
        private set { Set(ref _preview, value); Changed(nameof(HasPreview)); Changed(nameof(HasPreviewMessage)); }
    }

    public bool HasPreview => _preview.HasImage;

    public bool HasPreviewMessage => !string.IsNullOrEmpty(_preview.Message);

    private async Task LoadPreviewAsync(DocumentListItem? item)
    {
        var previous = Interlocked.Exchange(ref _previewCancellation, null);
        previous?.Cancel();
        previous?.Dispose();

        if (item is null) { Preview = DocumentPreview.None; return; }
        if (!DocumentPreviewLoader.IsPreviewable(item.MediaType) || !item.IsUsable)
        {
            Preview = await DocumentPreviewLoader.LoadAsync(_gateway, item, CancellationToken.None);
            return;
        }

        var cancellation = new CancellationTokenSource();
        _previewCancellation = cancellation;
        Preview = new DocumentPreview(PreviewState.Loading);
        try
        {
            var preview = await DocumentPreviewLoader.LoadAsync(_gateway, item, cancellation.Token);
            if (!cancellation.IsCancellationRequested && ReferenceEquals(Selected, item)) Preview = preview;
        }
        catch (OperationCanceledException) { }
        catch (VaultLockedException) { Preview = DocumentPreview.None; }
        finally
        {
            if (Interlocked.CompareExchange(ref _previewCancellation, null, cancellation) == cancellation) cancellation.Dispose();
        }
    }
}
