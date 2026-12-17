// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Application.Sharing;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Sharing;

/// <summary>
/// Impressões digitais de contactos verificados (ADR-0100), em <c>%LOCALAPPDATA%\PocketVault\sharing\contacts.json</c> através do resolvedor
/// partilhado. Só guarda impressões digitais públicas (nunca chaves privadas nem conteúdo). Escrita atómica (ficheiro temporário + substituição).
/// </summary>
public sealed class FileContactTrustStore(string? path = null) : IContactTrustStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path = path ?? AppDataVaultPaths.ResolveUnderRoot("sharing", "contacts.json");
    private readonly SemaphoreSlim _gate = new(1, 1);

    private static string Key(Guid own, Guid contact) => $"{own:D}>{contact:D}";

    private async Task<Dictionary<string, ContactPin>> LoadAsync(CancellationToken ct)
    {
        if (!File.Exists(_path)) return [];
        try
        {
            await using var stream = File.OpenRead(_path);
            return await JsonSerializer.DeserializeAsync<Dictionary<string, ContactPin>>(stream, Options, ct).ConfigureAwait(false) ?? [];
        }
        catch (JsonException) { return []; }
    }

    public async Task<ContactPin?> GetAsync(Guid ownAccountId, Guid contactAccountId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { return (await LoadAsync(ct).ConfigureAwait(false)).GetValueOrDefault(Key(ownAccountId, contactAccountId)); }
        finally { _gate.Release(); }
    }

    public Task SetAsync(Guid ownAccountId, Guid contactAccountId, ContactPin pin, CancellationToken ct) =>
        MutateAsync(pins => pins[Key(ownAccountId, contactAccountId)] = pin, ct);

    public Task DeleteAsync(Guid ownAccountId, Guid contactAccountId, CancellationToken ct) =>
        MutateAsync(pins => pins.Remove(Key(ownAccountId, contactAccountId)), ct);

    private async Task MutateAsync(Action<Dictionary<string, ContactPin>> change, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var pins = await LoadAsync(ct).ConfigureAwait(false);
            change(pins);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(pins, Options), ct).ConfigureAwait(false);
            File.Move(temporary, _path, overwrite: true);
        }
        finally { _gate.Release(); }
    }
}
