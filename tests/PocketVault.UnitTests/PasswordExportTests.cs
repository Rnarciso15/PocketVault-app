// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Text;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Application.Export;
using PocketVault.Core.Import;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>Exportar palavras-passe: formato CSV legível por outros gestores, com a password principal pedida outra vez. Só dados sintéticos.</summary>
public sealed class PasswordExportTests
{
    [Theory]
    [InlineData("simples", "simples")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("diz \"olá\"", "\"diz \"\"olá\"\"\"")]
    [InlineData("linha1\nlinha2", "\"linha1\nlinha2\"")]
    [InlineData(" com espaço", "\" com espaço\"")]
    [InlineData("", "")]
    public void FieldsAreQuotedPerRfc4180(string input, string expected) => Assert.Equal(expected, PasswordExportService.Quote(input));

    [Fact]
    public void ExportedTextRoundTripsThroughThePocketVaultCsvReader()
    {
        var row = string.Join(',', PasswordExportService.Quote("Site, A"), PasswordExportService.Quote("https://exemplo.test"),
            PasswordExportService.Quote("ana@exemplo.test"), PasswordExportService.Quote("p\"w,1\n2"), PasswordExportService.Quote("nota\ncom linhas"));
        using var reader = new CsvRecordReader(new StringReader(PasswordExportService.Header + "\r\n" + row + "\r\n"));
        Assert.True(reader.TryReadRecord());
        Assert.True(reader.TryReadRecord());
        Assert.Equal(["Site, A", "https://exemplo.test", "ana@exemplo.test", "p\"w,1\n2", "nota\ncom linhas"], reader.Current.ToArray());
    }

    [Fact]
    public async Task AWrongPasswordExportsNothingAndNeverAsksForAFile()
    {
        var export = new FakeExport { Correct = "certa" };
        var picker = new FakePicker();
        var status = new List<string>();
        var (page, dispose) = await PageAsync(export, picker, "errada", status);
        try
        {
            await page.ExportCommand.ExecuteAsync();
            Assert.Equal(0, picker.Picks);
            Assert.Equal(0, export.Exports);
            Assert.Contains(status, s => s.Contains("incorreta"));
        }
        finally { await dispose(); }
    }

    [Fact]
    public async Task ACorrectPasswordWritesTheFileTheUserChose()
    {
        var path = Path.Combine(Path.GetTempPath(), "pv-export-" + Guid.NewGuid().ToString("N") + ".csv");
        var export = new FakeExport { Correct = "certa" };
        var status = new List<string>();
        var (page, dispose) = await PageAsync(export, new FakePicker { Path = path }, "certa", status);
        try
        {
            await page.ExportCommand.ExecuteAsync();
            Assert.Equal(1, export.Exports);
            Assert.Equal(PasswordExportService.Header + "\r\n", File.ReadAllText(path));
            Assert.Contains(status, s => s.Contains("não está cifrado"));
        }
        finally { await dispose(); if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task DecliningTheWarningDoesNothing()
    {
        var export = new FakeExport { Correct = "certa" };
        var picker = new FakePicker();
        var (page, dispose) = await PageAsync(export, picker, "certa", [], confirm: false);
        try
        {
            await page.ExportCommand.ExecuteAsync();
            Assert.Equal(0, picker.Picks);
            Assert.Equal(0, export.Exports);
        }
        finally { await dispose(); }
    }

    private static async Task<(BackupsViewModel Page, Func<Task> Dispose)> PageAsync(FakeExport export, FakePicker picker, string typed, List<string> status, bool confirm = true)
    {
        var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = confirm, MasterPassword = typed };
        var page = new BackupsViewModel(new FeaturePresentationTests.TestBackups(), () => true, () => Task.CompletedTask, dialogs, status.Add,
            session: () => fixture.Shell.Session, passwordExport: export, exportPicker: picker);
        return (page, async () => await fixture.DisposeAsync());
    }

    private sealed class FakeExport : IPasswordExportService
    {
        public string Correct = "";
        public int Exports;
        public Task<bool> VerifyPasswordAsync(IVaultSession session, string password, CancellationToken cancellationToken = default) => Task.FromResult(password == Correct);
        public async Task<int> ExportAsync(IVaultSession session, Stream destination, CancellationToken cancellationToken = default)
        {
            Exports++;
            await destination.WriteAsync(Encoding.UTF8.GetBytes(PasswordExportService.Header + "\r\n"), cancellationToken);
            return 0;
        }
    }

    private sealed class FakePicker : ICsvExportPicker
    {
        public string? Path; public int Picks;
        public string? PickCsvToSave() { Picks++; return Path; }
    }
}
