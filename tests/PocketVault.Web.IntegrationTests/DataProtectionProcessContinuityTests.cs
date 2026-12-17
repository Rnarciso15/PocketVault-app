// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Web.IntegrationTests;

public sealed class DataProtectionProcessContinuityTests
{
    [Fact]
    public void Persisted_key_ring_survives_process_restart_and_synthetic_backup_restore()
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-dp-process-");
        var activeKeys = Directory.CreateDirectory(Path.Combine(root.FullName, "active-keys")).FullName;
        var backup = Directory.CreateDirectory(Path.Combine(root.FullName, "backup")).FullName;
        var replacementKeys = Directory.CreateDirectory(Path.Combine(root.FullName, "replacement-keys")).FullName;
        var payloads = new[]
        {
            (Kind: "cookie", Input: Encoding.UTF8.GetBytes("unused-synthetic-cookie-input"), Expected: Encoding.UTF8.GetBytes("synthetic-account")),
            (Kind: "totp", Input: RandomNumberGenerator.GetBytes(20), Expected: (byte[])null!),
            (Kind: "outbox", Input: Encoding.UTF8.GetBytes("{\"to\":\"synthetic@example.invalid\",\"subject\":\"Synthetic\"}"), Expected: (byte[])null!)
        };
        for (var index = 1; index < payloads.Length; index++)
            payloads[index].Expected = payloads[index].Input;
        try
        {
            foreach (var payload in payloads)
            {
                var inputPath = Path.Combine(root.FullName, $"{payload.Kind}-input.bin");
                var protectedPath = Path.Combine(root.FullName, $"{payload.Kind}-protected.bin");
                File.WriteAllBytes(inputPath, payload.Input);
                Assert.Equal(0, RunProbe("protect", payload.Kind, activeKeys, inputPath, protectedPath));
            }
            Assert.NotEmpty(Directory.GetFiles(activeKeys, "key-*.xml"));
            foreach (var keyFile in Directory.GetFiles(activeKeys, "key-*.xml"))
                File.Copy(keyFile, Path.Combine(backup, Path.GetFileName(keyFile)));

            foreach (var payload in payloads)
            {
                var protectedPath = Path.Combine(root.FullName, $"{payload.Kind}-protected.bin");
                var outputPath = Path.Combine(root.FullName, $"{payload.Kind}-restart-output.bin");
                Assert.Equal(0, RunProbe("unprotect", payload.Kind, activeKeys, protectedPath, outputPath));
                Assert.Equal(payload.Expected, File.ReadAllBytes(outputPath));

                var replacementOutputPath = Path.Combine(root.FullName, $"{payload.Kind}-replacement-output.bin");
                Assert.NotEqual(0, RunProbe("unprotect", payload.Kind, replacementKeys, protectedPath, replacementOutputPath));
                Assert.False(File.Exists(replacementOutputPath));
            }

            foreach (var keyFile in Directory.GetFiles(activeKeys, "key-*.xml")) File.Delete(keyFile);
            foreach (var keyFile in Directory.GetFiles(backup, "key-*.xml"))
                File.Copy(keyFile, Path.Combine(activeKeys, Path.GetFileName(keyFile)));

            foreach (var payload in payloads)
            {
                var protectedPath = Path.Combine(root.FullName, $"{payload.Kind}-protected.bin");
                var outputPath = Path.Combine(root.FullName, $"{payload.Kind}-restore-output.bin");
                Assert.Equal(0, RunProbe("unprotect", payload.Kind, activeKeys, protectedPath, outputPath));
                Assert.Equal(payload.Expected, File.ReadAllBytes(outputPath));
            }
        }
        finally
        {
            foreach (var payload in payloads)
                CryptographicOperations.ZeroMemory(payload.Input);
            root.Delete(recursive: true);
        }
    }

    private static int RunProbe(string operation, string payloadKind, string keyPath, string inputPath, string outputPath)
    {
        var repositoryRoot = FindRepositoryRoot();
        var configuration = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))?.Name
            ?? throw new InvalidOperationException("The test build configuration could not be resolved.");
        var probePath = Path.Combine(repositoryRoot, "tests", "PocketVault.DataProtectionProcessProbe", "bin",
            configuration, "net10.0", "PocketVault.DataProtectionProcessProbe.dll");
        Assert.True(File.Exists(probePath), "The Data Protection process probe must be built with the integration tests.");

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add(probePath);
        process.StartInfo.ArgumentList.Add(operation);
        process.StartInfo.ArgumentList.Add(payloadKind);
        process.StartInfo.ArgumentList.Add(keyPath);
        process.StartInfo.ArgumentList.Add(inputPath);
        process.StartInfo.ArgumentList.Add(outputPath);
        Assert.True(process.Start());
        _ = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The synthetic Data Protection process probe timed out.");
        }

        return process.ExitCode;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root could not be resolved.");
    }
}
