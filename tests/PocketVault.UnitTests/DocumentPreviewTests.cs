// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.App.Presentation;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;

namespace PocketVault.UnitTests;

/// <summary>
/// A pré-visualização de imagens: o que desenha, o que recusa, e o que nunca escreve.
/// </summary>
/// <remarks>
/// Nada vai para `%TEMP%`: o conteúdo vai para um array nosso, é decodificado a partir de memória e o array é zerado.
/// A decodificação recusa dimensões absurdas (um PNG de 2 KB pode anunciar 60 000 x 60 000 píxeis) antes de alocar.
/// </remarks>
public sealed class DocumentPreviewTests
{
    [Theory]
    [InlineData("image/png")]
    [InlineData("image/jpeg")]
    [InlineData("image/gif")]
    [InlineData("image/bmp")]
    public void TheSupportedImageTypesArePreviewable(string mediaType) =>
        Assert.True(DocumentPreviewLoader.IsPreviewable(mediaType));

    [Theory]
    [InlineData("application/pdf")]
    [InlineData("application/octet-stream")]
    [InlineData("text/plain")]
    [InlineData(null)]
    public void EverythingElseIsNot(string? mediaType) =>
        Assert.False(DocumentPreviewLoader.IsPreviewable(mediaType));

    [Fact]
    public async Task AnUnsupportedTypeSaysSoWithoutDecryptingAnything()
    {
        // O estado é claro para que a interface possa oferecer exportar ou abrir fora, em vez de
        // mostrar um quadrado vazio e deixar o utilizador a adivinhar.
        var gateway = new FakeGateway();
        var preview = await DocumentPreviewLoader.LoadAsync(gateway, Item("contrato.pdf", "application/pdf", 4096));

        Assert.Equal(PreviewState.Unsupported, preview.State);
        Assert.False(preview.HasImage);
        Assert.Equal(0, gateway.Reads);
    }

