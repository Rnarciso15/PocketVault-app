// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

public enum PreviewState
{
    /// <summary>Não há nada selecionado, ou ainda ninguém pediu.</summary>
    None = 0,
    Loading = 1,
    Ready = 2,

    /// <summary>Não é um tipo que se saiba desenhar. Exportar ou abrir fora continuam a servir.</summary>
    Unsupported = 3,

    /// <summary>Grande de mais para se pré-visualizar sem custo desproporcionado.</summary>
    TooLarge = 4,

    /// <summary>O ficheiro não abre: falta, está truncado, ou não autentica.</summary>
    Unreadable = 5,

    /// <summary>Abre e decifra, mas o que lá está dentro não é uma imagem válida.</summary>
    NotAnImage = 6
}

public sealed record DocumentPreview(PreviewState State, ImageSource? Image = null, string? Message = null)
{
    public static readonly DocumentPreview None = new(PreviewState.None);
    public bool HasImage => Image is not null;
}

/// <summary>
/// Desenha uma imagem guardada no cofre sem a pôr em disco: decifra para um <c>MemoryStream</c> sobre um array nosso,
/// zerado depois de o bitmap copiar os píxeis. Antes verificam-se o tamanho do ficheiro e as dimensões declaradas nos
/// metadados (um PNG pequeno pode anunciar 60 000 x 60 000 píxeis). Um tipo não suportado diz-se no estado, para a
/// interface oferecer exportar ou abrir fora.
/// </summary>
public static class DocumentPreviewLoader
{
    /// <summary>O maior documento que se decifra para mostrar; alinhado com o aviso de importação.</summary>
    public const long MaximumPreviewBytes = DocumentPolicy.WarnAboveBytes;

    /// <summary>Acima disto, a imagem não se desenha: é uma bomba de descompressão ou perto.</summary>
    public const long MaximumPixels = 40L * 1000 * 1000;

    /// <summary>O maior lado que se decodifica. O resto é reduzido à entrada, não depois.</summary>
    public const int MaximumSide = 2048;

    private static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "image/bmp", "image/webp", "image/tiff"
    };

    public static bool IsPreviewable(string? mediaType) => mediaType is not null && Supported.Contains(mediaType);

    public static async Task<DocumentPreview> LoadAsync(IDocumentGateway gateway, DocumentListItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(item);

        if (!item.IsUsable)
            return new DocumentPreview(PreviewState.Unreadable, Message: Unusable(item));
        if (!IsPreviewable(item.MediaType))
            return new DocumentPreview(PreviewState.Unsupported, Message: Loc.Get("DocumentPreview_EsteTipoDeFicheiroNao"));
        if (item.SizeBytes > MaximumPreviewBytes)
            return new DocumentPreview(PreviewState.TooLarge,
                Message: Loc.Get("DocumentPreview_APreVisualizacaoVaiAte", MaximumPreviewBytes / (1024 * 1024), item.SizeBytes / (1024 * 1024)));

        // O array é nosso, tem o tamanho exato, e é zerado no fim. Um `MemoryStream` sem buffer
        // próprio cresceria por duplicação e deixaria cópias do conteúdo em claro espalhadas pelo
        // heap, sem nenhuma delas ao nosso alcance.
        var buffer = new byte[item.SizeBytes];
        try
        {
            // `publiclyVisible` para que este array seja o único que existe: quem escreve pode
            // escrever nele em vez de o fluxo guardar uma cópia própria, e a limpeza no fim
            // alcança tudo o que houve. É também o que torna a limpeza verificável.
            using (var destination = new MemoryStream(buffer, 0, buffer.Length, writable: true, publiclyVisible: true))
            {
                await gateway.ReadContentAsync(item.Document, destination, null, cancellationToken).ConfigureAwait(true);
                if (destination.Position != item.SizeBytes)
                    return new DocumentPreview(PreviewState.Unreadable, Message: Loc.Get("DocumentPreview_OConteudoLidoNaoTem"));
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Decode(buffer);
        }
        catch (OperationCanceledException) { throw; }
        catch (DocumentInconsistencyException inconsistency) { return new DocumentPreview(PreviewState.Unreadable, Message: inconsistency.Message); }
        catch (VaultAuthenticationException) { return new DocumentPreview(PreviewState.Unreadable, Message: Loc.Get("DocumentPreview_OConteudoDesteDocumentoNao")); }
        catch (VaultFormatException) { return new DocumentPreview(PreviewState.Unreadable, Message: Loc.Get("DocumentPreview_OFicheiroDesteDocumentoNao")); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new DocumentPreview(PreviewState.Unreadable, Message: Loc.Get("DocumentPreview_NaoFoiPossivelLerO"));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    /// <summary>Decodifica a partir de memória, com as dimensões conferidas antes (primeira passagem só com cabeçalhos: <c>DelayCreation</c> e <c>BitmapCacheOption.None</c>).</summary>
    private static DocumentPreview Decode(byte[] bytes)
    {
        try
        {
            int width, height;
            using (var probe = new MemoryStream(bytes, writable: false))
            {
                var decoder = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                if (decoder.Frames.Count == 0)
                    return new DocumentPreview(PreviewState.NotAnImage, Message: Loc.Get("DocumentPreview_EsteFicheiroNaoContemNenhuma"));
                width = decoder.Frames[0].PixelWidth;
                height = decoder.Frames[0].PixelHeight;
            }

            if (width <= 0 || height <= 0)
                return new DocumentPreview(PreviewState.NotAnImage, Message: Loc.Get("DocumentPreview_EsteFicheiroNaoContemNenhuma"));
            if ((long)width * height > MaximumPixels)
                return new DocumentPreview(PreviewState.TooLarge,
                    Message: Loc.Get("DocumentPreview_AImagemDeclara01", width, height));

            var image = new BitmapImage();
            using (var source = new MemoryStream(bytes, writable: false))
            {
                image.BeginInit();
                image.StreamSource = source;
                // OnLoad copia os píxeis agora: o fluxo pode fechar já, e é isso que permite
                // zerar o array em vez de o deixar preso ao bitmap.
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (width >= height) image.DecodePixelWidth = Math.Min(width, MaximumSide);
                else image.DecodePixelHeight = Math.Min(height, MaximumSide);
                image.EndInit();
            }
            image.Freeze();
            return new DocumentPreview(PreviewState.Ready, image);
        }
        catch (NotSupportedException) { return new DocumentPreview(PreviewState.NotAnImage, Message: Loc.Get("DocumentPreview_EsteFicheiroNaoEUma")); }
        catch (FileFormatException) { return new DocumentPreview(PreviewState.NotAnImage, Message: Loc.Get("DocumentPreview_AImagemEstaDanificada")); }
        catch (ArgumentException) { return new DocumentPreview(PreviewState.NotAnImage, Message: Loc.Get("DocumentPreview_AImagemEstaDanificada")); }
        catch (OverflowException) { return new DocumentPreview(PreviewState.TooLarge, Message: Loc.Get("DocumentPreview_AImagemEGrandeDe")); }
        catch (OutOfMemoryException) { return new DocumentPreview(PreviewState.TooLarge, Message: Loc.Get("DocumentPreview_AImagemEGrandeDe")); }
    }

    private static string Unusable(DocumentListItem item) => item.Availability switch
    {
        DocumentAvailability.Missing => Loc.Get("DocumentPreview_OFicheiroDesteDocumentoNao2"),
        DocumentAvailability.Truncated => Loc.Get("DocumentPreview_OFicheiroDesteDocumentoEsta"),
        _ => Loc.Get("DocumentPreview_OFicheiroDesteDocumentoNao3")
    };
}
