// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.UnitTests;

/// <summary>
/// O que o contentor de um backup completo recusa antes de alocar seja o que for.
/// </summary>
/// <remarks>
/// Os comprimentos vêm do ficheiro, isto é, de quem o escreveu: honrar um número enorme mataria o programa
/// antes de validar. Mesma disciplina do `.pvdoc`, exercitada diretamente e não pelo caminho feliz da aplicação.
/// </remarks>
public sealed class PvBakFullFormatTests
{
    private static readonly byte[] MagicBytes = "PVBAKFULL\0"u8.ToArray();

    [Fact]
    public async Task AManifestSurvivesAWriteAndAReadUnchanged()
    {
        var manifest = Manifest(
            Database(4096),
            Document(1024, out var contentId, out var documentId));

        using var stream = new MemoryStream();
        await PvBakFullFormat.WriteManifestAsync(stream, manifest);
        stream.Position = 0;
        var read = await PvBakFullFormat.ReadManifestAsync(stream);

        Assert.Equal(manifest.BackupId, read.BackupId);
        Assert.Equal(manifest.VaultId, read.VaultId);
        Assert.Equal(manifest.SchemaVersion, read.SchemaVersion);
        Assert.Equal(manifest.CreatedUtc.ToUnixTimeMilliseconds(), read.CreatedUtc.ToUnixTimeMilliseconds());
        Assert.Equal(2, read.Members.Count);
        Assert.Equal(FullBackupMemberKind.Database, read.Members[0].Kind);
        Assert.Equal(contentId, read.Members[1].ContentId);
        Assert.Equal(documentId, read.Members[1].DocumentId);
        Assert.Equal(PvBakFullFormat.DocumentMemberName(contentId), read.Members[1].Name);
    }

    [Fact]
    public async Task RewritingTheManifestKeepsItsLength()
    {
        // O manifesto é escrito com resumos a zeros e reescrito no fim; em hexadecimal o comprimento não muda.
        var placeholder = Manifest(Database(4096), Document(1024, out _, out _));
        using var stream = new MemoryStream();
        var start = await PvBakFullFormat.WriteManifestAsync(stream, placeholder);
        var length = stream.Position - start;

        var completed = placeholder with
        {
            Members = [.. placeholder.Members.Select(member => member with { Sha256 = Enumerable.Repeat((byte)0xAB, 32).ToArray() })]
        };
        await PvBakFullFormat.RewriteManifestAsync(stream, start, completed, length);

        stream.Position = 0;
        var read = await PvBakFullFormat.ReadManifestAsync(stream);
        Assert.All(read.Members, member => Assert.Equal(Enumerable.Repeat((byte)0xAB, 32), member.Sha256));
    }

