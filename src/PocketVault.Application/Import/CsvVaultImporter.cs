// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.CompilerServices;
using System.Text;
using PocketVault.Core.Import;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;

namespace PocketVault.Application.Import;

/// <summary>
/// Reads a password export the user chose and writes the new entries into the open vault.
/// </summary>
/// <remarks>
/// The file is opened read-only and read once as a stream; it is never written, copied or staged,
/// and neither its path nor its name is persisted (ADR-0008).
/// </remarks>
public sealed class CsvVaultImporter
{
    public const int DefaultBatchSize = 200;

    private const string UnrecognisedFormatMessage =
        "Não reconheço o formato deste ficheiro. O PocketVault importa exportações CSV do Google Password " +
        "Manager, das Passwords da Apple (iCloud), do Bitwarden e do KeePassXC. Exporta de novo a partir de uma dessas aplicações.";

    private readonly SessionVaultService _entries;
    private readonly IImportFileOpener _files;
    public CsvVaultImporter(SessionVaultService entries, IImportFileOpener files)
    {
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    public async Task<ImportReport> ImportAsync(IVaultSession session, string csvPath, IProgress<ImportProgress>? progress = null,
                                                int batchSize = DefaultBatchSize, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(csvPath);

        var state = new ImportState();
        var duplicates = new List<ImportSkippedDuplicate>();
        var rejections = new List<ImportRowRejection>();

        await using var stream = _files.OpenRead(csvPath);
        using var text = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        using var records = new CsvRecordReader(text);
        state.Length = stream.Length;

        if (!records.TryReadRecord() || !ImportColumnMap.TryDetect(records.Current, out var map))
            throw new InvalidDataException(UnrecognisedFormatMessage);

        var written = new LastValue();
        var cancelled = false;
        try
        {
            // Seeded outside the write operation below: the session gate is not reentrant, so reading from inside it would hang.
            foreach (var projection in await _entries.ReadSessionProjectionsAsync(session, cancellationToken).ConfigureAwait(false))
                if (projection.Host is not null) state.Seen.Add(Key(projection.Host, projection.Username));

            await _entries.ImportEntriesAsync(session, Rows(map, records, stream, rejections, duplicates, progress, state, cancellationToken),
                batchSize, written, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Not rethrown: committed entries are permanent and the report must say how many. Only the
            // caller's own token counts; a token cancelled by a lock or shutdown keeps propagating.
            cancelled = true;
        }

        // Normal cancellation: the rows stop at the token and the write sees an ordinary end of input.
        cancelled |= state.StoppedByCancellation && cancellationToken.IsCancellationRequested;

        return new ImportReport(map.Format, written.Value, duplicates, rejections.Count, state.CarriedTotp, cancelled, rejections);
    }

    /// <summary>Máximo de linhas guardadas na pré-visualização por estado (novas, duplicadas, inválidas); as contagens são sempre exatas.</summary>
    public const int PreviewRowsPerStatus = 500;

    /// <summary>
    /// Lê o ficheiro e diz o que <see cref="ImportAsync"/> faria, sem escrever no cofre nem criar backup.
    /// </summary>
    /// <remarks>
    /// Usa o mesmo mapeamento e a mesma regra de duplicados (site + utilizador, contra o cofre e contra linhas anteriores
    /// do ficheiro). Só lê o cofre (projeções sem password). Das linhas guarda nome, utilizador e site; a password nunca
    /// sai do mapeamento. O ficheiro é aberto só para leitura, uma vez, em fluxo.
    /// </remarks>
    public async Task<ImportPreview> PreviewAsync(IVaultSession session, string csvPath, int rowsPerStatus = PreviewRowsPerStatus, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(csvPath);
        ArgumentOutOfRangeException.ThrowIfNegative(rowsPerStatus);

        await using var stream = _files.OpenRead(csvPath);
        using var text = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        using var records = new CsvRecordReader(text);
        if (!records.TryReadRecord() || !ImportColumnMap.TryDetect(records.Current, out var map))
            throw new InvalidDataException(UnrecognisedFormatMessage);

        var seen = new HashSet<(string Host, string Username)>();
        foreach (var projection in await _entries.ReadSessionProjectionsAsync(session, cancellationToken).ConfigureAwait(false))
            if (projection.Host is not null) seen.Add(Key(projection.Host, projection.Username));

        var rows = new List<ImportPreviewRow>();
        int fresh = 0, duplicated = 0, invalid = 0, carriedTotp = 0, keptNew = 0, keptDuplicate = 0, keptInvalid = 0;
        var truncated = false;

        void Keep(ref int kept, ImportPreviewRow row)
        {
            if (kept < rowsPerStatus) { kept++; rows.Add(row); }
            else truncated = true;
        }

        while (records.TryReadRecord())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = ImportRowMapper.Map(map, records.Current, records.RecordNumber);
            if (outcome.CarriedTotp) carriedTotp++;

            if (outcome.Rejection is not null || outcome.Entry is null)
            {
                invalid++;
                Keep(ref keptInvalid, new ImportPreviewRow(records.RecordNumber, ImportPreviewStatus.Invalid, "", "", "", outcome.Rejection));
                continue;
            }

            var entry = outcome.Entry;
            var host = WebsiteAddress.Host(entry.Url);
            // Igual ao ImportAsync: sem site resolvível não há chave e a linha entra sempre.
            if (host is not null && !seen.Add(Key(host, entry.Username)))
            {
                duplicated++;
                Keep(ref keptDuplicate, new ImportPreviewRow(records.RecordNumber, ImportPreviewStatus.Duplicate, entry.Name, entry.Username, host, null));
            }
            else
            {
                fresh++;
                Keep(ref keptNew, new ImportPreviewRow(records.RecordNumber, ImportPreviewStatus.New, entry.Name, entry.Username, host ?? "", null));
            }
        }

        rows.Sort((a, b) => a.RecordNumber.CompareTo(b.RecordNumber));
        return new ImportPreview(map.Format, fresh, duplicated, invalid, carriedTotp, rows, truncated);
    }

    /// <summary>
    /// Applies the file's password to entries the import skipped as duplicates, for the record
    /// numbers the user chose.
    /// </summary>
    /// <remarks>
    /// A deliberate second pass over the file, so candidate passwords are not held in memory until
    /// the user decides. Nothing read here is retained.
    /// </remarks>
    public async Task<ImportConflictResolution> ApplyChosenRowsAsync(IVaultSession session, string csvPath,
                                                                    IReadOnlySet<int> recordNumbers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(csvPath);
        ArgumentNullException.ThrowIfNull(recordNumbers);
        if (recordNumbers.Count == 0) return new ImportConflictResolution(0, 0, 0);

        var existing = (await _entries.ReadSessionProjectionsAsync(session, cancellationToken).ConfigureAwait(false))
            .Where(projection => projection.Host is not null)
            .ToDictionary(projection => Key(projection.Host!, projection.Username), projection => projection.Id);

        var applied = 0;
        var unchanged = 0;
        var missing = 0;
        var resolvedRecords = new HashSet<int>();

        await using var stream = _files.OpenRead(csvPath);
        using var text = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        using var records = new CsvRecordReader(text);
        if (!records.TryReadRecord() || !ImportColumnMap.TryDetect(records.Current, out var map))
            throw new InvalidDataException("Este ficheiro já não tem o formato que tinha quando o importaste.");

        while (!cancellationToken.IsCancellationRequested && records.TryReadRecord())
        {
            if (!recordNumbers.Contains(records.RecordNumber)) continue;
            var outcome = ImportRowMapper.Map(map, records.Current, records.RecordNumber);
            if (outcome.Rejection is not null || outcome.Entry is null) { missing++; continue; }
            var host = WebsiteAddress.Host(outcome.Entry.Url);
            if (host is null || !existing.TryGetValue(Key(host, outcome.Entry.Username), out var entryId)) { missing++; continue; }

            var current = await _entries.ReadEntryAsync(session, entryId, cancellationToken).ConfigureAwait(false);
            if (current is null) { missing++; continue; }
            // Uma password igual não é uma alteração (não queimar revisão).
            if (string.Equals(current.Password, outcome.Entry.Password, StringComparison.Ordinal)) { unchanged++; resolvedRecords.Add(records.RecordNumber); continue; }

            await _entries.UpdateEntryAsync(session, current with { Password = outcome.Entry.Password }, cancellationToken).ConfigureAwait(false);
            applied++;
            resolvedRecords.Add(records.RecordNumber);
        }
        var missingRecords = recordNumbers.Except(resolvedRecords).ToHashSet();
        missing = missingRecords.Count;
        return new ImportConflictResolution(applied, unchanged, missing, missingRecords);
    }

    private async IAsyncEnumerable<LoginEntry> Rows(ImportColumnMap map, CsvRecordReader records, Stream stream,
                                                    List<ImportRowRejection> rejections, List<ImportSkippedDuplicate> duplicates, IProgress<ImportProgress>? progress,
                                                    ImportState state,
                                                    [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var sinceReport = 0;
        var lastPercent = -1;
        while (true)
        {
            // Checked before reading: once the token is seen no further row is read or counted, and the write commits the rows so far.
            if (cancellationToken.IsCancellationRequested) { state.StoppedByCancellation = true; yield break; }
            if (!records.TryReadRecord()) yield break;

            var outcome = ImportRowMapper.Map(map, records.Current, records.RecordNumber);
            if (outcome.CarriedTotp) state.CarriedTotp++;

            LoginEntry? entry = null;
            if (outcome.Rejection is not null)
            {
                rejections.Add(outcome.Rejection);
            }
            else
            {
                var host = WebsiteAddress.Host(outcome.Entry!.Url);
                // A row with no resolvable host has no key and is always imported (an import never discards).
                if (host is not null && !state.Seen.Add(Key(host, outcome.Entry.Username)))
                    duplicates.Add(new ImportSkippedDuplicate(records.RecordNumber, host, outcome.Entry.Username));
                else
                {
                    state.Accepted++;
                    entry = outcome.Entry;
                }
            }

            state.Position = stream.Position;
            if (++sinceReport >= 25 || state.Percent != lastPercent)
            {
                lastPercent = state.Percent;
                sinceReport = 0;
                progress?.Report(new ImportProgress(state.Accepted + duplicates.Count + rejections.Count, state.Accepted, duplicates.Count, rejections.Count, state.Percent));
            }

            if (entry is not null) yield return entry;
            await Task.Yield();
        }
    }

    /// <summary>Import progress: percent is bytes read (avoids reading the plaintext file twice to count rows).</summary>
    private sealed class ImportState
    {
        public HashSet<(string Host, string Username)> Seen { get; } = [];
        public int Accepted { get; set; }
        public int CarriedTotp { get; set; }
        public bool StoppedByCancellation { get; set; }
        public long Length { get; set; }
        public long Position { get; set; }
        public int Percent => Length <= 0 ? 0 : (int)Math.Clamp(100L * Position / Length, 0, 99);
    }

    private static (string Host, string Username) Key(string host, string username) =>
        (host.ToLowerInvariant(), username.ToLowerInvariant());

    /// <summary>Records the running total without marshalling, so a cancelled import still reports how many were committed.</summary>
    private sealed class LastValue : IProgress<int>
    {
        public int Value { get; private set; }
        public void Report(int value) => Value = value;
    }
}
