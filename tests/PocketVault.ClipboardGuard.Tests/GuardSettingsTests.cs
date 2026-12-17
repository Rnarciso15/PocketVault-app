// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.ClipboardGuard.Tests;

public class GuardSettingsTests
{
    [Fact]
    public void AMissingFileFallsBackToTheDefaultPortAndAnEmptyAllowlist()
    {
        var settings = GuardSettings.LoadOrDefault(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));

        Assert.Equal(GuardSettings.DefaultPort, settings.Port);
        Assert.Empty(settings.AllowedOrigins);
    }

    [Fact]
    public void AValidFileIsReadAsIs()
    {
        var path = WriteTempFile("""{"port": 9999, "allowedOrigins": ["https://vault.example.test"]}""");
        try
        {
            var settings = GuardSettings.LoadOrDefault(path);

            Assert.Equal(9999, settings.Port);
            Assert.Equal(["https://vault.example.test"], settings.AllowedOrigins);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ACorruptFileFailsClosedRatherThanCrashing()
    {
        var path = WriteTempFile("not json at all");
        try
        {
            var settings = GuardSettings.LoadOrDefault(path);

            Assert.Equal(GuardSettings.DefaultPort, settings.Port);
            Assert.Empty(settings.AllowedOrigins);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteTempFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        File.WriteAllText(path, content);
        return path;
    }
}
