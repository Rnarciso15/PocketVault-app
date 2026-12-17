// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Net;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Sync;

// Randomized fuzz harness for the two parsers that read bytes whose origin is never fully
// trusted: CryptoEnvelopeCodec.Deserialize and PvDocFormat.ReadHeaderAsync. It complements the
// exhaustive single-byte tests in CryptoEnvelopeTests.cs and PvDocFormatTests.cs with multi-byte
// corruption and pure random garbage. Not part of the normal build/test gate — run it by hand,
// or from the scheduled fuzz workflow:
//
//   dotnet run --project tools/PocketVault.FuzzHarness -c Release -- --seconds 60
//
// A clean run prints a summary and exits 0. A genuine crash (anything other than the parsers' own
// documented, typed exceptions) prints the seed and the exact input, and exits 1.

var durationSeconds = 30;
long? seedOverride = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--seconds" && i + 1 < args.Length && int.TryParse(args[i + 1], out var s)) durationSeconds = s;
    if (args[i] == "--seed" && i + 1 < args.Length && long.TryParse(args[i + 1], out var sd)) seedOverride = sd;
}

var seed = seedOverride ?? DateTime.UtcNow.Ticks;
var rng = new Random((int)(seed % int.MaxValue));
Console.WriteLine($"PocketVault.FuzzHarness: seed={seed}, duration={durationSeconds}s");

var crypto = new AesGcmCryptoService();
var vaultKey = new byte[AesGcmCryptoService.KeySize];
rng.NextBytes(vaultKey);
var vaultId = Guid.NewGuid();
var documentId = Guid.NewGuid();
var contentId = Guid.NewGuid();
var identity = new VaultDocumentIdentity(vaultId, documentId, contentId, DocumentPolicy.ContentSchemaVersion);

long envelopeIterations = 0, envelopeCrashes = 0;
long headerIterations = 0, headerCrashes = 0;
long changeIterations = 0, changeCrashes = 0;
long recordIterations = 0, recordCrashes = 0;
var failures = new List<string>();
var stopwatch = Stopwatch.StartNew();

while (stopwatch.Elapsed.TotalSeconds < durationSeconds)
{
    envelopeIterations++;
    var envelopeBytes = RandomEnvelopeBytes(rng);
    try
    {
        CryptoEnvelopeCodec.Deserialize(envelopeBytes, vaultId);
    }
    catch (Exception ex) when (IsExpected(ex))
    {
        // Rejected exactly as designed: a well-known, typed failure.
    }
    catch (Exception ex)
    {
        envelopeCrashes++;
        failures.Add(Report("CryptoEnvelopeCodec.Deserialize", ex, envelopeBytes));
    }

    headerIterations++;
    var headerBytes = RandomHeaderStreamBytes(rng);
    using (var stream = new MemoryStream(headerBytes))
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await PvDocFormat.ReadHeaderAsync(stream, vaultKey, identity, crypto, cts.Token);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
        }
        catch (Exception ex)
        {
            headerCrashes++;
            failures.Add(Report("PvDocFormat.ReadHeaderAsync", ex, headerBytes));
        }
    }

    // O leitor de change log interpreta JSON vindo da rede. Exercitá-lo em cada centésima volta
    // mantém a campanha rápida sem deixar esta fronteira fora do fuzzing.
    if (envelopeIterations % 100 == 0)
    {
        changeIterations++;
        var changeBytes = RandomChangeBytes(rng);
        using var client = new HttpClient(new StaticResponseHandler(changeBytes)) { BaseAddress = new Uri("https://fuzz.invalid/") };
        try
        {
            await new SyncChangeReader(client).ReadAsync(vaultId, 0);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
        }
        catch (Exception ex)
        {
            changeCrashes++;
            failures.Add(Report("SyncChangeReader.ReadAsync", ex, changeBytes));
        }

        recordIterations++;
        using var recordClient = new HttpClient(new StaticResponseHandler(changeBytes)) { BaseAddress = new Uri("https://fuzz.invalid/") };
        try
        {
            await new SyncRecordReader(recordClient).ReadAsync(vaultId, SyncRecordType.Entry, documentId);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
        }
        catch (Exception ex)
        {
            recordCrashes++;
            failures.Add(Report("SyncRecordReader.ReadAsync", ex, changeBytes));
        }
    }
}

Console.WriteLine($"Envelope: {envelopeIterations} iterações, {envelopeCrashes} falhas inesperadas.");
Console.WriteLine($"Cabeçalho .pvdoc: {headerIterations} iterações, {headerCrashes} falhas inesperadas.");
Console.WriteLine($"Change log: {changeIterations} iterações, {changeCrashes} falhas inesperadas.");
Console.WriteLine($"Registo ativo: {recordIterations} iterações, {recordCrashes} falhas inesperadas.");

if (failures.Count > 0)
{
    Console.WriteLine();
    Console.WriteLine("=== FALHAS ENCONTRADAS (prioridade sobre tudo o resto) ===");
    foreach (var failure in failures) Console.WriteLine(failure);
    return 1;
}

Console.WriteLine("Nenhuma falha inesperada.");
return 0;

// A well-known, typed rejection — the parser doing exactly its job — never a crash to report.
static bool IsExpected(Exception ex) => ex is VaultFormatException or DocumentFormatException
    or VaultAuthenticationException or SyncTransportException or EndOfStreamException or ArgumentException or OverflowException
    or OperationCanceledException;

static string Report(string target, Exception ex, byte[] input) =>
    $"{target}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}  input ({input.Length} bytes, hex): {Convert.ToHexString(input)}";

// Mostly random garbage; about half the time seeded with the real magic bytes so the fuzzer
// sometimes gets past the first check instead of always bouncing off the signature alone.
static byte[] RandomEnvelopeBytes(Random rng)
{
    var length = rng.Next(0, 2048);
    var bytes = new byte[length];
    rng.NextBytes(bytes);
    if (length >= 4 && rng.Next(2) == 0) "PVLT"u8.CopyTo(bytes);
    return bytes;
}

static byte[] RandomHeaderStreamBytes(Random rng)
{
    var length = rng.Next(0, 4096);
    var bytes = new byte[length];
    rng.NextBytes(bytes);
    if (length >= 8 && rng.Next(2) == 0)
    {
        "PVDOC\0"u8.CopyTo(bytes);
        bytes[6] = PvDocFormat.FormatVersion;
        bytes[7] = 0; // reserved byte
    }
    return bytes;
}

static byte[] RandomChangeBytes(Random rng)
{
    var length = rng.Next(0, 4096);
    var bytes = new byte[length];
    rng.NextBytes(bytes);
    if (length >= 2 && rng.Next(2) == 0)
    {
        bytes[0] = (byte)'{';
        bytes[1] = (byte)'}';
    }
    return bytes;
}

/// <summary>Entrega uma resposta HTTP sintética inteiramente em memória, sem abrir rede.</summary>
sealed class StaticResponseHandler(byte[] body) : HttpMessageHandler
{
    private readonly byte[] _body = body;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(_body) });
}
