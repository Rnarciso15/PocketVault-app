// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketVault.Core.Persistence;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Persistence;

/// <summary>Guarda exclusivamente o URI escolhido, em <c>config/server.json</c> no diretório de dados local.</summary>
public sealed class JsonDesktopServerEndpointStore : IDesktopServerEndpointStore
{
    private readonly string _path;
    private readonly bool _allowLoopbackHttp;

    public JsonDesktopServerEndpointStore(string? path = null, bool allowLoopbackHttp = false)
    {
        _path = Path.GetFullPath(path ?? AppDataVaultPaths.ResolveUnderRoot("config", "server.json"));
        var root = Path.GetFullPath(AppDataVaultPaths.Root);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!_path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A configuração do servidor tem de ficar no diretório de dados local.", nameof(path));
        _allowLoopbackHttp = allowLoopbackHttp;
    }

    public async Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return null;
        try
        {
            await using var stream = File.OpenRead(_path);
            using var document = await JsonDocument.ParseAsync(stream, default, cancellationToken).ConfigureAwait(false);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || document.RootElement.EnumerateObject().Any(property => property.Name != "serverUri")
                || !document.RootElement.TryGetProperty("serverUri", out var uri) || uri.ValueKind != JsonValueKind.String)
                return null;
            return Validate(uri.GetString());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public async Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var checkedEndpoint = Validate(endpoint.Address.OriginalString)
            ?? throw new ArgumentException("O endereço do servidor é inválido.", nameof(endpoint));
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, new FileModel(checkedEndpoint.Address.AbsoluteUri), cancellationToken: cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, _path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private DesktopServerEndpoint? Validate(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var address)
            || !string.IsNullOrEmpty(address.UserInfo) || !string.IsNullOrEmpty(address.Query)
            || !string.IsNullOrEmpty(address.Fragment) || string.IsNullOrEmpty(address.Host)) return null;
        if (address.Scheme == Uri.UriSchemeHttps) return new DesktopServerEndpoint(address);
        if (_allowLoopbackHttp && address.Scheme == Uri.UriSchemeHttp && IsLoopback(address)) return new DesktopServerEndpoint(address);
        return null;
    }

    private static bool IsLoopback(Uri address) => address.IsLoopback
        || (IPAddress.TryParse(address.Host, out var ip) && IPAddress.IsLoopback(ip));

    private sealed record FileModel([property: JsonPropertyName("serverUri")] string ServerUri);
}
