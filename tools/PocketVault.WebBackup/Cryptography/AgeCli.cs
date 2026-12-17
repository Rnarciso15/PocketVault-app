// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.WebBackup.Cryptography;

public sealed class AgeCli(string executablePath, TimeSpan? timeout = null)
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromMinutes(10);

    public Task EncryptAsync(string inputPath, string outputPath, IReadOnlyList<string> recipients, CancellationToken cancellationToken) =>
        RunAsync(inputPath, outputPath, recipients, null, encrypt: true, cancellationToken);

    public Task DecryptAsync(string inputPath, string outputPath, string identityFile, CancellationToken cancellationToken) =>
        RunAsync(inputPath, outputPath, [], identityFile, encrypt: false, cancellationToken);

    private async Task RunAsync(string inputPath, string outputPath, IReadOnlyList<string> recipients,
        string? identityFile, bool encrypt, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            throw new InvalidOperationException("The configured age executable is unavailable.");
        if (!File.Exists(inputPath)) throw new FileNotFoundException("The age input file is unavailable.");
        if (File.Exists(outputPath)) throw new IOException("The age output file already exists.");
        if (encrypt && recipients.Count == 0) throw new InvalidOperationException("At least one age recipient is required.");
        if (!encrypt && (string.IsNullOrWhiteSpace(identityFile) || !File.Exists(identityFile)))
            throw new InvalidOperationException("A configured age identity file is unavailable.");
        await EnsureSupportedVersionAsync(cancellationToken).ConfigureAwait(false);

        var start = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        if (encrypt)
        {
            start.ArgumentList.Add("--encrypt");
            foreach (var recipient in recipients)
            {
                if (string.IsNullOrWhiteSpace(recipient) || !recipient.StartsWith("age1", StringComparison.Ordinal))
                    throw new InvalidOperationException("A configured age recipient is invalid.");
                start.ArgumentList.Add("--recipient");
                start.ArgumentList.Add(recipient);
            }
        }
        else
        {
            start.ArgumentList.Add("--decrypt");
            start.ArgumentList.Add("--identity");
            start.ArgumentList.Add(identityFile!);
        }
        start.ArgumentList.Add("--output");
        start.ArgumentList.Add(outputPath);
        start.ArgumentList.Add(inputPath);

        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("The age process could not be started.");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException("The configured age process could not be started.");
        }

        var drainOutput = DrainBoundedAsync(process.StandardOutput, cancellationToken);
        var drainError = DrainBoundedAsync(process.StandardError, cancellationToken);
        using var timeoutSource = new CancellationTokenSource(_timeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        try
        {
            await process.WaitForExitAsync(linkedSource.Token).ConfigureAwait(false);
            await Task.WhenAll(drainOutput, drainError).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            TryDelete(outputPath);
            if (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                throw new TimeoutException("The age operation exceeded its configured timeout.");
            throw;
        }

        if (process.ExitCode != 0)
        {
            TryDelete(outputPath);
            throw new CryptographicException("The age operation failed; its diagnostic output was suppressed.");
        }
        if (!File.Exists(outputPath))
            throw new CryptographicException("The age operation did not produce an output file.");
    }

    private async Task EnsureSupportedVersionAsync(CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        start.ArgumentList.Add("--version");
        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("The age version check could not start.");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException("The configured age process could not be started.");
        }

        var stdout = ReadBoundedAsync(process.StandardOutput, 128, cancellationToken);
        var stderr = DrainBoundedAsync(process.StandardError, cancellationToken);
        using var timeoutSource = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        try
        {
            await process.WaitForExitAsync(linkedSource.Token).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }

        var versionText = (await stdout.ConfigureAwait(false)).Trim();
        if (process.ExitCode != 0 || !versionText.StartsWith('v')
            || !Version.TryParse(versionText[1..], out var version)
            || version < new Version(1, 3, 2) || version.Major != 1)
            throw new InvalidOperationException("The configured age version is unsupported; version 1.3.2 or later in the 1.x series is required.");
    }

    private static async Task DrainBoundedAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var buffer = new char[1024];
        var consumed = 0;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) return;
            consumed = Math.Min(4096, consumed + read);
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int maximum, CancellationToken cancellationToken)
    {
        var result = new StringBuilder(maximum);
        var buffer = new char[128];
        var exceeded = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            var retain = Math.Min(read, maximum - result.Length);
            if (retain > 0) result.Append(buffer, 0, retain);
            if (retain < read) exceeded = true;
        }
        return exceeded ? string.Empty : result.ToString();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }
}
