// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;

namespace PocketVault.App.Presentation;

/// <summary>One row in the note list. Titles only: content is decrypted when a note is opened.</summary>
public sealed record NoteListItem(Guid Id, string Title, string? Category, DateTimeOffset UpdatedUtc)
{
    public string Subtitle => string.IsNullOrWhiteSpace(Category)
        ? $"Alterada {UpdatedUtc.ToLocalTime():dd/MM/yyyy HH:mm}"
        : $"{Category} · {UpdatedUtc.ToLocalTime():dd/MM/yyyy HH:mm}";
}
