// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;

namespace PocketVault.WebBackup.Tests.Commands;

public sealed class BackupCommandParserTests
{
    [Fact]
    public void Audit_export_command_is_accepted()
    {
        var result = Parse("audit-export", "--config", "synthetic.json");

        Assert.Equal(0, Read<int>(result, "ExitCode"));
        Assert.Equal("AuditExport", Read<object?>(result, "Command")?.ToString());
    }

    [Fact]
    public void Verify_accepts_one_explicit_bundle_path()
    {
        var result = Parse("verify", "--config", "synthetic.json", "--bundle", "C:\\synthetic\\archive.pvb.age");

        Assert.Equal(0, Read<int>(result, "ExitCode"));
        Assert.Equal("C:\\synthetic\\archive.pvb.age", Read<object?>(result, "BundlePath"));
    }

    [Fact]
    public void Bundle_path_is_rejected_for_other_commands()
    {
        var result = Parse("status", "--config", "synthetic.json", "--bundle", "archive.pvb.age");

        Assert.Equal(2, Read<int>(result, "ExitCode"));
    }

    [Fact]
    public void Import_bak_requires_the_bak_and_an_explicit_utc_instant()
    {
        Assert.Equal(2, Read<int>(Parse("import-bak", "--config", "c.json"), "ExitCode"));
        Assert.Equal(2, Read<int>(Parse("import-bak", "--config", "c.json", "--bak", "db.bak"), "ExitCode"));
        Assert.Equal(2, Read<int>(Parse("import-bak", "--config", "c.json", "--bak", "db.bak", "--exported-utc", "2026-11-28T10:00:00"), "ExitCode"));
        Assert.Equal(2, Read<int>(Parse("import-bak", "--config", "c.json", "--bak", "db.bak", "--exported-utc", "ontem"), "ExitCode"));
    }

    [Fact]
    public void Import_bak_accepts_its_arguments_and_exposes_the_request()
    {
        var result = Parse("import-bak", "--config", "c.json", "--bak", "db.bak", "--exported-utc", "2026-11-28T10:00:00Z",
            "--sha256", new string('a', 64), "--documents-dir", "docs");

        Assert.Equal(0, Read<int>(result, "ExitCode"));
        Assert.Equal("ImportBak", Read<object?>(result, "Command")?.ToString());
        var request = Read<object?>(result, "Import")!;
        Assert.Equal("db.bak", Read<string>(request, "BakPath"));
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero), Read<DateTimeOffset>(request, "ExportedUtc"));
        Assert.Equal(new string('a', 64), Read<string>(request, "ExpectedSha256"));
        Assert.Equal("docs", Read<string>(request, "DocumentsDirectory"));
    }

    [Fact]
    public void Import_arguments_are_rejected_for_other_commands()
    {
        Assert.Equal(2, Read<int>(Parse("package", "--config", "c.json", "--bak", "db.bak"), "ExitCode"));
    }

    [Fact]
    public void Unknown_command_maps_to_usage_exit_code()
    {
        var assembly = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "PocketVault.WebBackup.dll"));
        var parser = assembly.GetType("PocketVault.WebBackup.Commands.BackupCommandParser");
        Assert.NotNull(parser);

        var parse = parser!.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, [typeof(string[])]);
        Assert.NotNull(parse);
        var result = parse!.Invoke(null, [new[] { "unexpected-command" }]);
        Assert.NotNull(result);

        var exitCode = result!.GetType().GetProperty("ExitCode")?.GetValue(result);
        Assert.Equal(2, Convert.ToInt32(exitCode, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static object Parse(params string[] arguments)
    {
        var assembly = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "PocketVault.WebBackup.dll"));
        var parser = assembly.GetType("PocketVault.WebBackup.Commands.BackupCommandParser");
        Assert.NotNull(parser);

        var parse = parser!.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, [typeof(string[])]);
        Assert.NotNull(parse);
        var result = parse!.Invoke(null, [arguments]);
        Assert.NotNull(result);
        return result!;
    }

    private static T? Read<T>(object value, string propertyName)
    {
        var property = value.GetType().GetProperty(propertyName);
        if (property is null) return default;
        var result = property.GetValue(value);
        return result is T typed ? typed : result is null ? default : (T)Convert.ChangeType(result, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }
}
