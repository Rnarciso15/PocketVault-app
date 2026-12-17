// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Text;
using PocketVault.Application.Vaults;
using PocketVault.Core.Documents;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncDocumentContentClientTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Content = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");

    [Fact]
    public async Task UploadUsesTheExistingResumableProtocolWithoutAnIdempotencyHeaderOnChunks()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.OK);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://pocketvault.invalid/") };
        var client = new SyncDocumentContentClient(http);
        var beginKey = Guid.NewGuid();
        var commitKey = Guid.NewGuid();

        await client.BeginAsync(Vault, Content, 1, 3, beginKey);
        await client.UploadChunkAsync(Vault, Content, 0, new byte[] { 1, 2, 3 });
        await client.CommitAsync(Vault, Content, new byte[] { 4, 5 }, commitKey);

        Assert.Equal([HttpMethod.Post, HttpMethod.Put, HttpMethod.Post], handler.Methods);
        Assert.Equal($"/api/vaults/{Vault:D}/documents/{Content:D}", handler.Paths[0]);
        Assert.Equal($"/api/vaults/{Vault:D}/documents/{Content:D}/chunks/0", handler.Paths[1]);
        Assert.Equal($"/api/vaults/{Vault:D}/documents/{Content:D}/commit", handler.Paths[2]);
        Assert.Equal(beginKey.ToString("D"), handler.Idempotency[0]);
        Assert.Null(handler.Idempotency[1]);
        Assert.Equal(commitKey.ToString("D"), handler.Idempotency[2]);
        Assert.Contains("\"totalChunks\":1", handler.Bodies[0]);
        Assert.Equal(new byte[] { 1, 2, 3 }, Encoding.Latin1.GetBytes(handler.Bodies[1]));
        Assert.Contains("\"header\":\"BAU\"", handler.Bodies[2]);
    }

    [Fact]
    public async Task ConflictDoesNotBecomeATransportSuccess()
    {
        using var http = new HttpClient(new RecordingHandler(HttpStatusCode.Conflict)) { BaseAddress = new Uri("https://pocketvault.invalid/") };
        var client = new SyncDocumentContentClient(http);

        await Assert.ThrowsAsync<SyncDocumentContentConflictException>(() =>
            client.BeginAsync(Vault, Content, 1, 1, Guid.NewGuid()));
    }

    [Fact]
    public async Task MissingAndIncompleteRemoteContentAreDistinguishedForTheUploadCoordinator()
    {
        using var missingHttp = new HttpClient(new StaticHandler(HttpStatusCode.NotFound, ""))
        { BaseAddress = new Uri("https://pocketvault.invalid/") };
        await Assert.ThrowsAsync<DocumentContentRemoteMissingException>(() =>
            new SyncDocumentContentClient(missingHttp).ReadMetadataAsync(Vault, Content));

        using var pendingHttp = new HttpClient(new StaticHandler(HttpStatusCode.OK,
            "{\"state\":\"uploading\",\"totalChunks\":1,\"totalContentBytes\":3}"))
        { BaseAddress = new Uri("https://pocketvault.invalid/") };
        await Assert.ThrowsAsync<DocumentContentRemoteUploadPendingException>(() =>
            new SyncDocumentContentClient(pendingHttp).ReadMetadataAsync(Vault, Content));
    }

    [Fact]
    public async Task AnAdvertisedOversizedDocumentMetadataResponseIsRefused()
    {
        const string body = "{\"state\":\"uploading\",\"totalChunks\":1,\"totalContentBytes\":3}";
        using var http = new HttpClient(new DeclaredLengthHandler(body, 90 * 1024))
        { BaseAddress = new Uri("https://pocketvault.invalid/") };

        await Assert.ThrowsAsync<SyncTransportException>(() =>
            new SyncDocumentContentClient(http).ReadMetadataAsync(Vault, Content));
    }

    [Fact]
    public async Task AChunkedOversizedDocumentMetadataResponseIsRefusedWithoutReadingTheRemainder()
    {
        const string prefix = "{\"state\":\"uploading\",\"totalChunks\":1,\"totalContentBytes\":3}";
        var maximum = ((SyncEnvelopeLimits.DocumentBytes + 2) / 3 * 4) + 1024;
        var bytes = Enumerable.Repeat((byte)' ', maximum + 8192).ToArray();
        Encoding.UTF8.GetBytes(prefix).CopyTo(bytes, 0);
        var stream = new CountingNonSeekableStream(bytes);
        using var http = new HttpClient(new StreamingHandler(stream)) { BaseAddress = new Uri("https://pocketvault.invalid/") };

        await Assert.ThrowsAsync<SyncTransportException>(() =>
            new SyncDocumentContentClient(http).ReadMetadataAsync(Vault, Content));
        Assert.Equal(maximum + 1, stream.BytesRead);
    }

    [Fact]
    public async Task AChunkedOversizedChunkIsRejectedWithoutAnAdvertisedLength()
    {
        var stream = new CountingNonSeekableStream(new byte[DocumentPolicy.ChunkSize + 4097 + 8192]);
        using var http = new HttpClient(new StreamingHandler(stream)) { BaseAddress = new Uri("https://pocketvault.invalid/") };
        var client = new SyncDocumentContentClient(http);

        await Assert.ThrowsAsync<SyncTransportException>(() => client.DownloadChunkAsync(Vault, Content, 0));
        Assert.Equal(DocumentPolicy.ChunkSize + 4097, stream.BytesRead);
    }

    private sealed class RecordingHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        private int _next;
        public List<HttpMethod> Methods { get; } = [];
        public List<string> Paths { get; } = [];
        public List<string?> Idempotency { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Methods.Add(request.Method); Paths.Add(request.RequestUri!.AbsolutePath);
            Idempotency.Add(request.Headers.TryGetValues("Idempotency-Key", out var values) ? Assert.Single(values) : null);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(statuses[Math.Min(_next++, statuses.Length - 1)]);
        }
    }

    private sealed class StaticHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }

    private sealed class StreamingHandler(Stream stream) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(stream)
            });
    }

    private sealed class DeclaredLengthHandler(string body, long length) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StringContent(body, Encoding.UTF8, "application/json");
            content.Headers.ContentLength = length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class CountingNonSeekableStream(byte[] bytes) : Stream
    {
        private int _offset;
        public int BytesRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = Math.Min(count, bytes.Length - _offset);
            bytes.AsSpan(_offset, read).CopyTo(buffer.AsSpan(offset, read));
            _offset += read;
            BytesRead += read;
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            var read = Math.Min(buffer.Length, bytes.Length - _offset);
            bytes.AsSpan(_offset, read).CopyTo(buffer);
            _offset += read;
            BytesRead += read;
            return read;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }
    }
}
