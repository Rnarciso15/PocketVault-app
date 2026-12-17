// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Import;

namespace PocketVault.Infrastructure.Import;

public sealed class FileImportOpener : IImportFileOpener
{
    public Stream OpenRead(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.SequentialScan | FileOptions.Asynchronous);
    }
}