    [Fact]
    public async Task SomethingThatIsNotABackupIsRefused()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 512)));
        await Assert.ThrowsAsync<FullBackupFormatException>(() => PvBakFullFormat.ReadManifestAsync(stream));
    }

    [Fact]
    public async Task AFutureFormatVersionIsRefusedByNumber()
    {
        var bytes = await RawAsync(Manifest(Database(1024)));
        bytes[MagicBytes.Length] = 3;
        using var stream = new MemoryStream(bytes);
        var failure = await Assert.ThrowsAsync<FullBackupFormatException>(() => PvBakFullFormat.ReadManifestAsync(stream));
        Assert.Contains("versão 3", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReservedByteHasToBeZero()
    {
        // Como no `.pvdoc`: um byte não verificado diverge em silêncio entre quem escreve e quem lê.
        var bytes = await RawAsync(Manifest(Database(1024)));
        bytes[MagicBytes.Length + 1] = 1;
        using var stream = new MemoryStream(bytes);
        await Assert.ThrowsAsync<FullBackupFormatException>(() => PvBakFullFormat.ReadManifestAsync(stream));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    [InlineData(FullBackupLimits.MaximumManifestBytes + 1)]
    public async Task AnImpossibleManifestLengthIsRefusedBeforeAllocating(int declared)
    {
        // Um ficheiro de trinta bytes que anuncia dois gigabytes de manifesto é recusado pelo número, não depois de alocar.
        var bytes = await RawAsync(Manifest(Database(1024)));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(MagicBytes.Length + 2, 4), declared);
        using var stream = new MemoryStream(bytes);
        await Assert.ThrowsAsync<FullBackupFormatException>(() => PvBakFullFormat.ReadManifestAsync(stream));
    }

    [Fact]
    public async Task AFileThatEndsInsideTheManifestIsRefused()
    {
        var bytes = await RawAsync(Manifest(Database(1024)));
        using var stream = new MemoryStream(bytes[..(bytes.Length / 2)]);
        await Assert.ThrowsAsync<FullBackupFormatException>(() => PvBakFullFormat.ReadManifestAsync(stream));
    }

    [Theory]
    [InlineData("formatVersion")]
    [InlineData("backupId")]
    [InlineData("vaultId")]
    [InlineData("createdUtc")]
    [InlineData("schemaVersion")]
    [InlineData("members")]
    public async Task AMissingFieldIsNamedInTheError(string field)
    {
        // Leitura campo a campo: a desserialização automática já produziu um objeto vazio com os nomes do manifesto canónico.
        var json = await ManifestJsonAsync(Manifest(Database(1024)));
        var mangled = json.Replace($"\"{field}\"", "\"outroNome\"", StringComparison.Ordinal);
        var failure = await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(mangled));
        Assert.Contains(field, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TooManyMembersAreRefusedBeforeTheListIsBuilt()
    {
        var members = string.Join(',', Enumerable.Range(0, FullBackupLimits.MaximumMembers + 1)
            .Select(_ => DocumentJson(Guid.NewGuid(), Guid.NewGuid(), 1024)));
        var json = ManifestJson($"{DatabaseJson(1024)},{members}");
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
    }

    [Theory]
    [InlineData(FullBackupLimits.MaximumDocumentMemberBytes + 1)]
    [InlineData(long.MaxValue)]
    [InlineData(-1L)]
    public async Task ADocumentMemberBeyondItsCeilingIsRefused(long bytes)
    {
        var json = ManifestJson($"{DatabaseJson(1024)},{DocumentJson(Guid.NewGuid(), Guid.NewGuid(), bytes)}");
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
    }

    [Fact]
    public async Task ADatabaseBeyondItsCeilingIsRefused()
    {
        var json = ManifestJson(DatabaseJson(FullBackupLimits.MaximumDatabaseBytes + 1));
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
    }

    [Fact]
    public async Task ATotalBeyondTheCeilingIsRefusedEvenWhenEachMemberFits()
    {
        // Cada membro cabe; a soma não (sem isto, mil documentos no limite anunciariam um quarto de terabyte).
        var each = FullBackupLimits.MaximumDocumentMemberBytes;
        var count = (int)(FullBackupLimits.MaximumTotalBytes / each) + 2;
        var members = string.Join(',', Enumerable.Range(0, count)
            .Select(_ => DocumentJson(Guid.NewGuid(), Guid.NewGuid(), each)));
        var json = ManifestJson($"{DatabaseJson(1024)},{members}");

        var failure = await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
        Assert.Contains("máximo", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheSameContentTwiceIsRefused()
    {
        // Um `contentId` é um conteúdo para sempre: dois membros com o mesmo são recusados.
        var contentId = Guid.NewGuid();
        var json = ManifestJson($"{DatabaseJson(1024)},{DocumentJson(contentId, Guid.NewGuid(), 1024)},{DocumentJson(contentId, Guid.NewGuid(), 1024)}");
        var failure = await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
        Assert.Contains("duas vezes", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AManifestWithoutADatabaseIsRefused()
    {
        var json = ManifestJson(DocumentJson(Guid.NewGuid(), Guid.NewGuid(), 1024));
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
    }

    [Fact]
    public async Task TwoDatabasesAreRefused()
    {
        var json = ManifestJson($"{DatabaseJson(1024)},{DatabaseJson(2048)}");
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
    }

    [Fact]
    public async Task TheDatabaseHasToComeFirst()
    {
        // Um ficheiro cortado a meio com a base de dados à cabeça ainda dá passwords, notas e a lista do que falta.
        var json = ManifestJson($"{DocumentJson(Guid.NewGuid(), Guid.NewGuid(), 1024)},{DatabaseJson(1024)}");
        var failure = await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
        Assert.Contains("primeiro", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownMemberKindIsRefusedByName()
    {
        var json = ManifestJson("""{"kind":"outra-coisa","name":"x","bytes":1,"sha256":"00"}""");
        var failure = await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
        Assert.Contains("outra-coisa", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADigestOfTheWrongLengthIsRefused()
    {
        var json = ManifestJson("""{"kind":"database","name":"vault.db","bytes":1024,"sha256":"AABB"}""");
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
    }

    [Fact]
    public async Task AnUnidentifiedDocumentIsRefused()
    {
        var json = ManifestJson($"{DatabaseJson(1024)},{DocumentJson(Guid.Empty, Guid.NewGuid(), 1024)}");
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync(json));
    }

    [Fact]
    public async Task GarbageInsteadOfJsonIsRefused()
    {
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync("isto não é json"));
        await Assert.ThrowsAsync<FullBackupFormatException>(() => ReadJsonAsync("[1,2,3]"));
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(-1L)]
    [InlineData(FullBackupLimits.MaximumDocumentMemberBytes + 1)]
    public async Task AnImpossibleMemberLengthIsRefusedBeforeAllocating(long declared)
    {
        var prefix = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(prefix, declared);
        using var stream = new MemoryStream(prefix);
        await Assert.ThrowsAsync<FullBackupFormatException>(
            () => PvBakFullFormat.ReadMemberLengthAsync(stream, FullBackupMemberKind.Document));
    }

    [Fact]
    public async Task AMemberThatEndsEarlyIsRefused()
    {
        using var source = new MemoryStream([1, 2, 3]);
        using var destination = new MemoryStream();
        await Assert.ThrowsAsync<FullBackupFormatException>(
            () => PvBakFullFormat.CopyMemberAsync(source, destination, 4096));
    }

    [Fact]
    public async Task AMemberIsCopiedWithTheDigestItReallyHas()
    {
        var payload = Enumerable.Range(0, 5000).Select(index => (byte)(index * 31 + 7)).ToArray();
        using var source = new MemoryStream(payload);
        using var destination = new MemoryStream();

        var hash = await PvBakFullFormat.CopyMemberAsync(source, destination, payload.Length);

        Assert.Equal(payload, destination.ToArray());
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(payload), hash);
    }

    [Fact]
    public async Task V2Manifest_RoundTripsEmptyAndMemberManifests()
    {
        var crypto = new AesGcmCryptoService();
        foreach (var manifest in new[]
        {
            ManifestV2(Database(4096)),
            ManifestV2(Database(4096), Document(1024, out _, out _))
        })
        {
            var key = TestKey();
            var context = Context(manifest);
            using var stream = await WriteV2ContainerAsync(manifest, crypto, context, key);
            stream.Position = 0;
            var header = await PvBakFullFormat.ReadHeaderAsync(stream);
            stream.Position += header.DatabaseBytes;

            var read = await PvBakFullFormat.ReadManifestV2Async(stream, header, crypto, context, key);

            Assert.Equal(2, read.FormatVersion);
            Assert.Equal(manifest.BackupId, read.BackupId);
            Assert.Equal(manifest.VaultId, read.VaultId);
            Assert.Equal(manifest.Members.Count, read.Members.Count);
        }
    }

    [Theory]
    [InlineData(1024 * 1024)]
    [InlineData(1024 * 1024 + 73)]
    [InlineData(FullBackupLimits.MaximumManifestBytes)]
    public async Task V2Manifest_RoundTripsAtChunkAndMaximumSizes(int jsonBytes)
    {
        var manifest = ManifestV2WithJsonLength(jsonBytes);
        var crypto = new AesGcmCryptoService();
        var key = TestKey();
        var context = Context(manifest);
        using var stream = await WriteV2ContainerAsync(manifest, crypto, context, key);
        stream.Position = 0;
        var header = await PvBakFullFormat.ReadHeaderAsync(stream);
        Assert.Equal(jsonBytes, header.ManifestPlaintextBytes);
        Assert.Equal((jsonBytes + 1024 * 1024 - 1) / (1024 * 1024), header.ManifestBlockCount);
        stream.Position += header.DatabaseBytes;

        var read = await PvBakFullFormat.ReadManifestV2Async(stream, header, crypto, context, key);

        Assert.Equal(jsonBytes, JsonBytes(read));
        Assert.Equal(2, read.FormatVersion);
    }

    [Theory]
    [InlineData("database")]
    [InlineData("manifest")]
    [InlineData("blocks")]
    public async Task V2Header_RejectsInvalidBoundsBeforeAllocation(string field)
    {
        var bytes = await V2HeaderBytesAsync(ManifestV2(Database(4096)));
        switch (field)
        {
            case "database": BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(28, 8), (ulong)FullBackupLimits.MaximumDatabaseBytes + 1); break;
            case "manifest": BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36, 4), (uint)FullBackupLimits.MaximumManifestBytes + 1); break;
            case "blocks": BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40, 4), uint.MaxValue); break;
        }
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<FullBackupFormatException>(() => PvBakFullFormat.ReadHeaderAsync(stream));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task V2Manifest_RejectsTruncationAndTrailingBytes(bool appendTrailingByte)
    {
        var manifest = ManifestV2(Database(4096));
        var crypto = new AesGcmCryptoService();
        var key = TestKey();
        var context = Context(manifest);
        var bytes = (await WriteV2ContainerAsync(manifest, crypto, context, key)).ToArray();
        var frameStart = 44 + (int)manifest.Database.Bytes;
        var frameLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(frameStart, 4)));
        if (appendTrailingByte)
        {
            var extended = new byte[bytes.Length + 1];
            bytes.CopyTo(extended, 0);
            extended[^1] = 0x5A;
            BinaryPrimitives.WriteUInt32LittleEndian(extended.AsSpan(frameStart, 4), (uint)(frameLength + 1));
            bytes = extended;
        }
        else
        {
            bytes = bytes[..^1];
        }
        using var stream = new MemoryStream(bytes);
        var header = await PvBakFullFormat.ReadHeaderAsync(stream);
        stream.Position += header.DatabaseBytes;

        await Assert.ThrowsAnyAsync<Exception>(() => PvBakFullFormat.ReadManifestV2Async(stream, header, crypto, context, key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task V2Manifest_RejectsWrongKeyOrReorderedEnvelope(bool reorder)
    {
        var manifest = ManifestV2WithJsonLength(2 * 1024 * 1024);
        var crypto = new AesGcmCryptoService();
        var key = TestKey();
        var context = Context(manifest);
        var bytes = (await WriteV2ContainerAsync(manifest, crypto, context, key)).ToArray();
        var header = await ReadV2HeaderAsync(bytes);
        var framesStart = checked(44 + (int)header.DatabaseBytes);
        if (reorder)
            SwapFrames(bytes, framesStart);
        using var stream = new MemoryStream(bytes);
        _ = await PvBakFullFormat.ReadHeaderAsync(stream);
        stream.Position += header.DatabaseBytes;
        var attemptedKey = reorder ? key : TestKey(0xC3);

        await Assert.ThrowsAnyAsync<Exception>(() => PvBakFullFormat.ReadManifestV2Async(stream, header, crypto, context, attemptedKey));
    }

    [Fact]
    public async Task V2Manifest_RejectsMismatchedContextAndOversizedEnvelopeBeforeAllocation()
    {
        var manifest = ManifestV2(Database(4096));
        var crypto = new AesGcmCryptoService();
        var key = TestKey();
        var context = Context(manifest);
        var bytes = (await WriteV2ContainerAsync(manifest, crypto, context, key)).ToArray();
        var header = await ReadV2HeaderAsync(bytes);
        var framesStart = checked(44 + (int)header.DatabaseBytes);

        using (var mismatched = new MemoryStream(bytes))
        {
            _ = await PvBakFullFormat.ReadHeaderAsync(mismatched);
            mismatched.Position += header.DatabaseBytes;
            await Assert.ThrowsAsync<FullBackupFormatException>(() => PvBakFullFormat.ReadManifestV2Async(
                mismatched, header, crypto, context with { SchemaVersion = context.SchemaVersion + 1 }, key));
        }

        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(framesStart, 4), uint.MaxValue);
        using var oversized = new MemoryStream(bytes);
        _ = await PvBakFullFormat.ReadHeaderAsync(oversized);
        oversized.Position += header.DatabaseBytes;
        await Assert.ThrowsAsync<FullBackupFormatException>(() => PvBakFullFormat.ReadManifestV2Async(oversized, header, crypto, context, key));
    }

    [Fact]
    public async Task V2Manifest_RewriteKeepsLengthAndUsesFreshNonces()
    {
        var placeholder = ManifestV2(Database(4096));
        var crypto = new AesGcmCryptoService();
        var key = TestKey();
        var context = Context(placeholder);
        using var stream = await WriteV2ContainerAsync(placeholder, crypto, context, key);
        var header = await ReadV2HeaderAsync(stream.ToArray());
        var manifestStart = 44 + header.DatabaseBytes;
        var before = ReadEncodedEnvelopes(stream.ToArray(), checked((int)manifestStart), header.ManifestBlockCount);
        var rewritten = placeholder with
        {
            Members = [.. placeholder.Members.Select(member => member with { Sha256 = Enumerable.Repeat((byte)0xAB, 32).ToArray() })]
        };

        await PvBakFullFormat.RewriteManifestV2Async(stream, manifestStart, rewritten, crypto, context, key);

        var bytesAfter = stream.ToArray();
        Assert.Equal(before.Sum(frame => frame.Length + 4), ReadEncodedEnvelopes(bytesAfter, checked((int)manifestStart), header.ManifestBlockCount).Sum(frame => frame.Length + 4));
        var after = ReadEncodedEnvelopes(bytesAfter, checked((int)manifestStart), header.ManifestBlockCount);
        Assert.NotEqual(Convert.ToHexString(before[0].AsSpan(66, 12)), Convert.ToHexString(after[0].AsSpan(66, 12)));
        stream.Position = manifestStart;
        var read = await PvBakFullFormat.ReadManifestV2Async(stream, header, crypto, context, key);
        Assert.Equal(Enumerable.Repeat((byte)0xAB, 32), read.Database.Sha256);
    }

    [Fact]
    public async Task V1Manifest_RemainsReadableWithoutKey()
    {
        var manifest = Manifest(Database(4096));
        using var stream = new MemoryStream(await RawAsync(manifest));

        var read = await PvBakFullFormat.ReadManifestAsync(stream);

        Assert.Equal(PvBakFullFormat.FormatVersion, read.FormatVersion);
        Assert.Equal(manifest.BackupId, read.BackupId);
    }

    [Fact]
    public async Task V1Writer_RemainsVersionOne()
    {
        var bytes = await RawAsync(Manifest(Database(4096)));

        Assert.Equal(1, bytes[MagicBytes.Length]);
        Assert.Equal(1, PvBakFullFormat.FormatVersion);
    }

    [Fact]
    public void TheDocumentMemberNameIsTheShardedContentId()
    {
        var contentId = Guid.Parse("a3f1c8d2-0000-0000-0000-000000000001");
        var name = PvBakFullFormat.DocumentMemberName(contentId);
        Assert.StartsWith(contentId.ToString("N")[..2] + "/", name, StringComparison.Ordinal);
        Assert.EndsWith(".pvdoc", name, StringComparison.Ordinal);
    }

    private static FullBackupManifest Manifest(params FullBackupMember[] members) =>
        new(PvBakFullFormat.FormatVersion, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, 2, members);

    private static FullBackupManifest ManifestV2(params FullBackupMember[] members) =>
        new(2, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, 2, members);

    private static FullBackupMember Database(long bytes) =>
        new(FullBackupMemberKind.Database, "vault.db", bytes, new byte[32]);

    private static FullBackupManifest ManifestV2WithJsonLength(int targetLength)
    {
        var baseManifest = Manifest(new FullBackupMember(FullBackupMemberKind.Database, string.Empty, 4096, new byte[32]));
        using var baseline = new MemoryStream();
        PvBakFullFormat.WriteManifestAsync(baseline, baseManifest).GetAwaiter().GetResult();
        var nameLength = targetLength - checked((int)baseline.Length - 16);
        if (nameLength < 0) throw new InvalidOperationException("Tamanho de teste abaixo do manifesto base.");
        return baseManifest with { FormatVersion = 2, Members = [baseManifest.Database with { Name = new string('x', nameLength) }] };
    }

    private static int JsonBytes(FullBackupManifest manifest)
    {
        using var stream = new MemoryStream();
        PvBakFullFormat.WriteHeaderV2Async(stream, manifest).GetAwaiter().GetResult();
        return checked((int)BinaryPrimitives.ReadUInt32LittleEndian(stream.ToArray().AsSpan(36, 4)));
    }

    private static byte[] TestKey(byte value = 0x51) => Enumerable.Repeat(value, 32).ToArray();

    private static EnvelopeContext Context(FullBackupManifest manifest) =>
        new(EnvelopePurpose.BackupMetadata, Guid.NewGuid(), manifest.SchemaVersion, manifest.BackupId, manifest.VaultId);

    private static async Task<MemoryStream> WriteV2ContainerAsync(FullBackupManifest manifest, ICryptoService crypto, EnvelopeContext context, byte[] key)
    {
        var stream = new MemoryStream();
        await PvBakFullFormat.WriteHeaderV2Async(stream, manifest);
        await stream.WriteAsync(new byte[checked((int)manifest.Database.Bytes)]);
        await PvBakFullFormat.WriteManifestV2Async(stream, manifest, crypto, context, key);
        return stream;
    }

    private static async Task<byte[]> V2HeaderBytesAsync(FullBackupManifest manifest)
    {
        using var stream = new MemoryStream();
        await PvBakFullFormat.WriteHeaderV2Async(stream, manifest);
        return stream.ToArray();
    }

    private static async Task<PvBakFullHeader> ReadV2HeaderAsync(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return await PvBakFullFormat.ReadHeaderAsync(stream);
    }

    private static void SwapFrames(byte[] bytes, int framesStart)
    {
        var firstLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(framesStart, 4)));
        var secondStart = framesStart + 4 + firstLength;
        var secondLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(secondStart, 4)));
        Assert.Equal(firstLength, secondLength);
        var first = bytes.AsSpan(framesStart, firstLength + 4).ToArray();
        var second = bytes.AsSpan(secondStart, secondLength + 4).ToArray();
        second.CopyTo(bytes, framesStart);
        first.CopyTo(bytes, secondStart);
    }

    private static byte[][] ReadEncodedEnvelopes(byte[] bytes, int start, int count)
    {
        var frames = new byte[count][];
        for (var index = 0; index < count; index++)
        {
            var length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(start, 4)));
            frames[index] = bytes.AsSpan(start + 4, length).ToArray();
            start += 4 + length;
        }
        return frames;
    }

    private static FullBackupMember Document(long bytes, out Guid contentId, out Guid documentId)
    {
        contentId = Guid.NewGuid();
        documentId = Guid.NewGuid();
        return new FullBackupMember(FullBackupMemberKind.Document, PvBakFullFormat.DocumentMemberName(contentId),
            bytes, new byte[32], documentId, contentId);
    }

    private static async Task<byte[]> RawAsync(FullBackupManifest manifest)
    {
        using var stream = new MemoryStream();
        await PvBakFullFormat.WriteManifestAsync(stream, manifest);
        return stream.ToArray();
    }

    private static async Task<string> ManifestJsonAsync(FullBackupManifest manifest)
    {
        var raw = await RawAsync(manifest);
        return Encoding.UTF8.GetString(raw.AsSpan(16));
    }

    private static string DatabaseJson(long bytes) =>
        $$"""{"kind":"database","name":"vault.db","bytes":{{bytes}},"sha256":"{{new string('0', 64)}}"}""";

    private static string DocumentJson(Guid contentId, Guid documentId, long bytes) =>
        $$"""{"kind":"document","name":"x.pvdoc","bytes":{{bytes}},"sha256":"{{new string('0', 64)}}","documentId":"{{documentId}}","contentId":"{{contentId}}"}""";

    private static string ManifestJson(string members) =>
        $$"""{"formatVersion":1,"backupId":"{{Guid.NewGuid()}}","vaultId":"{{Guid.NewGuid()}}","createdUtc":"2026-09-10T10:00:00.0000000+00:00","schemaVersion":2,"members":[{{members}}]}""";

    private static async Task<FullBackupManifest> ReadJsonAsync(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var head = new byte[16];
        MagicBytes.CopyTo(head, 0);
        head[10] = PvBakFullFormat.FormatVersion;
        head[11] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(12, 4), body.Length);
        using var stream = new MemoryStream([.. head, .. body]);
        return await PvBakFullFormat.ReadManifestAsync(stream);
    }
}
