// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Updates;

public sealed record DownloadedUpdatePackage(string InstallerPath, string ManifestPath, string SignaturePath);
