// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Import;

namespace PocketVault.UnitTests;

/// <summary>
/// Every input here is synthetic. A real password export must never reach a fixture.
/// </summary>
public sealed class CsvRecordReaderTests
{
    private static List<string[]> ReadAll(string text,
                                          int maximumFieldLength = CsvRecordReader.DefaultMaximumFieldLength,
                                          int maximumFieldCount = CsvRecordReader.DefaultMaximumFieldCount)
    {
        using var reader = new CsvRecordReader(new StringReader(text), maximumFieldLength, maximumFieldCount);
        var records = new List<string[]>();
        while (reader.TryReadRecord()) records.Add([.. reader.Current]);
        return records;
    }

    [Fact]
    public void UnquotedFieldsKeepTheirOrder()
    {
        var records = ReadAll("a,b,c");
        Assert.Single(records);
        Assert.Equal(["a", "b", "c"], records[0]);
    }

    [Fact]
    public void QuotedFieldKeepsItsComma()
    {
        var records = ReadAll("\"a,b\",c");
        Assert.Equal(["a,b", "c"], records[0]);
    }

    [Fact]
    public void DoubledQuoteBecomesOneLiteralQuote()
    {
        var records = ReadAll("\"di\"\"z\",x");
        Assert.Equal("di\"z", records[0][0]);
    }

    [Fact]
    public void QuotedNewlineStaysInsideOneRecord()
    {
        using var reader = new CsvRecordReader(new StringReader("\"first\nsecond\",b"));

        Assert.True(reader.TryReadRecord());
        Assert.Equal("first\nsecond", reader.Current[0]);
        Assert.Equal(1, reader.RecordNumber);
        Assert.False(reader.TryReadRecord());
    }

    [Theory]
    [InlineData("a\r\nb")]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    public void EveryLineEndingSeparatesRecords(string text) => Assert.Equal(2, ReadAll(text).Count);

    [Fact]
    public void QuotedCarriageReturnLineFeedIsNormalisedToLineFeed()
    {
        // An imported note must not carry a stray carriage return into the vault.
        var records = ReadAll("\"x\r\ny\"");
        Assert.Equal("x\ny", records[0][0]);
    }

    [Fact]
    public void ByteOrderMarkDoesNotReachTheFirstField()
    {
        var records = ReadAll("﻿name,url");
        Assert.Equal("name", records[0][0]);
    }

    [Fact]
    public void TrailingEmptyFieldsArePreserved()
    {
        var records = ReadAll("a,b,,");
        Assert.Equal(4, records[0].Length);
        Assert.Equal("", records[0][2]);
        Assert.Equal("", records[0][3]);
    }

    [Fact]
    public void BlankLineIsSkippedRatherThanReturned()
    {
        var records = ReadAll("a,b\n\nc,d");
        Assert.Equal(2, records.Count);
        Assert.Equal("c", records[1][0]);
    }

    [Fact]
    public void LastRecordSurvivesAMissingTrailingNewline()
    {
        var records = ReadAll("a,b\nc,d");
        Assert.Equal(2, records.Count);
        Assert.Equal(["c", "d"], records[1]);
    }

    [Fact]
    public void UnterminatedQuoteFailsWithoutRevealingTheValue()
    {
        var error = Assert.Throws<InvalidDataException>(() => ReadAll("a,\"synthetic-secret"));

        Assert.Contains("registo 1", error.Message);
        Assert.DoesNotContain("synthetic-secret", error.Message);
    }

    [Fact]
    public void TextAfterAClosingQuoteFails()
    {
        var error = Assert.Throws<InvalidDataException>(() => ReadAll("\"ab\"c,d"));
        Assert.Contains("aspa de fecho", error.Message);
    }

    [Fact]
    public void OversizedFieldFailsNamingOnlyTheLimit()
    {
        var error = Assert.Throws<InvalidDataException>(() => ReadAll(new string('x', 50), maximumFieldLength: 10));

        Assert.Contains("10 caracteres", error.Message);
        Assert.DoesNotContain("xxxxx", error.Message);
    }

    [Fact]
    public void TooManyFieldsFails()
    {
        var error = Assert.Throws<InvalidDataException>(() => ReadAll("a,b,c,d,e", maximumFieldCount: 3));
        Assert.Contains("mais de 3 campos", error.Message);
    }

    [Fact]
    public void RecordNumberCountsRecordsNotPhysicalLines()
    {
        using var reader = new CsvRecordReader(new StringReader("\"a\nb\",x\nsecond,y"));

        reader.TryReadRecord();
        Assert.Equal(1, reader.RecordNumber);
        reader.TryReadRecord();
        Assert.Equal(2, reader.RecordNumber);
        Assert.Equal("second", reader.Current[0]);
    }

    [Fact]
    public void DisposeIsIdempotentAndClosesTheReaderForUse()
    {
        var reader = new CsvRecordReader(new StringReader("a"));

        reader.Dispose();
        reader.Dispose();

        Assert.Throws<ObjectDisposedException>(() => reader.TryReadRecord());
    }

    [Fact]
    public void EmptyInputYieldsNoRecords() => Assert.Empty(ReadAll(""));

    [Fact]
    public void HeaderWithoutDataRowsYieldsOneRecord() => Assert.Single(ReadAll("name,url\n"));

    [Fact]
    public void RejectsNonPositiveLimits()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CsvRecordReader(new StringReader(""), maximumFieldLength: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CsvRecordReader(new StringReader(""), maximumFieldCount: 0));
    }
}
