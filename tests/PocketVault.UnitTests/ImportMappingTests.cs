// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Import;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// Synthetic rows only, and every host uses the reserved .invalid top-level domain so no
/// test can name a real service.
/// </summary>
public sealed class ImportMappingTests
{
    private static readonly string[] GoogleHeader = ["name", "url", "username", "password", "note"];
    private static readonly string[] IcloudHeader = ["Title", "URL", "Username", "Password", "Notes", "OTPAuth"];

    private static ImportColumnMap Detect(string[] header)
    {
        Assert.True(ImportColumnMap.TryDetect(header, out var map));
        return map;
    }

    private static readonly string[] BitwardenHeader = ["folder", "favorite", "type", "name", "notes", "fields", "reprompt", "login_uri", "login_username", "login_password", "login_totp"];
    private static readonly string[] KeePassHeader = ["Group", "Title", "Username", "Password", "URL", "Notes", "TOTP", "Icon", "Last Modified", "Created"];

    [Fact]
    public void BitwardenHeaderIsRecognised()
    {
        var map = Detect(BitwardenHeader);
        Assert.Equal(ImportFormat.Bitwarden, map.Format);
        Assert.Equal(0, map.Folder);
        Assert.Equal(2, map.Type);
        Assert.Equal(10, map.OtpAuth);
    }

    [Fact]
    public void KeePassXcHeaderIsRecognisedAndIsNotTakenForIcloud()
    {
        var map = Detect(KeePassHeader);
        Assert.Equal(ImportFormat.KeePassXc, map.Format);
        Assert.Equal(0, map.Folder);
        Assert.Equal(6, map.OtpAuth);
        Assert.Equal(ImportFormat.IcloudPasswords, Detect(IcloudHeader).Format);
    }

    [Fact]
    public void BitwardenNonLoginItemsAreRefusedByType()
    {
        var map = Detect(BitwardenHeader);
        foreach (var type in new[] { "note", "card", "identity" })
        {
            var outcome = ImportRowMapper.Map(map, ["", "0", type, "Item", "", "", "0", "", "", "", ""], 4);
            Assert.Null(outcome.Entry);
            Assert.Equal(ImportRejectionReason.NotALogin, outcome.Rejection!.Reason);
        }
    }

    [Fact]
    public void BitwardenLoginKeepsFolderFirstUriAndTotp()
    {
        var outcome = ImportRowMapper.Map(Detect(BitwardenHeader),
            ["Banca", "1", "login", "Conta", "uma nota", "", "0", "https://a.example.invalid\nhttps://b.example.invalid", "u", "p", "otpauth://totp/synthetic"], 2);
        var entry = outcome.Entry!;
        Assert.Equal("Banca", entry.Category);
        Assert.Equal("https://a.example.invalid", entry.Url);
        Assert.True(outcome.CarriedTotp);
        Assert.Equal("uma nota\n\nTOTP (importado): otpauth://totp/synthetic", entry.Notes);
    }

    [Fact]
    public void KeePassRootAndReservedGroupsBecomeNoCategory()
    {
        var map = Detect(KeePassHeader);
        foreach (var group in new[] { "Root", "", "Sem pasta", "Todas" })
            Assert.Null(ImportRowMapper.Map(map, [group, "Conta", "u", "p", "https://a.example.invalid", "", "", "", "", ""], 1).Entry!.Category);
        Assert.Equal("Root/Email", ImportRowMapper.Map(map, ["Root/Email", "Conta", "u", "p", "https://a.example.invalid", "", "", "", "", ""], 1).Entry!.Category);
    }

    [Fact]
    public void GoogleHeaderIsRecognisedWithItsIndices()
    {
        var map = Detect(GoogleHeader);

        Assert.Equal(ImportFormat.GooglePasswordManager, map.Format);
        Assert.Equal(0, map.Name);
        Assert.Equal(1, map.Url);
        Assert.Equal(2, map.Username);
        Assert.Equal(3, map.Password);
        Assert.Equal(4, map.Notes);
        Assert.Equal(ImportColumnMap.Absent, map.OtpAuth);
    }

