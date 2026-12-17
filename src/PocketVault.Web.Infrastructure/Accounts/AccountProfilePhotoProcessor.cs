// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Web.Application.Auth;
using SkiaSharp;

namespace PocketVault.Web.Infrastructure.Accounts;

/// <summary>
/// Pipeline único de imagens de perfil: fotografia da conta (256 px, 50 000 bytes) e avatar de família (128 px, 16 384 bytes)
/// partilham limites de entrada, validação do cabeçalho, remoção de metadados (a recodificação não copia EXIF), orientação
/// e as <b>duas vagas de descodificação</b> por processo. Só mudam o tamanho de saída e as qualidades tentadas.
/// </summary>
public sealed class AccountProfilePhotoProcessor : IAccountProfilePhotoProcessor
{
    internal const int MaximumInputBytes = 2 * 1024 * 1024;
    internal const int MaximumOutputBytes = 50_000;
    private const int MaximumSide = 8_192;
    private const long MaximumPixels = 8_000_000;
    private static readonly int[] EncoderQualities = [85, 75, 65, 55, 45];
    private static readonly ImageLimits PhotoLimits = new(256, MaximumOutputBytes, EncoderQualities, "50 000");
    /// <summary>Tempo máximo para receber o corpo (2 MiB no máximo): um cliente lento não pode ocupar o pedido para sempre.</summary>
    internal static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _decoders = new(2, 2);
    private readonly TimeSpan _readTimeout;
    private readonly Func<byte[], ImageLimits, byte[]> _decode;

    public AccountProfilePhotoProcessor() : this(DefaultReadTimeout, null) { }

    internal AccountProfilePhotoProcessor(TimeSpan readTimeout, Func<byte[], byte[]>? decode)
    {
        if (readTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(readTimeout));
        _readTimeout = readTimeout;
        _decode = decode is null ? Process : (bytes, _) => decode(bytes);
    }

    public Task<byte[]> ProcessAsync(Stream source, CancellationToken cancellationToken) =>
        RunAsync(source, PhotoLimits, cancellationToken);

    private async Task<byte[]> RunAsync(Stream source, ImageLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        // O corpo lê-se (limitado e com tempo-limite) ANTES de ocupar um descodificador: o semáforo global só protege a
        // fase que gasta CPU e memória (Process). Um cliente lento ou parado nunca ocupa uma das duas vagas (achado I2,
        // revisão .NET de 2026-11-18); antes, dois clientes a enviar em conta-gotas recusavam todas as outras fotografias.
        var bytes = await ReadBoundedWithTimeoutAsync(source, cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await _decoders.WaitAsync(0, cancellationToken).ConfigureAwait(false))
                throw new AccountProfilePhotoBusyException();
            try { return _decode(bytes, limits); }
            finally { _decoders.Release(); }
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private async Task<byte[]> ReadBoundedWithTimeoutAsync(Stream source, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_readTimeout);
        try { return await ReadBoundedAsync(source, timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AccountProfilePhotoRejectedException("A fotografia demorou demasiado a chegar. Tenta novamente com uma ligação mais estável.");
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream source, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        try
        {
            while (true)
            {
                var read = await source.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length > MaximumInputBytes - read)
                    throw new AccountProfilePhotoRejectedException("A fotografia excede o limite de 2 MiB.");
                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            if (buffer.Length == 0)
                throw new AccountProfilePhotoRejectedException("O ficheiro não contém uma fotografia válida.");
            return buffer.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(chunk);
            if (buffer.TryGetBuffer(out var segment)) CryptographicOperations.ZeroMemory(segment.AsSpan());
        }
    }

    private static byte[] Process(byte[] input, ImageLimits limits)
    {
        try
        {
            using var data = SKData.CreateCopy(input);
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png)
                || codec.FrameCount > 1)
                throw InvalidImage();

            var sourceInfo = codec.Info;
            var width = sourceInfo.Width;
            var height = sourceInfo.Height;
            if (width is < 1 or > MaximumSide || height is < 1 or > MaximumSide
                || (long)width * height > MaximumPixels)
                throw new AccountProfilePhotoRejectedException("A fotografia excede as dimensões permitidas (8192 px por lado e 8 megapíxeis).");

            var oriented = GetOrientation(codec.EncodedOrigin);
            var displayWidth = oriented.SwapsAxes ? height : width;
            var displayHeight = oriented.SwapsAxes ? width : height;
            var scale = Math.Min(1f, Math.Min((float)limits.MaximumOutputSide / displayWidth, (float)limits.MaximumOutputSide / displayHeight));
            var outputWidth = Math.Max(1, (int)Math.Round(displayWidth * scale, MidpointRounding.AwayFromZero));
            var outputHeight = Math.Max(1, (int)Math.Round(displayHeight * scale, MidpointRounding.AwayFromZero));

            var bitmapInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bitmap = new SKBitmap(bitmapInfo);
            if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
                throw InvalidImage();

            using var surface = SKSurface.Create(new SKImageInfo(outputWidth, outputHeight,
                SKColorType.Bgra8888, SKAlphaType.Opaque)) ?? throw InvalidImage();
            surface.Canvas.Clear(SKColors.White);
            var matrix = CreateTransform(width, height, outputWidth, outputHeight, scale, oriented);
            surface.Canvas.SetMatrix(matrix);
            surface.Canvas.DrawBitmap(bitmap, new SKPoint(0, 0), new SKSamplingOptions(SKFilterMode.Linear), null);

            using var image = surface.Snapshot();
            foreach (var quality in limits.Qualities)
            {
                using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, quality);
                if (encoded is null) throw InvalidImage();
                var output = encoded.ToArray();
                if (output.Length <= limits.MaximumOutputBytes) return output;
                CryptographicOperations.ZeroMemory(output);
            }

            throw new AccountProfilePhotoRejectedException($"Não foi possível reduzir a fotografia a {limits.Label} bytes. Escolhe uma imagem mais simples.");
        }
        catch (AccountProfilePhotoRejectedException) { throw; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException or ObjectDisposedException)
        {
            throw InvalidImage();
        }
    }

    private static AccountProfilePhotoRejectedException InvalidImage() =>
        new("O ficheiro não contém uma fotografia JPEG ou PNG válida dentro dos limites permitidos.");

    private static SKMatrix CreateTransform(int width, int height, int outputWidth, int outputHeight, float scale, ImageOrientation orientation)
    {
        var tx = outputWidth / 2f - scale * (orientation.A * width / 2f + orientation.B * height / 2f);
        var ty = outputHeight / 2f - scale * (orientation.C * width / 2f + orientation.D * height / 2f);
        return new SKMatrix(scale * orientation.A, scale * orientation.B, tx,
            scale * orientation.C, scale * orientation.D, ty, 0, 0, 1);
    }

    private static ImageOrientation GetOrientation(SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, 0, 1, false),
        SKEncodedOrigin.BottomRight => new(-1, 0, 0, -1, false),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, -1, false),
        SKEncodedOrigin.LeftTop => new(0, 1, 1, 0, true),
        SKEncodedOrigin.RightTop => new(0, -1, 1, 0, true),
        SKEncodedOrigin.RightBottom => new(0, -1, -1, 0, true),
        SKEncodedOrigin.LeftBottom => new(0, 1, -1, 0, true),
        _ => new(1, 0, 0, 1, false)
    };

    private sealed record ImageLimits(int MaximumOutputSide, int MaximumOutputBytes, int[] Qualities, string Label);

    private readonly record struct ImageOrientation(float A, float B, float C, float D, bool SwapsAxes);
}
