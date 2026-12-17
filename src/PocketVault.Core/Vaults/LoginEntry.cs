// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Vaults;

/// <summary>Decrypted login record. Callers must minimise its lifetime.</summary>
public sealed record LoginEntry(
    Guid Id,
    string Name,
    string Username,
    string Password,
    string Url,
    string Notes,
    string? Category,
    IReadOnlyList<string> Tags,
    bool IsFavorite,
    long Revision);

public enum LoginEntryField { Name, Username, Password, Url, Notes, Category, TagCount, TagLength }

public sealed record LoginEntryLimitViolation(LoginEntryField Field, int Limit, int Actual);

/// <summary>
/// The single source of truth for entry field bounds. The storage codec enforces them and
/// the presentation layer reads them so a rejected save can name the field and the limit
/// instead of reporting a generic failure.
/// </summary>
public static class LoginEntryLimits
{
    public const int Name = 512;
    public const int Username = 2048;
    public const int Password = 4096;
    public const int Url = 4096;
    public const int Notes = 65536;
    public const int Category = 512;
    public const int TagCount = 128;
    public const int TagLength = 256;

    /// <summary>Returns the first exceeded bound, or null when every field fits.</summary>
    public static LoginEntryLimitViolation? FindViolation(LoginEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Name?.Length > Name) return new(LoginEntryField.Name, Name, entry.Name.Length);
        if (entry.Username?.Length > Username) return new(LoginEntryField.Username, Username, entry.Username.Length);
        if (entry.Password?.Length > Password) return new(LoginEntryField.Password, Password, entry.Password.Length);
        if (entry.Url?.Length > Url) return new(LoginEntryField.Url, Url, entry.Url.Length);
        if (entry.Notes?.Length > Notes) return new(LoginEntryField.Notes, Notes, entry.Notes.Length);
        if (entry.Category?.Length > Category) return new(LoginEntryField.Category, Category, entry.Category.Length);
        if (entry.Tags is null) return null;
        if (entry.Tags.Count > TagCount) return new(LoginEntryField.TagCount, TagCount, entry.Tags.Count);
        var longest = entry.Tags.Where(tag => tag is not null).Select(tag => tag.Length).DefaultIfEmpty(0).Max();
        return longest > TagLength ? new(LoginEntryField.TagLength, TagLength, longest) : null;
    }
}
