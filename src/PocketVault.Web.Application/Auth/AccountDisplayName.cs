// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Text;

namespace PocketVault.Web.Application.Auth;

/// <summary>
/// Nome e Apelido da conta (ADR-0086 §11, P-12). São pedidos em dois campos e guardados compostos em <c>accounts.display_name</c>
/// («Nome Apelido»): cada parte tem 1 a 64 caracteres depois de aparada (e o nome composto no máximo 128), em NFC, sem caracteres de controlo nem invisíveis
/// (formato, separadores) e sem «@» (um nome nunca é confundido com o email, ruling R-17). A validação só depende do que o
/// pedido traz, nunca do estado da conta, por isso não permite enumerar emails.
/// </summary>
public static class AccountDisplayName
{
    public const int MaximumPartLength = 64;
    /// <summary>A coluna <c>accounts.display_name</c> tem 128 caracteres: o nome composto («Nome Apelido») nunca a excede.</summary>
    public const int MaximumLength = 128;

    public static bool TryCompose(string? firstName, string? lastName, out string? displayName)
    {
        displayName = null;
        if (!TryPart(firstName, out var first) || !TryPart(lastName, out var last)) return false;
        var composed = first + " " + last;
        if (composed.Length > MaximumLength) return false;
        displayName = composed;
        return true;
    }

    /// <summary>Revalida um nome já composto (fronteira do serviço de registo e do perfil): forma NFC, tamanho e caracteres.</summary>
    public static bool IsValid(string? displayName)
    {
        if (string.IsNullOrEmpty(displayName) || displayName.Length > MaximumLength || !displayName.IsNormalized(NormalizationForm.FormC)) return false;
        if (displayName != displayName.Trim() || !HasOnlyAllowedCharacters(displayName)) return false;
        var space = displayName.IndexOf(' ');
        return space > 0 && space < displayName.Length - 1;
    }

    /// <summary>Contas anteriores ao nome obrigatório: vazio ou com «@» (o nome era o email) conta como «sem nome», só na leitura.</summary>
    public static bool IsMissing(string? storedDisplayName) =>
        string.IsNullOrWhiteSpace(storedDisplayName) || storedDisplayName.Contains('@');

    private static bool TryPart(string? value, out string part)
    {
        part = "";
        if (string.IsNullOrWhiteSpace(value)) return false;
        string normalized;
        try { normalized = value.Trim().Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return false; }
        if (normalized.Length is < 1 or > MaximumPartLength || !HasOnlyAllowedCharacters(normalized)) return false;
        part = normalized;
        return true;
    }

    private static bool HasOnlyAllowedCharacters(string value)
    {
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.Value == ' ') continue;
            if (Rune.IsControl(rune) || rune.Value == '@') return false;
            switch (Rune.GetUnicodeCategory(rune))
            {
                case UnicodeCategory.Format: case UnicodeCategory.LineSeparator: case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.SpaceSeparator: case UnicodeCategory.OtherNotAssigned: case UnicodeCategory.PrivateUse:
                case UnicodeCategory.Surrogate:
                    return false;
            }
        }
        return true;
    }
}