    [Fact]
    public void IcloudHeaderIsRecognisedWithItsOtpColumn()
    {
        var map = Detect(IcloudHeader);

        Assert.Equal(ImportFormat.IcloudPasswords, map.Format);
        Assert.Equal(5, map.OtpAuth);
    }

    [Fact]
    public void GooglePluralNotesSpellingIsAccepted()
    {
        var map = Detect(["name", "url", "username", "password", "notes"]);
        Assert.Equal(4, map.Notes);
    }

    [Fact]
    public void MissingNotesColumnIsNotAnError()
    {
        var map = Detect(["name", "url", "username", "password"]);
        Assert.Equal(ImportColumnMap.Absent, map.Notes);
    }

    [Fact]
    public void CasingWhitespaceAndAByteOrderMarkDoNotDefeatDetection()
    {
        var map = Detect(["﻿  Name ", "URL", "UserName", "PASSWORD", "Note"]);
        Assert.Equal(ImportFormat.GooglePasswordManager, map.Format);
    }

    [Fact]
    public void AnUnknownExtraColumnIsIgnored()
    {
        // Both vendors have added columns between versions.
        var map = Detect(["name", "url", "username", "password", "note", "something_new"]);
        Assert.Equal(3, map.Password);
    }

    [Fact]
    public void UnrecognisedHeaderIsRefused() =>
        Assert.False(ImportColumnMap.TryDetect(["a", "b", "c"], out _));

    [Fact]
    public void EmptyHeaderIsRefused() => Assert.False(ImportColumnMap.TryDetect([], out _));

    [Fact]
    public void DuplicateColumnNameFailsClosed() =>
        Assert.False(ImportColumnMap.TryDetect(["name", "url", "username", "password", "url"], out _));

    [Fact]
    public void HeaderCarryingBothNameAndTitleFailsClosed() =>
        Assert.False(ImportColumnMap.TryDetect(["name", "title", "url", "username", "password"], out _));

    [Fact]
    public void RaggedRowCoercesMissingCellsToEmptyNeverNull()
    {
        var outcome = ImportRowMapper.Map(Detect(GoogleHeader), ["Conta", "https://a.example.invalid"], 7);

        var entry = Assert.IsType<LoginEntry>(outcome.Entry);
        Assert.Equal("", entry.Username);
        Assert.Equal("", entry.Password);
        Assert.Equal("", entry.Notes);
    }

    [Fact]
    public void EmptyTitleTakesItsNameFromTheHost()
    {
        var outcome = ImportRowMapper.Map(Detect(GoogleHeader), ["", "https://accounts.example.invalid/login?x=1", "u", "p", ""], 1);
        Assert.Equal("accounts.example.invalid", outcome.Entry!.Name);
    }

    [Fact]
    public void EmptyTitleWithoutAnHttpUrlFallsBackToTheRawUrl()
    {
        var outcome = ImportRowMapper.Map(Detect(GoogleHeader), ["", "android://com.example.invalid", "u", "p", ""], 1);
        Assert.Equal("android://com.example.invalid", outcome.Entry!.Name);
    }

    [Fact]
    public void EmptyTitleAndUrlFallBackToTheUsername()
    {
        var outcome = ImportRowMapper.Map(Detect(GoogleHeader), ["", "", "synthetic-user", "p", ""], 1);
        Assert.Equal("synthetic-user", outcome.Entry!.Name);
    }

    [Fact]
    public void ARowWithNothingToNameItIsRejected()
    {
        var outcome = ImportRowMapper.Map(Detect(GoogleHeader), ["", "", "", "p", ""], 42);

        Assert.Null(outcome.Entry);
        Assert.Equal(ImportRejectionReason.EmptyName, outcome.Rejection!.Reason);
        Assert.Equal(42, outcome.Rejection.RecordNumber);
    }

