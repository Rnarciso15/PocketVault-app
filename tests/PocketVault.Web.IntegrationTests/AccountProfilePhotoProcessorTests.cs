// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Text;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.Accounts;
using SkiaSharp;
using Xunit.Abstractions;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountProfilePhotoProcessorTests
{
    private readonly ITestOutputHelper _output;

    public AccountProfilePhotoProcessorTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task JpegIsNormalizedProportionallyAndStaysWithinThePersistedLimit()
    {
        var source = CreateImage(800, 400, SKEncodedImageFormat.Jpeg);

        var output = await new AccountProfilePhotoProcessor().ProcessAsync(new MemoryStream(source), CancellationToken.None);

        Assert.InRange(output.Length, 1, AccountProfilePhotoProcessor.MaximumOutputBytes);
        using var codec = SKCodec.Create(new MemoryStream(output));
        Assert.NotNull(codec);
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.Equal(256, codec.Info.Width);
        Assert.Equal(128, codec.Info.Height);
        _output.WriteLine("Synthetic JPEG: {0} bytes input; {1} bytes normalized.", source.Length, output.Length);
    }

    [Fact]
    public async Task PngWithTransparencyBecomesJpegOnWhiteBackground()
    {
        var source = CreateImage(2, 1, SKEncodedImageFormat.Png, transparent: true);

        var output = await new AccountProfilePhotoProcessor().ProcessAsync(new MemoryStream(source), CancellationToken.None);

        using var decoded = SKBitmap.Decode(output);
        Assert.NotNull(decoded);
        Assert.InRange(decoded.GetPixel(0, 0).Red, (byte)245, (byte)255);
        Assert.InRange(decoded.GetPixel(0, 0).Green, (byte)245, (byte)255);
        Assert.InRange(decoded.GetPixel(0, 0).Blue, (byte)245, (byte)255);
        _output.WriteLine("Synthetic transparent PNG: {0} bytes input; {1} bytes normalized.", source.Length, output.Length);
    }

    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'><script/></svg>")]
    [InlineData("not an image")]
    public async Task RejectsSvgAndForgedImageContent(string text)
    {
        await Assert.ThrowsAsync<AccountProfilePhotoRejectedException>(() =>
            new AccountProfilePhotoProcessor().ProcessAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), CancellationToken.None));
    }

    [Fact]
    public async Task RejectsGifRegardlessOfExtensionOrDeclaredType()
    {
        await Assert.ThrowsAsync<AccountProfilePhotoRejectedException>(() =>
            new AccountProfilePhotoProcessor().ProcessAsync(new MemoryStream(CreateTwoFrameGif()), CancellationToken.None));
    }

    [Fact]
    public async Task RejectsOversizedRequestBeforeDecoding()
    {
        var source = new byte[AccountProfilePhotoProcessor.MaximumInputBytes + 1];

        await Assert.ThrowsAsync<AccountProfilePhotoRejectedException>(() =>
            new AccountProfilePhotoProcessor().ProcessAsync(new MemoryStream(source), CancellationToken.None));
    }

    [Theory]
    [InlineData(8193, 1)]
    [InlineData(4096, 2049)]
    public async Task RejectsExcessDimensionsFromCodecHeader(int width, int height)
    {
        var source = CreateImage(width, height, SKEncodedImageFormat.Png);
        Assert.True(source.Length < AccountProfilePhotoProcessor.MaximumInputBytes);

        await Assert.ThrowsAsync<AccountProfilePhotoRejectedException>(() =>
            new AccountProfilePhotoProcessor().ProcessAsync(new MemoryStream(source), CancellationToken.None));
    }

    [Fact]
    public async Task AppliesExifOrientationAndDropsExifFromOutput()
    {
        var source = AddExifOrientation(CreateImage(400, 200, SKEncodedImageFormat.Jpeg), orientation: 6);

        var output = await new AccountProfilePhotoProcessor().ProcessAsync(new MemoryStream(source), CancellationToken.None);

        using var codec = SKCodec.Create(new MemoryStream(output));
        Assert.NotNull(codec);
        Assert.Equal(128, codec.Info.Width);
        Assert.Equal(256, codec.Info.Height);
        Assert.DoesNotContain(Encoding.ASCII.GetBytes("Exif"), output);
        Assert.DoesNotContain(Encoding.ASCII.GetBytes("GPS"), output);
    }

    [Fact]
    public async Task RejectsCorruptInputWithoutReturningPartialBytes()
    {
        var error = await Assert.ThrowsAsync<AccountProfilePhotoRejectedException>(() =>
            new AccountProfilePhotoProcessor().ProcessAsync(new MemoryStream([0xff, 0xd8, 0xff, 0xe0]), CancellationToken.None));

        Assert.Null(error.InnerException);
        Assert.DoesNotContain("Skia", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Two_slow_uploads_do_not_hold_a_decoder_so_a_third_request_still_completes()
    {
        var processor = new AccountProfilePhotoProcessor();
        var image = CreateImage(64, 64, SKEncodedImageFormat.Jpeg);
        using var first = new GatedStream(image);
        using var second = new GatedStream(image);
        var slowFirst = processor.ProcessAsync(first, CancellationToken.None);
        var slowSecond = processor.ProcessAsync(second, CancellationToken.None);
        await first.ReadStarted.WaitAsync(TimeSpan.FromSeconds(10));
        await second.ReadStarted.WaitAsync(TimeSpan.FromSeconds(10));

        var third = await processor.ProcessAsync(new MemoryStream(image), CancellationToken.None);

        Assert.InRange(third.Length, 1, AccountProfilePhotoProcessor.MaximumOutputBytes);
        first.Release();
        second.Release();
        Assert.NotEmpty(await slowFirst);
        Assert.NotEmpty(await slowSecond);
    }

    [Fact]
    public async Task A_body_that_never_arrives_times_out_without_taking_a_decoder()
    {
        var decodes = 0;
        var processor = new AccountProfilePhotoProcessor(TimeSpan.FromMilliseconds(150), bytes => { Interlocked.Increment(ref decodes); return bytes; });
        using var stalled = new GatedStream(CreateImage(8, 8, SKEncodedImageFormat.Jpeg));

        var error = await Assert.ThrowsAsync<AccountProfilePhotoRejectedException>(() => processor.ProcessAsync(stalled, CancellationToken.None));

        Assert.Contains("demorou", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, Volatile.Read(ref decodes));
        // Duas vagas continuam livres: dois descodificadores simultâneos cabem.
        using var hold = new ManualResetEventSlim();
        var inside = new CountdownEvent(2);
        var busy = new AccountProfilePhotoProcessor(TimeSpan.FromSeconds(5), bytes => { inside.Signal(); hold.Wait(); return bytes; });
        var one = Task.Run(() => busy.ProcessAsync(new MemoryStream([1, 2, 3]), CancellationToken.None));
        var two = Task.Run(() => busy.ProcessAsync(new MemoryStream([1, 2, 3]), CancellationToken.None));
        Assert.True(inside.Wait(TimeSpan.FromSeconds(10)));
        hold.Set();
        await Task.WhenAll(one, two);
    }

    [Fact]
    public async Task Only_the_decoding_phase_is_limited_to_two_and_the_slot_returns_afterwards()
    {
        using var hold = new ManualResetEventSlim();
        var inside = new CountdownEvent(2);
        var processor = new AccountProfilePhotoProcessor(TimeSpan.FromSeconds(5), bytes =>
        {
            if (bytes.Length == 3) { inside.Signal(); hold.Wait(); }
            return bytes;
        });
        var one = Task.Run(() => processor.ProcessAsync(new MemoryStream([1, 2, 3]), CancellationToken.None));
        var two = Task.Run(() => processor.ProcessAsync(new MemoryStream([1, 2, 3]), CancellationToken.None));
        Assert.True(inside.Wait(TimeSpan.FromSeconds(10)));

        await Assert.ThrowsAsync<AccountProfilePhotoBusyException>(() => processor.ProcessAsync(new MemoryStream([9, 9, 9, 9]), CancellationToken.None));

        hold.Set();
        await Task.WhenAll(one, two);
        Assert.Equal(4, (await processor.ProcessAsync(new MemoryStream([9, 9, 9, 9]), CancellationToken.None)).Length);
    }

    /// <summary>Stream cuja primeira leitura só avança quando o teste a liberta: simula um cliente lento.</summary>
    private sealed class GatedStream(byte[] content) : Stream
    {
        private readonly MemoryStream _inner = new(content);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _readStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task ReadStarted => _readStarted.Task;
        public void Release() => _released.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _readStarted.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] CreateImage(int width, int height, SKEncodedImageFormat format, bool transparent = false)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888,
            transparent ? SKAlphaType.Unpremul : SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(transparent ? SKColors.Transparent : SKColors.LightBlue);
        if (!transparent && width == 256 && height == 256)
        {
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                    bitmap.SetPixel(x, y, new SKColor((byte)(x * 73 + y * 19), (byte)(x * 31 + y * 53), (byte)(x * 11 + y * 97)));
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        Assert.NotNull(encoded);
        return encoded.ToArray();
    }

    private static byte[] AddExifOrientation(byte[] jpeg, ushort orientation)
    {
        var tiff = new byte[]
        {
            (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0,
            1, 0,
            0x12, 0x01, 3, 0, 1, 0, 0, 0,
            (byte)orientation, (byte)(orientation >> 8), 0, 0,
            0, 0, 0, 0
        };
        var exif = Encoding.ASCII.GetBytes("Exif\0\0").Concat(tiff).ToArray();
        var segment = new byte[4 + exif.Length];
        segment[0] = 0xff;
        segment[1] = 0xe1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2, 2), checked((ushort)(exif.Length + 2)));
        exif.CopyTo(segment, 4);
        return jpeg[..2].Concat(segment).Concat(jpeg[2..]).ToArray();
    }

    private static byte[] CreateTwoFrameGif()
    {
        byte[] header = [
            (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a',
            1, 0, 1, 0, 0x80, 0, 0,
            0, 0, 0, 255, 255, 255
        ];
        byte[] graphicControl = [0x21, 0xf9, 4, 0, 1, 0, 0, 0];
        byte[] image = [0x2c, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0];
        return header.Concat(graphicControl).Concat(image).Concat(graphicControl).Concat(image).Append((byte)0x3b).ToArray();
    }
}
