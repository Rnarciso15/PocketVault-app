// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PocketVault.E2EFixtures.Generation;
using PocketVault.E2EFixtures.Signing;
using PocketVault.E2EFixtures.Verification;

namespace PocketVault.E2EFixture;

internal static class FixtureCommands
{
    internal static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (args.Length == 0) return Usage(error);
            return args[0] switch
            {
                "keygen" => await KeygenAsync(args[1..], output, cancellationToken).ConfigureAwait(false),
                "generate" => await GenerateAsync(args[1..], input, output, cancellationToken).ConfigureAwait(false),
                "verify" => await VerifyAsync(args[1..], output, cancellationToken).ConfigureAwait(false),
                _ => Usage(error)
            };
        }
        catch (OperationCanceledException) { error.WriteLine("Operação cancelada."); return 1; }
        catch (Exception) { error.WriteLine("Falha segura na operação do fixture E2E."); return 1; }
    }

    private static Task<int> KeygenAsync(string[] args, TextWriter output, CancellationToken cancellationToken)
    {
        var options = ParseOptions(args, "--public-certificate");
        var certificatePath = ValidatePublicCertificatePath(options["--public-certificate"]);
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException();

        var keyName = E2EFixtureCmsSigner.DedicatedCngKeyNamePrefix + Guid.NewGuid().ToString("N");
        var parameters = new CngKeyCreationParameters
        {
            Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
            KeyUsage = CngKeyUsages.Signing,
            ExportPolicy = CngExportPolicies.None,
            KeyCreationOptions = CngKeyCreationOptions.None
        };
        parameters.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(3072), CngPropertyOptions.Persist));
        using var cngKey = CngKey.Create(CngAlgorithm.Rsa, keyName, parameters);
        X509Certificate2? installed = null;
        X509Store? store = null;
        try
        {
            using var rsa = new RSACng(cngKey);
            var request = new CertificateRequest("CN=PocketVault E2E synthetic fixture signer", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
            using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddYears(2));
            store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            installed = new X509Certificate2(generated);
            store.Add(installed);
            cancellationToken.ThrowIfCancellationRequested();
            using var outputStream = new FileStream(certificatePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
            var publicDer = generated.Export(X509ContentType.Cert);
            outputStream.Write(publicDer);
            outputStream.Flush(flushToDisk: true);
            output.WriteLine(E2EFixtureCmsSigner.GetCertificateSha256(generated));
            return Task.FromResult(0);
        }
        catch
        {
            if (installed is not null)
            {
                try { store?.Remove(installed); }
                catch (CryptographicException) { }
            }
            try { cngKey.Delete(); }
            catch (CryptographicException) { }
            try { if (File.Exists(certificatePath)) File.Delete(certificatePath); }
            catch (IOException) { }
            throw;
        }
        finally { installed?.Dispose(); store?.Dispose(); }
    }

    private static async Task<int> GenerateAsync(string[] args, TextReader input, TextWriter output, CancellationToken cancellationToken)
    {
        var options = ParseOptions(args, "--output", "--signer-certificate-sha256");
        var outputDirectory = Path.GetFullPath(options["--output"]);
        var pin = RequirePin(options["--signer-certificate-sha256"]);
        using var certificate = FindCertificateBySha256(pin);
        var result = await E2EFixturePackageGenerator.GenerateAsync(outputDirectory, certificate,
            token => ReadMasterPasswordAsync(input, token), cancellationToken).ConfigureAwait(false);
        output.WriteLine($"fixtureId={result.FixtureId:D}");
        output.WriteLine($"vaultId={result.VaultId:D}");
        output.WriteLine($"package={result.PackageDirectory}");
        output.WriteLine($"certificateSha256={E2EFixtureCmsSigner.GetCertificateSha256(certificate)}");
        return 0;
    }

    private static async Task<int> VerifyAsync(string[] args, TextWriter output, CancellationToken cancellationToken)
    {
        var options = ParseOptions(args, "--backup", "--manifest", "--signature", "--public-certificate", "--expected-fixture-id",
            "--expected-vault-id", "--expected-certificate-sha256");
        var request = new E2EFixtureVerificationRequest(options["--manifest"], options["--signature"], options["--public-certificate"],
            options["--backup"], ParseGuid(options["--expected-fixture-id"]), ParseGuid(options["--expected-vault-id"]),
            RequirePin(options["--expected-certificate-sha256"]));
        await using var verified = await E2EFixturePackageVerifier.VerifyAsync(request, cancellationToken).ConfigureAwait(false);
        output.WriteLine($"verified fixtureId={verified.FixtureId:D} vaultId={verified.VaultId:D} entries={verified.EntryCount} notes={verified.NoteCount}");
        return 0;
    }

    private static async ValueTask<byte[]> ReadMasterPasswordAsync(TextReader input, CancellationToken cancellationToken)
    {
        if (ReferenceEquals(input, Console.In))
        {
            Console.Error.Write("Master Password do fixture: ");
            var chars = new char[1024];
            var length = 0;
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var key = Console.ReadKey(intercept: true);
                    if (key.Key == ConsoleKey.Enter) break;
                    if (key.Key == ConsoleKey.Backspace) { if (length > 0) chars[--length] = '\0'; continue; }
                    if (!char.IsControl(key.KeyChar))
                    {
                        if (length == chars.Length) throw new InvalidOperationException();
                        chars[length++] = key.KeyChar;
                    }
                }
                var byteCount = System.Text.Encoding.UTF8.GetByteCount(chars.AsSpan(0, length));
                var password = new byte[byteCount];
                _ = System.Text.Encoding.UTF8.GetBytes(chars.AsSpan(0, length), password);
                return password;
            }
            finally { Array.Clear(chars); }
        }

        var line = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        if (line is null) throw new InvalidOperationException();
        try { return System.Text.Encoding.UTF8.GetBytes(line); }
        finally { line = string.Empty; }
    }

    private static X509Certificate2 FindCertificateBySha256(string pin)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        var matches = store.Certificates.Cast<X509Certificate2>()
            .Where(certificate => string.Equals(E2EFixtureCmsSigner.GetCertificateSha256(certificate), pin, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (matches.Length != 1 || !E2EFixtureCmsSigner.IsDedicatedNonExportableSigner(matches[0])) throw new InvalidOperationException();
        var match = matches[0];
        return match;
    }

    private static string ValidatePublicCertificatePath(string path)
    {
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full);
        if (parent is null || !Directory.Exists(parent) || File.Exists(full) || Directory.Exists(full)) throw new InvalidOperationException();
        for (var current = new DirectoryInfo(parent); current is not null; current = current.Parent)
        {
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException();
            if (File.Exists(Path.Combine(current.FullName, ".git")) || Directory.Exists(Path.Combine(current.FullName, ".git")))
                throw new InvalidOperationException();
        }
        return full;
    }

    private static Dictionary<string, string> ParseOptions(string[] args, params string[] expected)
    {
        if (args.Length != expected.Length * 2) throw new InvalidOperationException();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index += 2)
            if (!expected.Contains(args[index], StringComparer.Ordinal) || string.IsNullOrWhiteSpace(args[index + 1]) || !values.TryAdd(args[index], args[index + 1]))
                throw new InvalidOperationException();
        if (values.Count != expected.Length || expected.Any(option => !values.ContainsKey(option))) throw new InvalidOperationException();
        return values;
    }

    private static Guid ParseGuid(string value) => Guid.TryParseExact(value, "D", out var parsed) && parsed != Guid.Empty ? parsed : throw new InvalidOperationException();

    private static string RequirePin(string value) => value.Length == 64 && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')
        ? value.ToLowerInvariant() : throw new InvalidOperationException();

    private static int Usage(TextWriter error)
    {
        error.WriteLine("Uso: PocketVault.E2EFixture keygen --public-certificate <path> | generate --output <directory> --signer-certificate-sha256 <pin> | verify --backup <path> --manifest <path> --signature <path> --public-certificate <path> --expected-fixture-id <guid> --expected-vault-id <guid> --expected-certificate-sha256 <pin>");
        return 2;
    }
}