    [Fact]
    public void AMappedRowCarriesTheVaultDefaults()
    {
        var outcome = ImportRowMapper.Map(Detect(GoogleHeader), ["Conta", "https://a.example.invalid", "u", "p", "n"], 1);
        var entry = outcome.Entry!;

        Assert.Equal(Guid.Empty, entry.Id);
        Assert.Equal(0, entry.Revision);
        Assert.Null(entry.Category);        // never the reserved "Sem pasta"
        Assert.Empty(entry.Tags);
        Assert.False(entry.IsFavorite);
        Assert.Null(LoginEntryLimits.FindViolation(entry));
    }

    [Fact]
    public void OtpAuthIsAppendedToExistingNotes()
    {
        var outcome = ImportRowMapper.Map(Detect(IcloudHeader),
            ["Conta", "https://a.example.invalid", "u", "p", "uma nota", "otpauth://totp/synthetic"], 1);

        Assert.True(outcome.CarriedTotp);
        Assert.Equal("uma nota\n\nTOTP (importado): otpauth://totp/synthetic", outcome.Entry!.Notes);
    }

    [Fact]
    public void OtpAuthWithoutNotesLeavesNoLeadingBlankLines()
    {
        var outcome = ImportRowMapper.Map(Detect(IcloudHeader),
            ["Conta", "https://a.example.invalid", "u", "p", "", "otpauth://totp/synthetic"], 1);

        Assert.Equal("TOTP (importado): otpauth://totp/synthetic", outcome.Entry!.Notes);
    }

    [Fact]
    public void NoOtpAuthLeavesTheNotesAloneAndReportsNoTotp()
    {
        var outcome = ImportRowMapper.Map(Detect(IcloudHeader),
            ["Conta", "https://a.example.invalid", "u", "p", "uma nota", ""], 1);

        Assert.False(outcome.CarriedTotp);
        Assert.Equal("uma nota", outcome.Entry!.Notes);
    }

    [Fact]
    public void OtpAuthThatOverflowsTheNotesIsRejectedRatherThanTruncated()
    {
        var notes = new string('n', LoginEntryLimits.Notes - 4);
        var outcome = ImportRowMapper.Map(Detect(IcloudHeader),
            ["Conta", "https://a.example.invalid", "u", "p", notes, "otpauth://totp/synthetic"], 9);

        Assert.Null(outcome.Entry);
        Assert.Equal(ImportRejectionReason.FieldTooLong, outcome.Rejection!.Reason);
        Assert.Equal(LoginEntryField.Notes, outcome.Rejection.Field);
    }

    [Fact]
    public void AnOversizedPasswordIsRejectedNamingOnlyTheFieldAndTheNumbers()
    {
        var password = new string('p', LoginEntryLimits.Password + 1);
        var outcome = ImportRowMapper.Map(Detect(GoogleHeader), ["Conta", "https://a.example.invalid", "u", password, ""], 13);

        Assert.Null(outcome.Entry);
        var rejection = outcome.Rejection!;
        Assert.Equal(ImportRejectionReason.FieldTooLong, rejection.Reason);
        Assert.Equal(LoginEntryField.Password, rejection.Field);
        Assert.Equal(LoginEntryLimits.Password, rejection.Limit);
        Assert.Equal(LoginEntryLimits.Password + 1, rejection.Actual);
        Assert.Equal(13, rejection.RecordNumber);
    }

    [Fact]
    public void AnOversizedTitleIsRejectedAsTheNameField()
    {
        var outcome = ImportRowMapper.Map(Detect(GoogleHeader),
            [new string('t', LoginEntryLimits.Name + 1), "https://a.example.invalid", "u", "p", ""], 1);

        Assert.Equal(LoginEntryField.Name, outcome.Rejection!.Field);
    }
}
