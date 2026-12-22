// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Input;
using PocketVault.App.Presentation;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Core.Lifecycle;
using PocketVault.Application.Documents;
using PocketVault.Application.Import;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;
using PocketVault.App.Localization;
namespace PocketVault.App;

/// <summary>
/// Why an unlock attempt ended. The locked screen uses it to decide what to wipe: a typed
/// master password is only worth discarding once it has actually been tried against the vault.
/// </summary>
/// <summary>Um aviso no ecrã bloqueado. Texto de apresentação; nunca contém um segredo.</summary>
public sealed record LockNotice(NoticeKind Kind, string Title, string Detail);

public enum UnlockOutcome { Unlocked, Rejected, ConfirmationMismatch, MissingPassword, Ignored, AwaitingSecondFactor }

public sealed record CategorySummary(string Name, int Count);

public sealed record EntryListItem(Guid Id, long Revision, string Name, string Username, string Category, bool IsFavorite, string? Host)
{
    /// <summary>Spoken label for the list row; the record default would read out the entry ID.</summary>
    public string AccessibleName =>
        Name + (string.IsNullOrWhiteSpace(Username) ? "" : ", " + Username) + ", " + Category + (IsFavorite ? Loc.Get("Favorites_FavoriteSuffix") : "");
}