    [Fact]
    public async Task ADocumentTooBigIsRefusedBeforeItIsRead()
    {
        var gateway = new FakeGateway();
        var preview = await DocumentPreviewLoader.LoadAsync(gateway,
            Item("panorama.png", "image/png", DocumentPreviewLoader.MaximumPreviewBytes + 1));

        Assert.Equal(PreviewState.TooLarge, preview.State);
        Assert.Equal(0, gateway.Reads);
        Assert.Contains("25 MB", preview.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingOrTruncatedDocumentIsNotEvenAttempted()
    {
        var gateway = new FakeGateway();

        var missing = await DocumentPreviewLoader.LoadAsync(gateway, Item("perdido.png", "image/png", 4096, DocumentAvailability.Missing));
        Assert.Equal(PreviewState.Unreadable, missing.State);
        Assert.Contains("não está neste dispositivo", missing.Message!, StringComparison.Ordinal);

        var truncated = await DocumentPreviewLoader.LoadAsync(gateway, Item("cortado.png", "image/png", 4096, DocumentAvailability.Truncated));
        Assert.Equal(PreviewState.Unreadable, truncated.State);
        Assert.Contains("incompleto", truncated.Message!, StringComparison.Ordinal);

        Assert.Equal(0, gateway.Reads);
    }

    [Fact]
    public async Task ARealImageIsDecodedFromMemoryAndTheBufferIsWipedAfterwards()
    {
        var png = Png(64, 48);
        var gateway = new FakeGateway { Content = png };

        var preview = await DocumentPreviewLoader.LoadAsync(gateway, Item("foto.png", "image/png", png.Length));

        Assert.Equal(PreviewState.Ready, preview.State);
        Assert.True(preview.HasImage);
        Assert.True(((BitmapSource)preview.Image!).IsFrozen, "O bitmap tem de poder atravessar threads sem ser copiado outra vez.");

        // O array que o carregador nos passou foi zerado depois de o bitmap ficar com os píxeis.
        Assert.NotNull(gateway.LastBuffer);
        Assert.True(gateway.LastBuffer!.All(value => value == 0), "O buffer com o conteúdo em claro tem de ficar a zeros.");
    }

    [Fact]
    public async Task ALargeImageIsScaledDownAtDecodeTimeAndNotAfter()
    {
        // Reduzir depois de decodificar já alocou a imagem inteira. O limite tem de ser aplicado
        // à entrada do descodificador.
        var png = Png(4000, 1000);
        var gateway = new FakeGateway { Content = png };

        var preview = await DocumentPreviewLoader.LoadAsync(gateway, Item("panorama.png", "image/png", png.Length));

        Assert.Equal(PreviewState.Ready, preview.State);
        var bitmap = (BitmapSource)preview.Image!;
        Assert.Equal(DocumentPreviewLoader.MaximumSide, bitmap.PixelWidth);
        Assert.True(bitmap.PixelHeight < 1000);
    }

    [Fact]
    public async Task BytesThatAreNotAnImageAreReportedAsSuch()
    {
        var gateway = new FakeGateway { Content = System.Text.Encoding.UTF8.GetBytes(new string('x', 5000)) };

        var preview = await DocumentPreviewLoader.LoadAsync(gateway, Item("mentira.png", "image/png", 5000));

        Assert.Equal(PreviewState.NotAnImage, preview.State);
        Assert.False(preview.HasImage);
    }

    [Fact]
    public async Task AnImageCutInHalfIsReportedAsDamagedAndNotDrawn()
    {
        var png = Png(200, 200);
        var gateway = new FakeGateway { Content = png[..(png.Length / 2)], ShortRead = true };

        var preview = await DocumentPreviewLoader.LoadAsync(gateway, Item("cortada.png", "image/png", png.Length));

        Assert.NotEqual(PreviewState.Ready, preview.State);
        Assert.False(preview.HasImage);
    }

    [Fact]
    public async Task AContentThatDoesNotAuthenticateIsReportedAndNotDrawn()
    {
        var gateway = new FakeGateway { Failure = new VaultAuthenticationException() };

        var preview = await DocumentPreviewLoader.LoadAsync(gateway, Item("adulterada.png", "image/png", 4096));

        Assert.Equal(PreviewState.Unreadable, preview.State);
        Assert.Contains("não autentica", preview.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingFileFoundOnlyWhenReadingIsReportedWithItsName()
    {
        var gateway = new FakeGateway
        {
            Failure = new DocumentInconsistencyException(Guid.NewGuid(), Guid.NewGuid(), "O ficheiro de «foto.png» não está neste dispositivo.")
        };

        var preview = await DocumentPreviewLoader.LoadAsync(gateway, Item("foto.png", "image/png", 4096));

        Assert.Equal(PreviewState.Unreadable, preview.State);
        Assert.Contains("foto.png", preview.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellingStopsTheReadAndDrawsNothing()
    {
        var png = Png(64, 64);
        using var cancellation = new CancellationTokenSource();
        var gateway = new FakeGateway { Content = png, OnRead = cancellation.Cancel };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => DocumentPreviewLoader.LoadAsync(gateway, Item("foto.png", "image/png", png.Length), cancellation.Token));

        // E o que foi lido até ali não fica em memória à espera de alguém.
        Assert.NotNull(gateway.LastBuffer);
        Assert.True(gateway.LastBuffer!.All(value => value == 0));
    }

    [Fact]
    public async Task AContentShorterThanDeclaredIsRefused()
    {
        var gateway = new FakeGateway { Content = Png(32, 32), ShortRead = true };

        var preview = await DocumentPreviewLoader.LoadAsync(gateway, Item("foto.png", "image/png", 999_999));

        Assert.Equal(PreviewState.Unreadable, preview.State);
    }

    private static DocumentListItem Item(string name, string mediaType, long bytes,
        DocumentAvailability availability = DocumentAvailability.Available) =>
        new(new DocumentMetadata(Guid.NewGuid(), Guid.NewGuid(), name, null, mediaType, bytes,
            new byte[32], DocumentPolicy.ChunkCountFor(bytes), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], 1), availability);

    /// <summary>Um PNG a sério, com as dimensões pedidas.</summary>
    private static byte[] Png(int width, int height)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = (byte)(index % 251);
            pixels[index + 1] = (byte)(index % 241);
            pixels[index + 2] = (byte)(index % 239);
            pixels[index + 3] = 255;
        }
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return buffer.ToArray();
    }

    private sealed class FakeGateway : IDocumentGateway
    {
        public byte[] Content = [];
        public bool ShortRead;
        public Exception? Failure;
        public Action? OnRead;
        public int Reads;

        /// <summary>O array que o carregador entregou, guardado para se poder ver se foi zerado.</summary>
        public byte[]? LastBuffer;

        public bool IsActivated => true;

        public async Task ReadContentAsync(DocumentMetadata document, Stream destination, IProgress<long>? progress, CancellationToken cancellationToken = default)
        {
            Reads++;
            if (destination is MemoryStream memory && memory.TryGetBuffer(out var segment)) LastBuffer = segment.Array;
            OnRead?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            if (Failure is not null) throw Failure;
            await destination.WriteAsync(Content, cancellationToken);
            if (ShortRead) return;
        }

        public Task ActivateAsync(string masterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<DocumentListItem>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<DocumentListItem>>([]);
        public Task<DocumentMetadata> ImportAsync(string path, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentListItem>> ListForEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => ListAsync(cancellationToken);
        public Task<DocumentMetadata> ImportForEntryAsync(Guid entryId, string path, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentMetadata> LinkToEntryAsync(DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentMetadata> UnlinkFromEntryAsync(DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentMetadata> ReplaceAsync(DocumentMetadata document, string path, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ExportAsync(DocumentMetadata document, string destination, bool overwrite, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentDeletion> DeleteAsync(DocumentMetadata document, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PocketVault.Application.Documents.TemporaryOpening> OpenOutsideAsync(DocumentMetadata document, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IReadOnlyList<PocketVault.Application.Documents.TemporaryOpening> PendingOpenings => [];
        public PocketVault.Application.Documents.TemporaryOpenSweep SweepTemporaryOpenings() => new(0, 0);
        public Task<PocketVault.Core.Documents.DocumentSweepReport> SweepOrphansAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(PocketVault.Core.Documents.DocumentSweepReport.Empty);
    }
}
