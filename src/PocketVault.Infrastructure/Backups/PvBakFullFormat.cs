// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;

namespace PocketVault.Infrastructure.Backups;

public sealed record PvBakFullHeader(
    byte Version,
    Guid BackupId,
    long DatabaseBytes,
    int ManifestPlaintextBytes,
    int ManifestBlockCount);

/// <summary>
/// O contentor `.pvbak-full`: um manifesto e uma sequência de membros.
/// </summary>
/// <remarks>
/// <para><b>Sequencial e não zip:</b> comprimir bytes cifrados não ganha nada e o zip guarda o índice
/// no fim (um ficheiro truncado ficaria ilegível). Aqui o índice está à cabeça e a base de dados é o
/// primeiro membro, pelo que um ficheiro cortado ainda dá passwords, notas e a lista do que falta.</para>
///
/// <para><b>Compatibilidade:</b> o leitor mantém v1, cujo manifesto JSON está em claro. O v2 externo
/// cifra apenas o manifesto com a VEK depois de preparar e abrir a base; o framing dos membros continua
/// legível e validado contra os bytes recebidos.</para>
///
/// <para><b>Tetos antes de alocar:</b> todos os comprimentos vêm do ficheiro e passam por
/// <see cref="FullBackupLimits"/> primeiro.</para>
/// </remarks>
public static class PvBakFullFormat
{
    private static readonly byte[] Magic = "PVBAKFULL\0"u8.ToArray();
    public const byte FormatVersion = 1;
    public const byte EncryptedManifestFormatVersion = 2;
    private const int V1PreambleSize = 10 + 1 + 1 + 4;
    private const int V2PreambleSize = 10 + 1 + 1 + 16 + 8 + 4 + 4;
    private const int EnvelopeFramePrefixSize = 4;
    private const int MaximumEnvelopeBytes = 66 + CryptoSizes.NonceSize + DocumentPolicy.ChunkSize + CryptoSizes.TagSize;
    private static readonly byte[] V2ManifestLabel = "PVBAKFULL/v2/manifest"u8.ToArray();

    private static readonly JsonWriterOptions WriterOptions = new() { Indented = false };

    /// <summary>
    /// Escreve o preâmbulo e o manifesto com os resumos por preencher, e devolve onde recomeçar.
    /// </summary>
    /// <remarks>
    /// Os resumos só se conhecem depois de os membros passarem: ficam a zeros (hexadecimal, comprimento
    /// fixo) e o manifesto é reescrito no fim com o mesmo comprimento, como no cabeçalho do `.pvdoc`.
    /// </remarks>
    public static async Task<long> WriteManifestAsync(Stream destination, FullBackupManifest manifest, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(manifest);
        if (!destination.CanSeek) throw new ArgumentException("Escrever um .pvbak-full precisa de um destino que permita procurar.", nameof(destination));

        var json = SerializeManifest(manifest);
        if (json.Length > FullBackupLimits.MaximumManifestBytes)
            throw new FullBackupFormatException("O manifesto excede o tamanho máximo.");

        var start = destination.Position;
        if (manifest.FormatVersion != FormatVersion)
            throw new FullBackupFormatException("O escritor interno só escreve o formato .pvbak-full v1.");

        var preamble = new byte[V1PreambleSize];
        Magic.CopyTo(preamble, 0);
        preamble[Magic.Length] = FormatVersion;
        preamble[Magic.Length + 1] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(preamble.AsSpan(Magic.Length + 2, 4), json.Length);
        await destination.WriteAsync(preamble, cancellationToken).ConfigureAwait(false);
        await destination.WriteAsync(json, cancellationToken).ConfigureAwait(false);
        return start;
    }

    /// <summary>Reescreve o manifesto no sítio onde já estava. Recusa se mudar de tamanho.</summary>
    public static async Task RewriteManifestAsync(Stream destination, long manifestStart, FullBackupManifest manifest,
        long expectedLength, CancellationToken cancellationToken = default)
    {
        var end = destination.Position;
        destination.Position = manifestStart;
        var written = destination.Position;
        _ = await WriteManifestAsync(destination, manifest, cancellationToken).ConfigureAwait(false);
        if (destination.Position - written != expectedLength)
            throw new FullBackupFormatException("O manifesto mudou de tamanho ao ser reescrito.");
        destination.Position = end;
    }

