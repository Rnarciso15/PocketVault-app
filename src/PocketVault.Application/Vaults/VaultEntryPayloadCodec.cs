// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

internal static class VaultEntryPayloadCodec
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly int[] Buckets = [256, 512, 1024, 2048, 4096];
    private const int LargestBucket = 4096;

    /// <summary>
    /// Serializa a entrada. <paramref name="unknown"/> são os membros desconhecidos da mesma entrada (ADR-0062),
    /// escritos depois de <c>pad</c>. Se não for seguro preservá-los, lança <see cref="EntryNotPreservableException"/>.
    /// </summary>
    public static byte[] Serialize(LoginEntry entry, UnknownPayloadMembers? unknown = null)
    {
        Validate(entry);
        if (unknown?.Blocked == true) throw new EntryNotPreservableException();
        return Pad(new Payload(
            entry.Id, entry.Name, entry.Username, entry.Password, entry.Url, entry.Notes,
            entry.Category, entry.Tags.ToArray(), entry.IsFavorite) { Extra = unknown?.Members });
    }

    public static LoginEntry Deserialize(ReadOnlySpan<byte> plaintext, long revision) =>
        Deserialize(plaintext, revision, out _);

    public static LoginEntry Deserialize(ReadOnlySpan<byte> plaintext, long revision, out UnknownPayloadMembers? unknown)
    {
        unknown = null;
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(plaintext, Options)
                ?? throw new VaultFormatException("The encrypted entry payload is invalid.");
            var entry = new LoginEntry(payload.Id, payload.Name ?? throw new VaultFormatException("The encrypted entry payload is invalid."),
                payload.Username ?? throw new VaultFormatException("The encrypted entry payload is invalid."),
                payload.Password ?? throw new VaultFormatException("The encrypted entry payload is invalid."),
                payload.Url ?? throw new VaultFormatException("The encrypted entry payload is invalid."),
                payload.Notes ?? throw new VaultFormatException("The encrypted entry payload is invalid."),
                payload.Category, payload.Tags ?? [], payload.IsFavorite, revision);
            Validate(entry);
            unknown = UnknownPayloadMembers.From(payload.Extra, plaintext);
            return entry;
        }
        catch (JsonException)
        {
            throw new VaultFormatException("The encrypted entry payload is invalid.");
        }
    }

    /// <summary>
    /// Enche o texto simples até ao próximo escalão antes de cifrar.
    /// </summary>
    /// <remarks>Os escalões são grosseiros de propósito: o tamanho do envelope revela só a ordem de grandeza.</remarks>
    private static byte[] Pad(Payload payload)
    {
        var bare = JsonSerializer.SerializeToUtf8Bytes(payload, Options);
        var target = Bucket(bare.Length);
        // O comprimento cresce linearmente com o enchimento, portanto duas passagens chegam;
        // o limite existe para não haver ciclo se alguma vez deixar de ser verdade.
        var padding = Math.Max(0, target - bare.Length);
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

    private static void Validate(LoginEntry entry)
    {
        // Storage stays the enforcing authority; LoginEntryLimits only shares the numbers so
        // the editor can name the offending field instead of reporting a generic failure.
        if (entry.Id == Guid.Empty || string.IsNullOrWhiteSpace(entry.Name) ||
            entry.Username is null || entry.Password is null || entry.Url is null || entry.Notes is null ||
            entry.Tags.Any(string.IsNullOrWhiteSpace) ||
            LoginEntryLimits.FindViolation(entry) is not null)
            throw new VaultFormatException("The entry is invalid.");
    }

    // `Pad` só existe para o tamanho do envelope não denunciar o tamanho do conteúdo. É
    // ignorado na leitura, e uma build anterior a este campo descarta-o como membro
    // desconhecido — por isso o enchimento é aditivo e não muda o formato (ADR-0014).
    private sealed record Payload(Guid Id, string? Name, string? Username, string? Password, string? Url, string? Notes, string? Category, string[]? Tags, bool IsFavorite, string? Pad = null)
    {
        // Membros desconhecidos (ADR-0062 Fase 0). O System.Text.Json escreve os dados de extensão depois de
        // todas as propriedades, incluindo `pad`; o cliente do browser reproduz essa ordem.
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra { get; init; }
    }
}
