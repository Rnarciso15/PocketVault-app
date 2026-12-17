// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Core.Import;

public enum ImportRejectionReason
{
    /// <summary>No title, and nothing usable to build one from.</summary>
    EmptyName,

    /// <summary>A field is longer than the vault allows.</summary>
    FieldTooLong,

    /// <summary>The row is not a login (Bitwarden note, card or identity): nothing sensible to store as a password entry.</summary>
    NotALogin
}

/// <summary>
/// Why one row was refused. Carries the record number, field and the two numbers, never the value itself.
/// </summary>
public sealed record ImportRowRejection(int RecordNumber, ImportRejectionReason Reason, LoginEntryField? Field, int Limit, int Actual);

/// <summary>
/// A row skipped because the vault, or an earlier row in the file, already had that host and
/// user name. Never carries a password.
/// </summary>
/// <remarks>The comparison ignores the password and keeps the first row, so the user needs the list to audit the choice.</remarks>
public sealed record ImportSkippedDuplicate(int RecordNumber, string Host, string Username);

/// <summary>
/// A snapshot while an import runs. <paramref name="Percent"/> is how much of the file has been
/// read (counting rows first would read a plaintext-password file twice).
/// </summary>
public sealed record ImportProgress(int Processed, int Imported, int SkippedDuplicates, int Rejected, int Percent);

/// <summary>
/// What an import actually did. A cancelled import still returns one (committed entries are permanent).
/// </summary>
public sealed record ImportReport(
    ImportFormat Format,
    int Imported,
    IReadOnlyList<ImportSkippedDuplicate> Duplicates,
    int Rejected,
    int CarriedTotp,
    bool Cancelled,
    IReadOnlyList<ImportRowRejection> Rejections)
{
    /// <summary>Derived from the list so the two cannot drift apart.</summary>
    public int SkippedDuplicates => Duplicates.Count;
    public int Processed => Imported + SkippedDuplicates + Rejected;
}

/// <summary>
/// What a conflict resolution did. <paramref name="Missing"/> counts rows whose matching
/// entry was not found in the vault — deleted between the import and the decision, or the
/// file changed underneath.
/// </summary>
public sealed record ImportConflictResolution(int Applied, int Unchanged, int Missing, IReadOnlySet<int>? MissingRecordNumbers = null);