    /// <summary>Escreve um membro: o comprimento, os bytes, e o resumo calculado à passagem.</summary>
    public static async Task<byte[]> WriteMemberAsync(Stream destination, Stream content, long length,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        var prefix = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(prefix, length);
        await destination.WriteAsync(prefix, cancellationToken).ConfigureAwait(false);

        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long copied = 0;
        while (copied < length)
        {
            var wanted = (int)Math.Min(buffer.Length, length - copied);
            var read = await content.ReadAsync(buffer.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new FullBackupFormatException("O membro acabou antes do tamanho anunciado.");
            digest.AppendData(buffer.AsSpan(0, read));
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            copied += read;
            progress?.Report(copied);
        }
        return digest.GetHashAndReset();
    }

    /// <summary>Lê e valida um manifesto v1, sem tocar nos membros.</summary>
    public static async Task<FullBackupManifest> ReadManifestAsync(Stream source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var header = await ReadHeaderAsync(source, cancellationToken).ConfigureAwait(false);
        if (header.Version != FormatVersion)
            throw new FullBackupFormatException($"Formato .pvbak-full versão {header.Version}, e esta versão lê a {FormatVersion} neste percurso.");

        var json = new byte[header.ManifestPlaintextBytes];
        await ReadExactlyAsync(source, json, cancellationToken).ConfigureAwait(false);
        return DeserializeManifest(json, FormatVersion);
    }

    /// <summary>Lê o cabeçalho v1 ou v2 e valida todos os limites antes de qualquer alocação guiada pelo ficheiro.</summary>
    public static async Task<PvBakFullHeader> ReadHeaderAsync(Stream source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var fixedPrefix = new byte[Magic.Length + 2];
        await ReadExactlyAsync(source, fixedPrefix, cancellationToken).ConfigureAwait(false);
        if (!fixedPrefix.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new FullBackupFormatException("Isto não é um ficheiro .pvbak-full.");
        if (fixedPrefix[Magic.Length + 1] != 0)
            throw new FullBackupFormatException("O byte reservado do cabeçalho não é zero.");

        var version = fixedPrefix[Magic.Length];
        if (version == FormatVersion)
        {
            var remainder = new byte[V1PreambleSize - fixedPrefix.Length];
            await ReadExactlyAsync(source, remainder, cancellationToken).ConfigureAwait(false);
            var manifestLength = BinaryPrimitives.ReadInt32LittleEndian(remainder);
            if (manifestLength <= 0 || manifestLength > FullBackupLimits.MaximumManifestBytes)
                throw new FullBackupFormatException("O manifesto declara um tamanho impossível.");
            return new PvBakFullHeader(version, Guid.Empty, 0, manifestLength, 0);
        }

        if (version != EncryptedManifestFormatVersion)
            throw new FullBackupFormatException($"Formato .pvbak-full versão {version}, e esta versão lê a {FormatVersion} e a {EncryptedManifestFormatVersion}.");

        var v2Remainder = new byte[V2PreambleSize - fixedPrefix.Length];
        await ReadExactlyAsync(source, v2Remainder, cancellationToken).ConfigureAwait(false);
        var backupId = new Guid(v2Remainder.AsSpan(0, 16), bigEndian: true);
        var databaseSize = BinaryPrimitives.ReadUInt64LittleEndian(v2Remainder.AsSpan(16, 8));
        var manifestSize = BinaryPrimitives.ReadUInt32LittleEndian(v2Remainder.AsSpan(24, 4));
        var blockCount = BinaryPrimitives.ReadUInt32LittleEndian(v2Remainder.AsSpan(28, 4));
        var expectedBlocks = manifestSize == 0 ? 0 : (manifestSize + (uint)DocumentPolicy.ChunkSize - 1) / (uint)DocumentPolicy.ChunkSize;
        if (backupId == Guid.Empty || databaseSize > (ulong)FullBackupLimits.MaximumDatabaseBytes
            || manifestSize is 0 or > FullBackupLimits.MaximumManifestBytes
            || blockCount != expectedBlocks || blockCount is 0 or > 8)
            throw new FullBackupFormatException("O cabeçalho v2 declara tamanhos ou contagens impossíveis.");

        return new PvBakFullHeader(version, backupId, checked((long)databaseSize), checked((int)manifestSize), checked((int)blockCount));
    }

    /// <summary>Escreve o preâmbulo v2 antes dos bytes da base de dados.</summary>
    public static async Task WriteHeaderV2Async(Stream destination, FullBackupManifest manifest, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.FormatVersion != EncryptedManifestFormatVersion || manifest.BackupId == Guid.Empty || manifest.VaultId == Guid.Empty)
            throw new FullBackupFormatException("O manifesto não tem um contexto v2 válido.");

        var json = SerializeManifest(manifest);
        try
        {
            var blockCount = checked((json.Length + DocumentPolicy.ChunkSize - 1) / DocumentPolicy.ChunkSize);
            if (json.Length is <= 0 or > FullBackupLimits.MaximumManifestBytes || blockCount is <= 0 or > 8
                || manifest.Database.Bytes < 0 || manifest.Database.Bytes > FullBackupLimits.MaximumDatabaseBytes)
                throw new FullBackupFormatException("O manifesto excede os limites do formato v2.");

            var preamble = new byte[V2PreambleSize];
            Magic.CopyTo(preamble, 0);
            preamble[Magic.Length] = EncryptedManifestFormatVersion;
            preamble[Magic.Length + 1] = 0;
            manifest.BackupId.TryWriteBytes(preamble.AsSpan(12, 16), bigEndian: true, out _);
            BinaryPrimitives.WriteUInt64LittleEndian(preamble.AsSpan(28, 8), checked((ulong)manifest.Database.Bytes));
            BinaryPrimitives.WriteUInt32LittleEndian(preamble.AsSpan(36, 4), checked((uint)json.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(preamble.AsSpan(40, 4), checked((uint)blockCount));
            await destination.WriteAsync(preamble, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    /// <summary>Escreve os envelopes do manifesto v2 na posição atual, depois dos bytes SQLite.</summary>
    public static async Task WriteManifestV2Async(Stream destination, FullBackupManifest manifest, ICryptoService crypto,
        EnvelopeContext context, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(crypto);
        ValidateV2Context(manifest, context, vaultKey.Span);

        var json = SerializeManifest(manifest);
        try
        {
            if (json.Length is <= 0 or > FullBackupLimits.MaximumManifestBytes)
                throw new FullBackupFormatException("O manifesto excede o tamanho máximo.");
            await WriteManifestEnvelopesAsync(destination, json, manifest, crypto, context, vaultKey, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    /// <summary>Substitui envelopes v2 no mesmo espaço e cria nonces novos, sem mover os membros seguintes.</summary>
    public static async Task RewriteManifestV2Async(Stream destination, long manifestStart, FullBackupManifest manifest,
        ICryptoService crypto, EnvelopeContext context, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(crypto);
        if (!destination.CanSeek || manifestStart < 0)
            throw new ArgumentException("Reescrever um manifesto v2 precisa de uma stream pesquisável e de uma posição válida.", nameof(destination));
        ValidateV2Context(manifest, context, vaultKey.Span);

        var json = SerializeManifest(manifest);
        var end = destination.Position;
        try
        {
            if (json.Length is <= 0 or > FullBackupLimits.MaximumManifestBytes)
                throw new FullBackupFormatException("O manifesto excede o tamanho máximo.");
            var blockCount = checked((json.Length + DocumentPolicy.ChunkSize - 1) / DocumentPolicy.ChunkSize);
            var expectedLengths = Enumerable.Range(0, blockCount)
                .Select(index => EnvelopeFramePrefixSize + EnvelopeSerializedLength(Math.Min(DocumentPolicy.ChunkSize, json.Length - index * DocumentPolicy.ChunkSize)))
                .ToArray();
            var encoded = EncryptManifestBlocks(json, manifest, crypto, context, vaultKey, cancellationToken);
            try
            {
                if (encoded.Count != blockCount || encoded.Where((frame, index) => frame.Length + EnvelopeFramePrefixSize != expectedLengths[index]).Any())
                    throw new FullBackupFormatException("O manifesto mudou de comprimento ao ser reescrito.");

                destination.Position = manifestStart;
                for (var index = 0; index < blockCount; index++)
                {
                    var prefix = new byte[EnvelopeFramePrefixSize];
                    await ReadExactlyAsync(destination, prefix, cancellationToken).ConfigureAwait(false);
                    var previousLength = BinaryPrimitives.ReadUInt32LittleEndian(prefix);
                    if (previousLength != encoded[index].Length)
                        throw new FullBackupFormatException("O manifesto mudou de comprimento ao ser reescrito.");
                    var frameStart = destination.Position;
                    destination.Position = frameStart - EnvelopeFramePrefixSize;
                    BinaryPrimitives.WriteUInt32LittleEndian(prefix, checked((uint)encoded[index].Length));
                    await destination.WriteAsync(prefix, cancellationToken).ConfigureAwait(false);
                    await destination.WriteAsync(encoded[index], cancellationToken).ConfigureAwait(false);
                    destination.Position = frameStart + previousLength;
                }
            }
            finally { ClearFrames(encoded); }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
            destination.Position = end;
        }
    }

    /// <summary>Lê e autentica o manifesto v2 na posição atual, depois da base de dados.</summary>
    public static async Task<FullBackupManifest> ReadManifestV2Async(Stream source, PvBakFullHeader header, ICryptoService crypto,
        EnvelopeContext context, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(crypto);
        if (header.Version != EncryptedManifestFormatVersion || header.BackupId == Guid.Empty
            || header.DatabaseBytes < 0 || header.DatabaseBytes > FullBackupLimits.MaximumDatabaseBytes
            || header.ManifestPlaintextBytes is <= 0 or > FullBackupLimits.MaximumManifestBytes
            || header.ManifestBlockCount is <= 0 or > 8)
            throw new FullBackupFormatException("O cabeçalho v2 é inválido.");
        if (context.Purpose != EnvelopePurpose.BackupMetadata || context.KeyId == Guid.Empty || context.VaultId == Guid.Empty
            || context.RecordId != header.BackupId || vaultKey.Length != CryptoSizes.KeySize)
            throw new FullBackupFormatException("O contexto criptográfico do manifesto é inválido.");

        var expectedBlocks = checked((header.ManifestPlaintextBytes + DocumentPolicy.ChunkSize - 1) / DocumentPolicy.ChunkSize);
        if (header.ManifestBlockCount != expectedBlocks)
            throw new FullBackupFormatException("A contagem de blocos do manifesto não corresponde ao tamanho declarado.");

        var json = new byte[header.ManifestPlaintextBytes];
        var offset = 0;
        try
        {
            for (var index = 0; index < header.ManifestBlockCount; index++)
            {
                var prefix = new byte[EnvelopeFramePrefixSize];
                await ReadExactlyAsync(source, prefix, cancellationToken).ConfigureAwait(false);
                var encodedLength = BinaryPrimitives.ReadUInt32LittleEndian(prefix);
                if (encodedLength < 66 + CryptoSizes.NonceSize + CryptoSizes.TagSize || encodedLength > MaximumEnvelopeBytes)
                    throw new FullBackupFormatException("Um envelope do manifesto declara um tamanho impossível.");

                var encoded = new byte[checked((int)encodedLength)];
                await ReadExactlyAsync(source, encoded, cancellationToken).ConfigureAwait(false);
                try
                {
                    var envelope = CryptoEnvelopeCodec.Deserialize(encoded, context.VaultId);
                    if (envelope.Context != context)
                        throw new FullBackupFormatException("O contexto de um envelope do manifesto não corresponde ao cofre aberto.");

                    var plaintext = crypto.Decrypt(envelope, vaultKey.Span, CreateManifestAad(header, index));
                    try
                    {
                        var expectedLength = Math.Min(DocumentPolicy.ChunkSize, json.Length - offset);
                        if (plaintext.Length != expectedLength)
                            throw new FullBackupFormatException("Um bloco do manifesto tem um tamanho inesperado.");
                        plaintext.CopyTo(json.AsSpan(offset));
                        offset += plaintext.Length;
                    }
                    finally { CryptographicOperations.ZeroMemory(plaintext); }
                }
                catch (VaultFormatException exception)
                {
                    throw new FullBackupFormatException("Um envelope do manifesto não é válido.", exception);
                }
                finally { CryptographicOperations.ZeroMemory(encoded); }
            }

            if (offset != json.Length)
                throw new FullBackupFormatException("O manifesto está incompleto.");
            var manifest = DeserializeManifest(json, EncryptedManifestFormatVersion);
            if (manifest.BackupId != header.BackupId || manifest.VaultId != context.VaultId
                || manifest.SchemaVersion != context.SchemaVersion || manifest.Database.Bytes != header.DatabaseBytes)
                throw new FullBackupFormatException("O manifesto autenticado não corresponde ao cabeçalho ou ao cofre aberto.");
            return manifest;
        }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    /// <summary>
    /// Lê o comprimento do membro seguinte, já validado contra o teto do seu tipo.
    /// </summary>
    public static async Task<long> ReadMemberLengthAsync(Stream source, FullBackupMemberKind kind, CancellationToken cancellationToken = default)
    {
        var prefix = new byte[8];
        await ReadExactlyAsync(source, prefix, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt64LittleEndian(prefix);
        var ceiling = kind == FullBackupMemberKind.Database
            ? FullBackupLimits.MaximumDatabaseBytes
            : FullBackupLimits.MaximumDocumentMemberBytes;
        if (length < 0 || length > ceiling)
            throw new FullBackupFormatException("Um membro declara um tamanho impossível.");
        return length;
    }

    /// <summary>Copia um membro para o destino, com o resumo calculado à passagem.</summary>
    public static async Task<byte[]> CopyMemberAsync(Stream source, Stream destination, long length,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long copied = 0;
        while (copied < length)
        {
            var wanted = (int)Math.Min(buffer.Length, length - copied);
            var read = await source.ReadAsync(buffer.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new FullBackupFormatException("O backup acaba a meio de um membro.");
            digest.AppendData(buffer.AsSpan(0, read));
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            copied += read;
            progress?.Report(copied);
        }
        return digest.GetHashAndReset();
    }

    private static byte[] SerializeManifest(FullBackupManifest manifest)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", manifest.FormatVersion);
            writer.WriteString("backupId", manifest.BackupId);
            writer.WriteString("vaultId", manifest.VaultId);
            writer.WriteString("createdUtc", manifest.CreatedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            writer.WriteNumber("schemaVersion", manifest.SchemaVersion);
            writer.WriteStartArray("members");
            foreach (var member in manifest.Members)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", member.Kind == FullBackupMemberKind.Database ? "database" : "document");
                writer.WriteString("name", member.Name);
                writer.WriteNumber("bytes", member.Bytes);
                writer.WriteString("sha256", Convert.ToHexString(member.Sha256));
                if (member.Kind == FullBackupMemberKind.Document)
                {
                    writer.WriteString("documentId", member.DocumentId);
                    writer.WriteString("contentId", member.ContentId);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return buffer.ToArray();
    }

    private static async Task WriteManifestEnvelopesAsync(Stream destination, byte[] json, FullBackupManifest manifest,
        ICryptoService crypto, EnvelopeContext context, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
    {
        var encoded = EncryptManifestBlocks(json, manifest, crypto, context, vaultKey, cancellationToken);
        try
        {
            foreach (var frame in encoded)
            {
                var prefix = new byte[EnvelopeFramePrefixSize];
                BinaryPrimitives.WriteUInt32LittleEndian(prefix, checked((uint)frame.Length));
                await destination.WriteAsync(prefix, cancellationToken).ConfigureAwait(false);
                await destination.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            }
        }
        finally { ClearFrames(encoded); }
    }

    private static List<byte[]> EncryptManifestBlocks(byte[] json, FullBackupManifest manifest, ICryptoService crypto,
        EnvelopeContext context, ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
    {
        var blockCount = checked((json.Length + DocumentPolicy.ChunkSize - 1) / DocumentPolicy.ChunkSize);
        var encoded = new List<byte[]>(blockCount);
        try
        {
            for (var index = 0; index < blockCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var offset = index * DocumentPolicy.ChunkSize;
                var length = Math.Min(DocumentPolicy.ChunkSize, json.Length - offset);
                var aad = CreateManifestAad(manifest.BackupId, index, blockCount, json.Length);
                try
                {
                    var envelope = crypto.Encrypt(json.AsSpan(offset, length), vaultKey.Span, context, aad);
                    encoded.Add(CryptoEnvelopeCodec.Serialize(envelope));
                }
                finally { CryptographicOperations.ZeroMemory(aad); }
            }
            return encoded;
        }
        catch
        {
            ClearFrames(encoded);
            throw;
        }
    }

    private static byte[] CreateManifestAad(PvBakFullHeader header, int blockIndex) =>
        CreateManifestAad(header.BackupId, blockIndex, header.ManifestBlockCount, header.ManifestPlaintextBytes);

    private static byte[] CreateManifestAad(Guid backupId, int blockIndex, int blockCount, int manifestLength)
    {
        var aad = new byte[V2ManifestLabel.Length + 16 + 4 + 4 + 4];
        V2ManifestLabel.CopyTo(aad, 0);
        backupId.TryWriteBytes(aad.AsSpan(V2ManifestLabel.Length, 16), bigEndian: true, out _);
        var numbers = aad.AsSpan(V2ManifestLabel.Length + 16);
        BinaryPrimitives.WriteUInt32BigEndian(numbers, checked((uint)blockIndex));
        BinaryPrimitives.WriteUInt32BigEndian(numbers[4..], checked((uint)blockCount));
        BinaryPrimitives.WriteUInt32BigEndian(numbers[8..], checked((uint)manifestLength));
        return aad;
    }

    private static void ValidateV2Context(FullBackupManifest manifest, EnvelopeContext context, ReadOnlySpan<byte> vaultKey)
    {
        if (manifest.FormatVersion != EncryptedManifestFormatVersion || manifest.BackupId == Guid.Empty || manifest.VaultId == Guid.Empty
            || context.Purpose != EnvelopePurpose.BackupMetadata || context.KeyId == Guid.Empty
            || context.RecordId != manifest.BackupId || context.VaultId != manifest.VaultId
            || context.SchemaVersion != manifest.SchemaVersion || vaultKey.Length != CryptoSizes.KeySize)
            throw new FullBackupFormatException("O contexto criptográfico do manifesto v2 é inválido.");
    }

    private static int EnvelopeSerializedLength(int plaintextLength) =>
        checked(66 + CryptoSizes.NonceSize + plaintextLength + CryptoSizes.TagSize);

    private static void ClearFrames(IEnumerable<byte[]> frames)
    {
        foreach (var frame in frames) CryptographicOperations.ZeroMemory(frame);
    }

    /// <summary>
    /// Lê o manifesto campo a campo.
    /// </summary>
    /// <remarks>À mão: a ligação automática já produziu um objeto silenciosamente vazio; aqui um campo em falta é um erro com o nome do campo.</remarks>
    private static FullBackupManifest DeserializeManifest(byte[] json, int expectedFormatVersion)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FullBackupFormatException("O manifesto não é um objeto.");

            var formatVersion = RequireInt(root, "formatVersion");
            if (formatVersion != expectedFormatVersion)
                throw new FullBackupFormatException($"O manifesto declara a versão {formatVersion}, e este percurso lê a {expectedFormatVersion}.");

            var backupId = RequireGuid(root, "backupId");
            var vaultId = RequireGuid(root, "vaultId");
            var createdUtc = DateTimeOffset.Parse(RequireString(root, "createdUtc"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            var schemaVersion = checked((uint)RequireInt(root, "schemaVersion"));

            if (!root.TryGetProperty("members", out var membersElement) || membersElement.ValueKind != JsonValueKind.Array)
                throw new FullBackupFormatException("O manifesto não tem o campo «members», ou ele não é uma lista.");
            if (membersElement.GetArrayLength() > FullBackupLimits.MaximumMembers)
                throw new FullBackupFormatException("O manifesto declara membros a mais.");

            var members = new List<FullBackupMember>(membersElement.GetArrayLength());
            long total = 0;
            var databases = 0;
            var contentIds = new HashSet<Guid>();

            foreach (var element in membersElement.EnumerateArray())
            {
                var kindText = RequireString(element, "kind");
                var kind = kindText switch
                {
                    "database" => FullBackupMemberKind.Database,
                    "document" => FullBackupMemberKind.Document,
                    _ => throw new FullBackupFormatException($"O manifesto tem um membro de tipo desconhecido: {kindText}.")
                };

                var name = RequireString(element, "name");
                var bytes = RequireLong(element, "bytes");
                var sha256 = Convert.FromHexString(RequireString(element, "sha256"));
                if (sha256.Length != 32) throw new FullBackupFormatException("Um membro declara um resumo com tamanho errado.");

                var ceiling = kind == FullBackupMemberKind.Database
                    ? FullBackupLimits.MaximumDatabaseBytes
                    : FullBackupLimits.MaximumDocumentMemberBytes;
                if (bytes < 0 || bytes > ceiling) throw new FullBackupFormatException("Um membro declara um tamanho impossível.");

                total = checked(total + bytes);
                if (total > FullBackupLimits.MaximumTotalBytes)
                    throw new FullBackupFormatException("O backup declara mais bytes do que o máximo aceite.");

                if (kind == FullBackupMemberKind.Database)
                {
                    if (++databases > 1) throw new FullBackupFormatException("O manifesto declara mais do que uma base de dados.");
                    members.Add(new FullBackupMember(kind, name, bytes, sha256));
                    continue;
                }

                var documentId = RequireGuid(element, "documentId");
                var contentId = RequireGuid(element, "contentId");
                if (documentId == Guid.Empty || contentId == Guid.Empty)
                    throw new FullBackupFormatException("Um documento do manifesto não está identificado.");

                // Dois membros com o mesmo `contentId` não podem existir (um `contentId` é um conteúdo para sempre).
                if (!contentIds.Add(contentId))
                    throw new FullBackupFormatException("O manifesto declara o mesmo conteúdo duas vezes.");

                members.Add(new FullBackupMember(kind, name, bytes, sha256, documentId, contentId));
            }

            if (databases != 1) throw new FullBackupFormatException("O manifesto não declara uma base de dados.");
            if (members[0].Kind != FullBackupMemberKind.Database)
                throw new FullBackupFormatException("A base de dados tem de ser o primeiro membro.");

            return new FullBackupManifest(formatVersion, backupId, vaultId, createdUtc, schemaVersion, members);
        }
        catch (JsonException exception) { throw new FullBackupFormatException("O manifesto não é JSON válido.", exception); }
        catch (FormatException exception) { throw new FullBackupFormatException("O manifesto tem um campo mal formado.", exception); }
        catch (OverflowException exception) { throw new FullBackupFormatException("O manifesto tem um número fora dos limites.", exception); }
    }

    private static JsonElement Require(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value)
            ? value
            : throw new FullBackupFormatException($"O manifesto não tem o campo «{name}».");

    private static string RequireString(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        if (value.ValueKind != JsonValueKind.String) throw new FullBackupFormatException($"O campo «{name}» não é texto.");
        return value.GetString() ?? throw new FullBackupFormatException($"O campo «{name}» está vazio.");
    }

    private static int RequireInt(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw new FullBackupFormatException($"O campo «{name}» não é um inteiro.");
        return number;
    }

    private static long RequireLong(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number))
            throw new FullBackupFormatException($"O campo «{name}» não é um inteiro.");
        return number;
    }

    private static Guid RequireGuid(JsonElement parent, string name) =>
        Guid.TryParse(RequireString(parent, name), out var value)
            ? value
            : throw new FullBackupFormatException($"O campo «{name}» não é um identificador.");

    private static async Task ReadExactlyAsync(Stream source, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var got = await source.ReadAsync(buffer[read..], cancellationToken).ConfigureAwait(false);
            if (got == 0) throw new FullBackupFormatException("O ficheiro acaba antes do esperado.");
            read += got;
        }
    }

    /// <summary>O nome canónico de um documento dentro do contentor.</summary>
    public static string DocumentMemberName(Guid contentId)
    {
        var name = contentId.ToString("N");
        return $"{name[..2]}/{name}.pvdoc";
    }

    internal static Encoding Utf8NoBom { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}
