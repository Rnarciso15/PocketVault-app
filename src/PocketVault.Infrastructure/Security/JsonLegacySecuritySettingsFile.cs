// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Security;
using PocketVault.Core.Security;

namespace PocketVault.Infrastructure.Security;

public sealed class JsonLegacySecuritySettingsFile : ILegacySecuritySettingsFile
{
    private readonly string _path;

    public JsonLegacySecuritySettingsFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    public AutoLockSettings? Read()
    {
        try
        {
            return File.Exists(_path) ? System.Text.Json.JsonSerializer.Deserialize<AutoLockSettings>(File.ReadAllBytes(_path)) : null;
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Delete()
    {
        // Best effort: se não conseguir apagar, o cofre já é a fonte e o ficheiro deixa de ser
        // lido. Falhar a gravação por causa disto seria pior do que a fuga que resta.
        try { if (File.Exists(_path)) File.Delete(_path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
