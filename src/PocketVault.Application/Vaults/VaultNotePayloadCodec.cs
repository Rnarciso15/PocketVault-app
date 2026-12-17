// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Core.Notes;
using PocketVault.Core.Cryptography;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Serialises a note to the bytes that get encrypted, padded so the envelope size says less
/// about the note than it otherwise would.
/// </summary>
/// <remarks>
/// Notes range from a few hundred bytes to tens of KiB, so the ladder starts finer than the entry
/// codec's and grows geometrically: the size still leaks only an order of magnitude.
/// </remarks>
internal static class VaultNotePayloadCodec
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly int[] Buckets = [512, 1024, 2048, 4096, 8192, 16384, 32768, 65536];
    private const int LargestBucket = 65536;

    public static byte[] Serialize(Note note)
    {
        note.Validate();
        return Pad(new Payload(note.Id, note.Title, note.Content, note.Category,
            note.CreatedUtc.ToUnixTimeMilliseconds(), note.UpdatedUtc.ToUnixTimeMilliseconds()));
    }

    public static Note Deserialize(ReadOnlySpan<byte> plaintext, long revision)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(plaintext, Options)
                ?? throw new VaultFormatException("The encrypted note payload is invalid.");
            var note = new Note(
                payload.Id,
                payload.Title ?? throw new VaultFormatException("The encrypted note payload is invalid."),
                payload.Content ?? throw new VaultFormatException("The encrypted note payload is invalid."),
                payload.Category,
                DateTimeOffset.FromUnixTimeMilliseconds(payload.CreatedUtc),
                DateTimeOffset.FromUnixTimeMilliseconds(payload.UpdatedUtc),
                revision);
            note.Validate();
            return note;
        }
        catch (JsonException) { throw new VaultFormatException("The encrypted note payload is invalid."); }
        catch (ArgumentOutOfRangeException) { throw new VaultFormatException("The encrypted note payload is invalid."); }
        catch (NoteFormatException exception) { throw new VaultFormatException(exception.Message); }
    }

    private static byte[] Pad(Payload payload)
    {
        var bare = JsonSerializer.SerializeToUtf8Bytes(payload, Options);
        var target = Bucket(bare.Length);
        var padding = Math.Max(0, target - bare.Length);
        // Padding is itself serialised, so adding it changes the length; two passes converge in
        // practice and the attempt limit exists only so this can never loop.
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

    private sealed record Payload(Guid Id, string? Title, string? Content, string? Category, long CreatedUtc, long UpdatedUtc, string? Pad = null);
}
