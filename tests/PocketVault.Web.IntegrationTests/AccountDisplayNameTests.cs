// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Nome e Apelido do registo (ADR-0086 §11, P-12): obrigatórios, 1 a 64 caracteres cada, NFC, sem controlo nem email.</summary>
public sealed class AccountDisplayNameTests
{
    [Theory]
    [InlineData("Ana", "Silva", "Ana Silva")]
    [InlineData("  Ana  ", "\tSilva ", "Ana Silva")]
    [InlineData("José", "Antunes", "José Antunes")]
    public void Valid_names_are_trimmed_and_composed(string first, string last, string expected)
    {
        Assert.True(AccountDisplayName.TryCompose(first, last, out var name));
        Assert.Equal(expected, name);
    }

    [Fact]
    public void Decomposed_accents_are_normalised_to_nfc_so_the_same_name_never_has_two_forms()
    {
        Assert.True(AccountDisplayName.TryCompose("José", "Antunes", out var name));
        Assert.Equal("José Antunes", name);
        Assert.Equal("José Antunes".Normalize(System.Text.NormalizationForm.FormC), name);
    }

    [Theory]
    [InlineData(null, "Silva")]
    [InlineData("Ana", null)]
    [InlineData("", "Silva")]
    [InlineData("Ana", "   ")]
    [InlineData("Ana\u0000", "Silva")]
    [InlineData("Ana", "Sil\nva")]
    [InlineData("An​a", "Silva")]
    [InlineData("ana@exemplo.invalid", "Silva")]
    [InlineData("Ana", "silva@exemplo.invalid")]
    public void Missing_blank_control_invisible_or_email_like_parts_are_refused(string? first, string? last)
    {
        Assert.False(AccountDisplayName.TryCompose(first, last, out var name));
        Assert.Null(name);
    }

    [Fact]
    public void Each_part_has_a_limit_of_64_characters()
    {
        Assert.True(AccountDisplayName.TryCompose(new string('A', 64), new string('B', 63), out var name));
        Assert.Equal(AccountDisplayName.MaximumLength, name!.Length);
        // A coluna do nome tem 128 caracteres: duas partes de 64 não cabem juntas.
        Assert.False(AccountDisplayName.TryCompose(new string('A', 64), new string('B', 64), out _));
        Assert.False(AccountDisplayName.TryCompose(new string('A', 65), "B", out _));
        Assert.False(AccountDisplayName.TryCompose("A", new string('B', 65), out _));
    }

    [Theory]
    [InlineData("Ana Silva", true)]
    [InlineData("Ana", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("ana@exemplo.invalid", false)]
    public void A_composed_name_is_revalidated_by_the_service_boundary(string? composed, bool expected) =>
        Assert.Equal(expected, AccountDisplayName.IsValid(composed));

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("ana@exemplo.invalid", true)]
    [InlineData("Ana Silva", false)]
    public void Existing_accounts_without_a_real_name_are_shown_as_having_no_name(string? stored, bool noName) =>
        Assert.Equal(noName, AccountDisplayName.IsMissing(stored));
}
