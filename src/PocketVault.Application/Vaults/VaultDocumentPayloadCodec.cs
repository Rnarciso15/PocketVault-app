// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Os metadados de um documento, em bytes prontos a cifrar, com enchimento.
/// </summary>
/// <remarks>
/// O comprimento dos metadados denunciaria quantas entradas o documento tem associadas e o
/// tamanho do nome (o grafo pela porta do lado); a escada geométrica, como a das notas, deixa só a ordem de grandeza.
/// O conteúdo não leva enchimento (o tamanho do ficheiro denunciá-lo-ia na mesma).
/// </remarks>
internal static class VaultDocumentPayloadCodec
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    /// <summary>A escada começa em 2 KiB (e não em 512 como a das notas).</summary>
    /// <remarks>
    /// O corpo mínimo já ocupa cerca de 450 bytes e cada ligação custa 38 bytes em JSON: com um
    /// degrau em 512, poucas ligações mudariam de degrau e o comprimento contaria as entradas.
    /// Com o chão em 2 KiB, até umas quarenta ligações medem o mesmo que um documento sem nenhuma.
    /// </remarks>
    private static readonly int[] Buckets = [2048, 4096, 8192, 16384];
    private const int LargestBucket = 16384;

    public static byte[] Serialize(DocumentMetadata document)
    {
        document.Validate();
        return Pad(new Payload(
            document.DocumentId,
            document.ContentId,
            document.FileName,
            document.Description,
            document.MediaType,
            document.SizeBytes,
            Convert.ToHexString(document.ContentSha256),
            document.TotalChunks,
            document.CreatedUtc.ToUnixTimeMilliseconds(),
            document.UpdatedUtc.ToUnixTimeMilliseconds(),
            [.. document.Links],
            document.CiphertextBytes));
    }

    public static DocumentMetadata Deserialize(ReadOnlySpan<byte> plaintext, long revision)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(plaintext, Options)
                ?? throw new VaultFormatException("The encrypted document payload is invalid.");
            var document = new DocumentMetadata(
                payload.DocumentId,
                payload.ContentId,
                payload.FileName ?? throw new VaultFormatException("The encrypted document payload is invalid."),
                payload.Description,
                payload.MediaType ?? throw new VaultFormatException("The encrypted document payload is invalid."),
                payload.SizeBytes,
                Convert.FromHexString(payload.ContentSha256 ?? throw new VaultFormatException("The encrypted document payload is invalid.")),
                payload.TotalChunks,
                DateTimeOffset.FromUnixTimeMilliseconds(payload.CreatedUtc),
                DateTimeOffset.FromUnixTimeMilliseconds(payload.UpdatedUtc),
                payload.LinkedEntryIds ?? [],
                revision,
                payload.CiphertextBytes);
            document.Validate();
            return document;
        }
        catch (JsonException) { throw new VaultFormatException("The encrypted document payload is invalid."); }
        catch (FormatException) { throw new VaultFormatException("The encrypted document payload is invalid."); }
        catch (ArgumentOutOfRangeException) { throw new VaultFormatException("The encrypted document payload is invalid."); }
        catch (DocumentMetadataException exception) { throw new VaultFormatException(exception.Message); }
    }

    private static byte[] Pad(Payload payload)
    {
        var bare = JsonSerializer.SerializeToUtf8Bytes(payload, Options);
        var target = Bucket(bare.Length);
        var padding = Math.Max(0, target - bare.Length);
        // O enchimento é serializado, logo muda o comprimento: converge em ~2 passagens; o limite evita ciclos.
        for (var attempt = 0; attempt < 4 && padding > 0; attempt++)
        {
            var candidate = JsonSerializer.SerializeToUtf8Bytes(payload with { Pad = new string(' ', padding) }, Options);
            if (candidate.Length == target) return candidate;
            if (candidate.Length > target) { padding -= candidate.Length - target; if (padding <= 0) return bare; continue; }
            padding += target - candidate.Length;
        }
        return bare;
    }

    private static int Bucket(int length)
    {
        foreach (var size in Buckets) if (length <= size) return size;
        var blocks = (length + LargestBucket - 1) / LargestBucket;
        return blocks * LargestBucket;
    }

    private sealed record Payload(
        Guid DocumentId,
        Guid ContentId,
        string? FileName,
        string? Description,
        string? MediaType,
        long SizeBytes,
        string? ContentSha256,
        int TotalChunks,
        long CreatedUtc,
        long UpdatedUtc,
        IReadOnlyList<Guid>? LinkedEntryIds,
        long CiphertextBytes = 0,
        string? Pad = null);
}
