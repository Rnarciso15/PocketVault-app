// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.IntegrationTests;

/// <summary>
/// ADR-0062, Fase 0: uma regravação do Desktop nunca apaga em silêncio os membros do payload que esta versão não
/// conhece, e produz os mesmos bytes que o BrowserCore (vetor fixado em vault-entry-unknown-members-test.mjs).
/// Só dados sintéticos.
/// </summary>
public sealed class EntryUnknownMembersTests
{
    private static readonly byte[] Key = Convert.FromHexString("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
    private static readonly Guid VaultId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly Guid KeyId = Guid.Parse("10213243-5465-7687-98a9-bacbdcedfe0f");
    private static readonly Guid EntryId = Guid.Parse("b2c3d4e5-f607-1829-384a-5b6c7d8e9f01");
    private static readonly AesGcmCryptoService Crypto = new();

    private const string Head = "{\"id\":\"b2c3d4e5-f607-1829-384a-5b6c7d8e9f01\",\"name\":\"Atlas\",\"username\":\"u@example.test\",\"password\":\"synthetic-P4ss\",\"url\":\"https://atlas.example.test\",\"notes\":\"n\",\"category\":null,\"tags\":[],\"isFavorite\":false,\"pad\":\"";
    private const string Tail = "\",\"icon\":{\"v\":1,\"png\":\"iVBORw0KGgo\"},\"future\":[1,2.50,\"x\"]}";

    /// <summary>O texto simples que o BrowserCore escreve para a mesma entrada com os mesmos membros futuros (512 bytes).</summary>
    private static string BrowserPlaintext() => Head + new string(' ', 512 - Head.Length - Tail.Length) + Tail;

    private static VaultHeader Header() => new(2, 1, VaultId, KdfAlgorithm.Argon2id,
        new KdfParameters(256 * 1024, 3, 4), new byte[16], KeyId, [1]);

    private static byte[] Seal(string plaintext)
    {
        var context = new EnvelopeContext(EnvelopePurpose.VaultEntry, KeyId, VaultEnvelopeBinding.Version, EntryId, VaultId);
        return CryptoEnvelopeCodec.Serialize(Crypto.Encrypt(Encoding.UTF8.GetBytes(plaintext), Key, context));
    }

    private static string Open(byte[] envelope) =>
        Encoding.UTF8.GetString(Crypto.Decrypt(CryptoEnvelopeCodec.Deserialize(envelope, VaultId), Key));

    private static async Task<(VaultService Service, VaultAccess Access, Store Store, LoginEntry Entry)> StartAsync(string storedPlaintext)
    {
        var store = new Store(new EncryptedEntry(EntryId, 7, Seal(storedPlaintext)));
        var service = new VaultService(store, new UnusedKeyDerivation(), Crypto);
        var access = new VaultAccess(Header(), new SensitiveBuffer((byte[])Key.Clone()));
        var entry = await service.ReadEntryAsync(access, EntryId);
        Assert.NotNull(entry);
        return (service, access, store, entry);
    }

    [Fact]
    public async Task UpdateKeepsUnknownMembersAndReproducesTheBrowserBytes()
    {
        var (service, access, store, entry) = await StartAsync(BrowserPlaintext());
        using (access)
        {
            await service.UpdateEntryAsync(access, entry);

            Assert.NotNull(store.Written);
            Assert.Equal(BrowserPlaintext(), Open(store.Written));
        }
    }

    [Fact]
    public async Task EditingKnownFieldsStillKeepsEveryUnknownMemberAsWritten()
    {
        var (service, access, store, entry) = await StartAsync(BrowserPlaintext());
        using (access)
        {
            await service.UpdateEntryAsync(access, entry with { Name = "Atlas 2", Notes = "novas notas" });

            var json = Open(store.Written!);
            using var document = JsonDocument.Parse(json);
            Assert.Equal("Atlas 2", document.RootElement.GetProperty("name").GetString());
            Assert.Contains("\"icon\":{\"v\":1,\"png\":\"iVBORw0KGgo\"}", json);
            Assert.Contains("\"future\":[1,2.50,\"x\"]", json);
            Assert.True(json.IndexOf("\"pad\"", StringComparison.Ordinal) < json.IndexOf("\"icon\"", StringComparison.Ordinal),
                "unknown members follow pad, the order the browser also writes");
        }
    }

    [Fact]
    public async Task BatchUpdateKeepsUnknownMembersToo()
    {
        var (service, access, store, entry) = await StartAsync(BrowserPlaintext());
        using (access)
        {
            await service.UpdateEntriesAsync(access, [entry with { Category = "Trabalho" }]);

            var json = Open(store.WrittenBatch!);
            Assert.Contains("\"icon\":{\"v\":1,\"png\":\"iVBORw0KGgo\"}", json);
            Assert.Contains("\"category\":\"Trabalho\"", json);
        }
    }

    [Theory]
    [InlineData(",\"minWriter\":2")]
    [InlineData(",\"minWriter\":\"2\"")]
    [InlineData(",\"a\":1,\"a\":2")]
    [InlineData(",\"minWriter\":2.0")]
    [InlineData(",\"minWriter\":1.5")]
    [InlineData(",\"minWriter\":true")]
    [InlineData(",\"minWriter\":null")]
    [InlineData(",\"minWriter\":[]")]
    [InlineData(",\"minWriter\":99999999999999999999")]
    public async Task AnEntryThisVersionCannotPreserveIsReadableButRefusesToBeOverwritten(string unsafeMembers)
    {
        var plaintext = Head + "\"" + unsafeMembers + "}";
        var (service, access, store, entry) = await StartAsync(plaintext);
        using (access)
        {
            Assert.Equal("Atlas", entry.Name);

            await Assert.ThrowsAsync<EntryNotPreservableException>(() => service.UpdateEntryAsync(access, entry with { Name = "Outro" }));
            await Assert.ThrowsAsync<EntryNotPreservableException>(() => service.UpdateEntriesAsync(access, [entry]));

            Assert.Null(store.Written);
            Assert.Null(store.WrittenBatch);
        }
    }

    [Fact]
    public async Task TooManyOrTooLargeOrTooDeepMembersAreRefusedRatherThanTruncated()
    {
        foreach (var members in new[]
        {
            string.Concat(Enumerable.Range(0, 17).Select(i => $",\"x{i}\":1")),
            $",\"icon\":\"{new string('A', 128 * 1024)}\"",
            ",\"d\":" + new string('[', 17) + new string(']', 17)
        })
        {
            var (service, access, store, entry) = await StartAsync(Head + "\"" + members + "}");
            using (access)
            {
                await Assert.ThrowsAsync<EntryNotPreservableException>(() => service.UpdateEntryAsync(access, entry));
                Assert.Null(store.Written);
            }
        }
    }

    [Fact]
    public async Task ASupportedMinWriterIsPreserved()
    {
        var (service, access, store, entry) = await StartAsync(Head + "\",\"minWriter\":1}");
        using (access)
        {
            await service.UpdateEntryAsync(access, entry);
            Assert.Contains("\"minWriter\":1", Open(store.Written!));
        }
    }

    [Fact]
    public async Task AStaleRevisionIsStillAConcurrencyConflictAndWritesNothing()
    {
        var (service, access, store, entry) = await StartAsync(BrowserPlaintext());
        using (access)
        {
            await Assert.ThrowsAsync<VaultConcurrencyException>(() => service.UpdateEntryAsync(access, entry with { Revision = 3 }));
            await Assert.ThrowsAsync<VaultConcurrencyException>(() => service.UpdateEntryAsync(access, entry with { Id = Guid.NewGuid() }));
            Assert.Null(store.Written);
        }
    }

    [Fact]
    public async Task AnEntryWithoutUnknownMembersIsRewrittenExactlyAsBefore()
    {
        var plain = Head + new string(' ', 256 - Head.Length - 2) + "\"}";
        var (service, access, store, entry) = await StartAsync(plain);
        using (access)
        {
            await service.UpdateEntryAsync(access, entry);
            Assert.Equal(plain, Open(store.Written!));
        }
    }

    private sealed class UnusedKeyDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength) =>
            throw new NotSupportedException();
    }

    private sealed class Store(EncryptedEntry entry) : IVaultRepository
    {
        public byte[]? Written { get; private set; }
        public byte[]? WrittenBatch { get; private set; }

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EncryptedEntry>>([entry]);
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) =>
            Task.FromResult<EncryptedEntry?>(entryId == entry.EntryId ? new EncryptedEntry(entry.EntryId, entry.Revision, entry.Envelope.ToArray()) : null);
        public Task CreateEntryAsync(EncryptedEntry created, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> UpdateEntryAsync(EncryptedEntry updated, long expectedRevision, CancellationToken cancellationToken = default)
        {
            if (expectedRevision != entry.Revision) return Task.FromResult(false);
            Written = updated.Envelope.ToArray();
            return Task.FromResult(true);
        }

        public Task<bool> UpdateEntriesAsync(IReadOnlyList<(EncryptedEntry Entry, long ExpectedRevision)> entries, CancellationToken cancellationToken = default)
        {
            if (entries.Any(item => item.ExpectedRevision != entry.Revision)) return Task.FromResult(false);
            WrittenBatch = entries[0].Entry.Envelope.ToArray();
            return Task.FromResult(true);
        }

        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedNote?> ReadNoteAsync(Guid noteId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
