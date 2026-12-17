// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.App.Presentation;

public enum DocumentSort
{
    RecentFirst = 0,
    NameAscending = 1,
    LargestFirst = 2
}
