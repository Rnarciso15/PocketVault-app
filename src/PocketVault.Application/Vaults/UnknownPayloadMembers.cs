// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;

namespace PocketVault.Application.Vaults;

/// <summary>
/// ADR-0062: uma regravação nunca apaga em silêncio membros do payload que esta versão não conhece.
/// </summary>
/// <remarks>
/// Guardam-se como <see cref="JsonElement"/> e voltam a ser escritos depois de <c>pad</c>. Se não é seguro
/// preservá-los (demasiados, grandes, profundos, chaves repetidas ou <c>minWriter</c> superior ao suportado)
/// o conjunto fica <see cref="Blocked"/>: a entrada é legível mas não regravável. Mesmos limites em
/// <c>unknown-members.js</c> (BrowserCore).
/// </remarks>
internal sealed class UnknownPayloadMembers
{
    public const int SupportedMinWriter = 1;
    public const int MaximumMembers = 16;
    public const int MaximumBytes = 128 * 1024;
    public const int MaximumDepth = 16;

    private UnknownPayloadMembers(Dictionary<string, JsonElement> members, bool blocked)
    {
        Members = members;
        Blocked = blocked;
    }

    public Dictionary<string, JsonElement> Members { get; }

    public bool Blocked { get; }

    /// <summary>Null quando não há membros desconhecidos (o caso normal).</summary>
    public static UnknownPayloadMembers? From(Dictionary<string, JsonElement>? extra, ReadOnlySpan<byte> plaintext)
    {
        if (extra is null || extra.Count == 0) return null;

        var blocked = extra.Count > MaximumMembers;
        long bytes = 0;
        foreach (var (key, value) in extra)
        {
            bytes += key.Length + value.GetRawText().Length + 2;
            if (Depth(value) > MaximumDepth) blocked = true;
            if (key == "minWriter" &&
                (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var writer) || writer > SupportedMinWriter))
                blocked = true;
        }

        if (bytes > MaximumBytes) blocked = true;
        if (!blocked && HasDuplicateUnknownName(extra.Keys, plaintext)) blocked = true;
        return new UnknownPayloadMembers(extra, blocked);
    }

    // O dicionário de extensão só guarda o último valor de uma chave repetida; EnumerateObject vê todas.
    private static bool HasDuplicateUnknownName(IEnumerable<string> unknownNames, ReadOnlySpan<byte> plaintext)
    {
        var unknown = new HashSet<string>(unknownNames, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(plaintext.ToArray());
        foreach (var property in document.RootElement.EnumerateObject())
            if (unknown.Contains(property.Name) && !seen.Add(property.Name)) return true;
        return false;
    }

    private static int Depth(JsonElement element)
    {
        var deepest = 0;
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) deepest = Math.Max(deepest, Depth(item));
        else if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject()) deepest = Math.Max(deepest, Depth(property.Value));
        else return 0;
        return deepest + 1;
    }
}

/// <summary>
/// A entrada contém dados de uma versão mais nova que esta versão não consegue preservar; para não os perder,
/// a gravação é recusada e a entrada fica como estava.
/// </summary>
public sealed class EntryNotPreservableException : Exception
{
    public EntryNotPreservableException()
        : base("This entry contains data from a newer version that cannot be preserved; it was not changed.") { }
}
