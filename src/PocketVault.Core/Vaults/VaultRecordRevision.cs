// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace PocketVault.Core.Vaults;

/// <summary>
/// A revisão de concorrência otimista de um registo: aleatória, nunca um contador.
/// </summary>
/// <remarks>
/// <para>Um contador diria a quem obtivesse o cofre — ou, com sync, a quem alojasse a store —
/// quantas vezes cada password foi alterada (ADR-0014). A concorrência otimista compara valores
/// exatos e nunca os ordena, portanto nada depende de sequência e o custo da aleatoriedade é zero.</para>
/// <para>O limite superior é 2^62 e não <see cref="long.MaxValue"/> porque uma build anterior à
/// introdução deste intervalo ainda faz <c>checked(revision + 1)</c>; com o intervalo inteiro de
/// <see cref="long"/> isso rebentaria.</para>
/// <para>A definição vive no Core porque tem de ser a mesma no cofre local e na store: dois
/// intervalos que divergissem tornariam uma revisão legítima de um lado inválida do outro.</para>
/// </remarks>
public static class VaultRecordRevision
{
    public const long Minimum = 1;
    public const long Maximum = 1L << 62;

    public static bool IsValid(long revision) => revision is >= Minimum and <= Maximum;

    /// <summary>Uma revisão nova, diferente de <paramref name="previous"/> quando este é indicado.</summary>
    public static long Next(long previous = 0)
    {
        Span<byte> bytes = stackalloc byte[8];
        long candidate;
        do
        {
            RandomNumberGenerator.Fill(bytes);
            candidate = (long)(BinaryPrimitives.ReadUInt64LittleEndian(bytes) & ((1UL << 62) - 1)) + 1;
        }
        while (candidate == previous);

        return candidate;
    }

    /// <summary>
    /// Lê uma revisão transportada como texto decimal canónico.
    /// </summary>
    /// <remarks>
    /// O transporte é texto e não um número JSON porque 2^62 não cabe num inteiro seguro de
    /// JavaScript (2^53-1): um cliente browser não conseguiria representar sem perda uma revisão
    /// escrita pelo Desktop. A forma é canónica — sem sinal, sem zeros à esquerda, sem espaços —
    /// para que uma revisão tenha exatamente uma representação.
    /// </remarks>
    public static bool TryParse(string? value, out long revision)
    {
        revision = 0;
        if (string.IsNullOrEmpty(value) || value.Length > 19) return false;
        foreach (var character in value)
        {
            if (character is < '0' or > '9') return false;
        }

        if (value.Length > 1 && value[0] == '0') return false;

        // Publish the parsed value only on full success (long.TryParse writes before the range check).
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || !IsValid(parsed))
            return false;

        revision = parsed;
        return true;
    }

    public static string ToCanonicalString(long revision) => revision.ToString(CultureInfo.InvariantCulture);
}
