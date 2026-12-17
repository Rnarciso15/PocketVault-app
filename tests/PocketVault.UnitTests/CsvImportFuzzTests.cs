// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Import;

namespace PocketVault.UnitTests;

/// <summary>
/// Fuzzing determinístico do leitor CSV e do mapeador de importação (Fase G do plano de análises, 2026-12-16): entradas
/// aleatórias enviesadas para os caracteres especiais do RFC 4180. A única falha admitida é <see cref="InvalidDataException"/>,
/// documentada; qualquer outra exceção, ciclo infinito ou erro do mapeador é um defeito. Só dados sintéticos.
/// </summary>
public sealed class CsvImportFuzzTests
{
    private static readonly char[] Alphabet = ['"', '"', '"', ',', ',', '\r', '\n', '\n', ' ', 'a', 'b', 'Z', '0', '\0', '﻿', '\t', ';', '\\', 'é', '\ud83d', '\ude00', 'x'];
    private const string GoogleHeader = "name,url,username,password,note\n";

    private static string Random(System.Random rng, int length)
    {
        var chars = new char[length];
        for (var i = 0; i < length; i++) chars[i] = rng.Next(10) == 0 ? (char)rng.Next(0x20, 0x7f) : Alphabet[rng.Next(Alphabet.Length)];
        return new string(chars);
    }

    private static int Drain(string text, int maxField = 64, int maxFields = 8, bool rethrow = false)
    {
        using var reader = new CsvRecordReader(new StringReader(text), maxField, maxFields);
        var records = 0;
        try
        {
            while (reader.TryReadRecord())
            {
                records++;
                Assert.InRange(reader.Current.Count, 1, maxFields);
                Assert.All(reader.Current, field => Assert.True(field.Length <= maxField));
                if (ImportColumnMap.TryDetect(reader.Current, out var map))
                    Assert.NotNull(map);
                Assert.True(records <= text.Length + 1, "O leitor devolveu mais registos do que caracteres.");
            }
        }
        catch (InvalidDataException) when (!rethrow) { }
        return records;
    }

    [Fact]
    public void Random_text_never_throws_anything_but_InvalidDataException_and_always_terminates()
    {
        var rng = new System.Random(20261216);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        var iterations = 0;
        while (DateTime.UtcNow < deadline)
        {
            Drain(Random(rng, rng.Next(0, 300)));
            iterations++;
        }
        Assert.True(iterations > 1000, $"Poucas iterações ({iterations}).");
    }

    [Fact]
    public void Mapper_survives_random_rows_against_a_detected_header()
    {
        var rng = new System.Random(42);
        Assert.True(ImportColumnMap.TryDetect(["name", "url", "username", "password", "note"], out var map));
        for (var i = 0; i < 20_000; i++)
        {
            var fields = Enumerable.Range(0, rng.Next(0, 9)).Select(_ => Random(rng, rng.Next(0, 40))).ToArray();
            var outcome = ImportRowMapper.Map(map, fields, i + 1);
            Assert.True(outcome.Entry is not null ^ outcome.Rejection is not null, "Cada linha tem de dar uma entrada ou uma rejeição, nunca ambas nem nenhuma.");
        }
    }

    [Fact]
    public void Every_truncation_and_single_character_mutation_of_a_valid_export_is_handled()
    {
        var valid = GoogleHeader + "site,https://example.invalid,user,\"pa,ss\"\"word\",\"line1\r\nline2\"\n";
        for (var length = 0; length <= valid.Length; length++) Drain(valid[..length]);
        foreach (var replacement in Alphabet.Distinct())
            for (var index = 0; index < valid.Length; index++)
                Drain(valid.Remove(index, 1).Insert(index, replacement.ToString()));
    }

    [Fact]
    public void Oversized_fields_and_records_are_refused_with_the_documented_exception()
    {
        Assert.Throws<InvalidDataException>(() => Drain(new string('a', 100), maxField: 64, rethrow: true));
        Assert.Throws<InvalidDataException>(() => Drain(string.Join(',', Enumerable.Repeat("a", 20)), maxFields: 8, rethrow: true));
        Assert.Throws<InvalidDataException>(() => Drain("\"abc", rethrow: true));
        Assert.Throws<InvalidDataException>(() => Drain("\"abc\"x", rethrow: true));
    }
}
