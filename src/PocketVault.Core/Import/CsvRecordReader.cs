// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace PocketVault.Core.Import;

/// <summary>
/// Streaming RFC 4180 reader. It never materialises the whole document and never holds
/// more than one record, because the documents it reads are password exports.
/// </summary>
/// <remarks>
/// The strings in <see cref="Current"/> hold plaintext passwords and cannot be zeroed; the mitigation
/// is lifetime (unreferenced once encrypted). The block and field buffers it owns are zeroed as soon
/// as no longer needed and on disposal, hence no <see cref="System.Text.StringBuilder"/> (its chunks
/// cannot be zeroed). It does not own or dispose the <see cref="TextReader"/>.
/// </remarks>
public sealed class CsvRecordReader : IDisposable
{
    public const int DefaultMaximumFieldLength = 65536;
    public const int DefaultMaximumFieldCount = 64;

    private const int BlockLength = 4096;

    private readonly TextReader _reader;
    private readonly int _maximumFieldLength;
    private readonly int _maximumFieldCount;
    private readonly List<string> _fields = [];

    private char[] _block = new char[BlockLength];
    private int _blockFilled;
    private int _blockPosition;

    private char[] _field;
    private int _fieldLength;

    private bool _endOfInput;
    private bool _byteOrderMarkChecked;
    private bool _disposed;

    public CsvRecordReader(TextReader reader,
                           int maximumFieldLength = DefaultMaximumFieldLength,
                           int maximumFieldCount = DefaultMaximumFieldCount)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumFieldLength, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumFieldCount, 1);
        _reader = reader;
        _maximumFieldLength = maximumFieldLength;
        _maximumFieldCount = maximumFieldCount;
        _field = new char[Math.Min(256, maximumFieldLength)];
    }

    /// <summary>
    /// One-based number of the record just read; a quoted newline counts once and a skipped blank
    /// line still consumes a number, matching what the user counts in the export.
    /// </summary>
    public int RecordNumber { get; private set; }

    /// <summary>Valid only until the next TryReadRecord.</summary>
    public IReadOnlyList<string> Current => _fields;

    public bool TryReadRecord()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_byteOrderMarkChecked)
        {
            _byteOrderMarkChecked = true;
            // Exports re-encoded by other tools can carry a BOM into the first field.
            if (Peek() == '﻿') _blockPosition++;
        }

        while (true)
        {
            if (Peek() < 0) return false;
            RecordNumber++;
            _fields.Clear();
            // Real exports contain blank lines; they are skipped rather than rejected.
            if (!ReadRecordIsBlank()) return true;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Zero(_field);
        Zero(_block);
        _fields.Clear();
    }

    private bool ReadRecordIsBlank()
    {
        var blank = true;
        while (true)
        {
            if (ReadField() || _fieldLength > 0) blank = false;
            AddField();

            var next = Peek();
            if (next < 0) break;
            if (next == ',')
            {
                _blockPosition++;
                blank = false;   // a comma means the record has more than one field
                continue;
            }
            ConsumeLineEnding();
            break;
        }
        return blank;
    }

    /// <summary>Returns true when the field was quoted.</summary>
    private bool ReadField()
    {
        if (Peek() == '"')
        {
            _blockPosition++;
            ReadQuotedField();
            return true;
        }

        while (true)
        {
            var current = Peek();
            if (current < 0 || current == ',' || current == '\n' || current == '\r') return false;
            _blockPosition++;
            Append((char)current);
        }
    }

    private void ReadQuotedField()
    {
        while (true)
        {
            var current = ReadChar();
            if (current < 0)
                throw new InvalidDataException($"O ficheiro termina com um campo entre aspas por fechar, no registo {RecordNumber}.");

            if (current == '"')
            {
                if (Peek() == '"') { _blockPosition++; Append('"'); continue; }

                var next = Peek();
                if (next < 0 || next == ',' || next == '\n' || next == '\r') return;
                throw new InvalidDataException($"O registo {RecordNumber} tem texto a seguir a uma aspa de fecho.");
            }

            if (current == '\r')
            {
                // A newline inside quotes is content; normalised so a note never carries a stray CR.
                if (Peek() == '\n') _blockPosition++;
                Append('\n');
                continue;
            }

            Append((char)current);
        }
    }

    private void ConsumeLineEnding()
    {
        if (ReadChar() == '\r' && Peek() == '\n') _blockPosition++;
    }

    private void Append(char value)
    {
        // Checked before the character lands, so an oversized field is refused before a huge allocation.
        if (_fieldLength == _maximumFieldLength)
            throw new InvalidDataException($"O registo {RecordNumber} tem um campo com mais de {_maximumFieldLength} caracteres.");
        if (_fieldLength == _field.Length) Grow();
        _field[_fieldLength++] = value;
    }

    private void Grow()
    {
        var larger = new char[Math.Min(_field.Length * 2, _maximumFieldLength)];
        Array.Copy(_field, larger, _fieldLength);
        Zero(_field);   // the old buffer still holds field content
        _field = larger;
    }

    private void AddField()
    {
        if (_fields.Count == _maximumFieldCount)
            throw new InvalidDataException($"O registo {RecordNumber} tem mais de {_maximumFieldCount} campos.");
        _fields.Add(new string(_field, 0, _fieldLength));
        Zero(_field.AsSpan(0, _fieldLength));
        _fieldLength = 0;
    }

    private int Peek()
    {
        if (_blockPosition < _blockFilled) return _block[_blockPosition];
        if (_endOfInput) return -1;

        Zero(_block);   // the outgoing block held raw export content
        _blockFilled = _reader.Read(_block, 0, _block.Length);
        _blockPosition = 0;
        if (_blockFilled <= 0) { _blockFilled = 0; _endOfInput = true; return -1; }
        return _block[0];
    }

    private int ReadChar()
    {
        var current = Peek();
        if (current >= 0) _blockPosition++;
        return current;
    }

    private static void Zero(Span<char> buffer) => CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
}
