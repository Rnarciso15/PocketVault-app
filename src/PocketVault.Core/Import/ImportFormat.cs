// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Import;

public enum ImportFormat
{
    /// <summary>Google Password Manager, including the export Chrome produces.</summary>
    GooglePasswordManager,
    IcloudPasswords,

    /// <summary>Bitwarden CSV export (also Vaultwarden): folder, type, name, login_uri/username/password/totp.</summary>
    Bitwarden,

    /// <summary>KeePassXC CSV export: Group, Title, Username, Password, URL, Notes, TOTP.</summary>
    KeePassXc
}

/// <summary>
/// Where each field sits in a recognised export. An index of <see cref="Absent"/> means the
/// column is not present, which the mapper reads as an empty value rather than an error.
/// </summary>
public sealed class ImportColumnMap
{
    public const int Absent = -1;

    private ImportColumnMap(ImportFormat format, int name, int url, int username, int password, int notes, int otpAuth, int folder = Absent, int type = Absent)
    {
        Folder = folder;
        Type = type;
        Format = format;
        Name = name;
        Url = url;
        Username = username;
        Password = password;
        Notes = notes;
        OtpAuth = otpAuth;
    }

    public ImportFormat Format { get; }
    public int Name { get; }
    public int Url { get; }
    public int Username { get; }
    public int Password { get; }
    public int Notes { get; }
    public int OtpAuth { get; }

    /// <summary>Folder/group column (Bitwarden «folder», KeePassXC «group»); becomes the entry category.</summary>
    public int Folder { get; }

    /// <summary>Item type column (Bitwarden «type»): only «login» rows are imported.</summary>
    public int Type { get; }

    /// <summary>
    /// Recognises a header row. Detection is deliberately closed: an unrecognised header is refused,
    /// since a wrong guess would write a password into a field rendered in plain text.
    /// </summary>
    public static bool TryDetect(IReadOnlyList<string> header, out ImportColumnMap map)
    {
        map = null!;
        if (header is null || header.Count == 0) return false;

        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < header.Count; index++)
        {
            var key = Normalise(header[index]);
            if (key.Length == 0) continue;
            // A repeated column name makes every mapping ambiguous, so fail closed.
            if (!columns.TryAdd(key, index)) return false;
        }

        // Bitwarden and KeePassXC carry columns the other formats never have, so they are tried first and
        // the iCloud detection refuses a header with a «group» column (it would be a KeePassXC export).
        var bitwarden = TryBuildBitwarden(columns);
        var keepass = TryBuildKeePass(columns);
        if (bitwarden is not null || keepass is not null)
        {
            if (bitwarden is not null && keepass is not null) return false;
            map = (bitwarden ?? keepass)!;
            return true;
        }

        var google = TryBuild(ImportFormat.GooglePasswordManager, columns, "name", ["note", "notes"]);
        var icloud = columns.ContainsKey("group") ? null : TryBuild(ImportFormat.IcloudPasswords, columns, "title", ["notes", "note"]);

        if (google is not null && icloud is not null) return false;   // "name" and "title" cannot both be right

        var detected = google ?? icloud;
        if (detected is null) return false;
        map = detected;
        return true;
    }

    private static ImportColumnMap? TryBuildBitwarden(Dictionary<string, int> columns)
    {
        if (!columns.TryGetValue("login_uri", out var url) || !columns.TryGetValue("login_username", out var username)
            || !columns.TryGetValue("login_password", out var password) || !columns.TryGetValue("name", out var name)
            || !columns.TryGetValue("type", out var type)) return null;
        return new ImportColumnMap(ImportFormat.Bitwarden, name, url, username, password,
            columns.TryGetValue("notes", out var notes) ? notes : Absent,
            columns.TryGetValue("login_totp", out var totp) ? totp : Absent,
            columns.TryGetValue("folder", out var folder) ? folder : Absent, type);
    }

    private static ImportColumnMap? TryBuildKeePass(Dictionary<string, int> columns)
    {
        if (!columns.TryGetValue("group", out var group) || !columns.TryGetValue("title", out var name)
            || !columns.TryGetValue("username", out var username) || !columns.TryGetValue("password", out var password)
            || !columns.TryGetValue("url", out var url)) return null;
        return new ImportColumnMap(ImportFormat.KeePassXc, name, url, username, password,
            columns.TryGetValue("notes", out var notes) ? notes : Absent,
            columns.TryGetValue("totp", out var totp) ? totp : Absent, group);
    }

    private static ImportColumnMap? TryBuild(ImportFormat format, Dictionary<string, int> columns, string titleColumn, string[] noteColumns)
    {
        if (!columns.TryGetValue(titleColumn, out var name)) return null;
        if (!columns.TryGetValue("url", out var url)) return null;
        if (!columns.TryGetValue("username", out var username)) return null;
        if (!columns.TryGetValue("password", out var password)) return null;

        // Google has shipped both "note" and "notes"; the column may be absent.
        var notes = Absent;
        foreach (var candidate in noteColumns)
        {
            if (!columns.TryGetValue(candidate, out var index)) continue;
            notes = index;
            break;
        }

        // Unknown extra columns are ignored on purpose: vendors add columns between versions.
        return new ImportColumnMap(format, name, url, username, password, notes,
            columns.TryGetValue("otpauth", out var otp) ? otp : Absent);
    }

    private static string Normalise(string value) =>
        (value ?? string.Empty).Trim().TrimStart('﻿').Trim().ToLowerInvariant();
}
