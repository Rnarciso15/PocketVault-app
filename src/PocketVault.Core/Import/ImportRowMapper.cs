// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Core.Import;

/// <summary>One mapped row: an entry to import, or the reason it was refused.</summary>
public readonly record struct ImportRowOutcome(LoginEntry? Entry, ImportRowRejection? Rejection, bool CarriedTotp);

public static class ImportRowMapper
{
    /// <summary>The label a future TOTP feature can search for to migrate these deterministically.</summary>
    public const string TotpNotePrefix = "TOTP (importado): ";

    public static ImportRowOutcome Map(ImportColumnMap map, IReadOnlyList<string> fields, int recordNumber)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(fields);

        // Bitwarden also exports notes, cards and identities; an empty type is read as a login.
        var type = Cell(fields, map.Type).Trim();
        if (type.Length > 0 && !string.Equals(type, "login", StringComparison.OrdinalIgnoreCase))
            return new ImportRowOutcome(null, new ImportRowRejection(recordNumber, ImportRejectionReason.NotALogin, null, 0, 0), false);

        // A Bitwarden item may list several URIs, one per line: the first one is the entry's address.
        var url = FirstLine(Cell(fields, map.Url)).Trim();
        var username = Cell(fields, map.Username);
        var password = Cell(fields, map.Password);
        var notes = Cell(fields, map.Notes);
        var otp = Cell(fields, map.OtpAuth).Trim();

        var name = BuildName(Cell(fields, map.Name), url, username);
        if (name is null)
            return new ImportRowOutcome(null, new ImportRowRejection(recordNumber, ImportRejectionReason.EmptyName, null, 0, 0), false);

        var carriedTotp = otp.Length > 0;
        if (carriedTotp)
        {
            // Nothing is dropped silently: with no TOTP field, the secret rides in the notes under a fixed label.
            notes = notes.Length == 0 ? TotpNotePrefix + otp : notes + "\n\n" + TotpNotePrefix + otp;
        }

        var entry = new LoginEntry(
            Id: Guid.Empty,          // VaultService assigns it; ID generation is a crypto boundary
            Name: name,
            Username: username,
            Password: password,
            Url: url,
            Notes: notes,
            Category: Folder(Cell(fields, map.Folder)),   // never "Sem pasta": the UI reserves that as a pseudo-folder
            Tags: [],
            IsFavorite: false,
            Revision: 0);

        var violation = LoginEntryLimits.FindViolation(entry);
        if (violation is not null)
        {
            // Refused rather than truncated: silently shortening a password or dropping a second factor is worse.
            return new ImportRowOutcome(null,
                new ImportRowRejection(recordNumber, ImportRejectionReason.FieldTooLong, violation.Field, violation.Limit, violation.Actual),
                carriedTotp);
        }

        return new ImportRowOutcome(entry, null, carriedTotp);
    }

    private static string? Folder(string value)
    {
        var trimmed = value.Trim();
        // «Root» is KeePassXC's unnamed top group; «Todas» and «Sem pasta» are pseudo-folders the UI reserves.
        string[] reserved = ["Root", "Todas", "Sem pasta"];
        return trimmed.Length == 0 || reserved.Contains(trimmed, StringComparer.OrdinalIgnoreCase) ? null : trimmed;
    }

    private static string FirstLine(string value)
    {
        var end = value.IndexOfAny(['\r', '\n']);
        return end < 0 ? value : value[..end];
    }

    /// <summary>
    /// The codec refuses an entry with no name; the host is what the user recognises, so it is tried first.
    /// </summary>
    private static string? BuildName(string title, string url, string username)
    {
        var trimmed = title.Trim();
        if (trimmed.Length > 0) return trimmed;

        var host = WebsiteAddress.Host(url);
        if (!string.IsNullOrEmpty(host)) return host;
        if (url.Length > 0) return url.Length <= LoginEntryLimits.Name ? url : url[..LoginEntryLimits.Name];

        var user = username.Trim();
        return user.Length > 0 ? user : null;
    }

    /// <summary>
    /// A missing column or a ragged row yields an empty string, never null: the payload
    /// codec throws on a null field, and one short row must not abort the whole import.
    /// </summary>
    private static string Cell(IReadOnlyList<string> fields, int index) =>
        index >= 0 && index < fields.Count ? fields[index] ?? string.Empty : string.Empty;
}
