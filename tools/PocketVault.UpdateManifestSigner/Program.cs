// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.UpdateManifestSigner;

if (args.Length == 0)
{
    PrintUsage();
    return 2;
}

try
{
    switch (args[0])
    {
        case "check-key" when args.Length == 2:
        {
            var publicKey = Convert.FromBase64String((await File.ReadAllTextAsync(args[1])).Trim());
            UpdateManifestSigning.VerifyPinnedClientKey(publicKey);
            Console.WriteLine("A chave de publicação corresponde à chave fixada no cliente.");
            return 0;
        }
        case "generate" when args.Length == 3:
        {
            EnsureNewFiles(args[1], args[2]);
            var passphrase = ReadPassphrase("Frase secreta da chave: ");
            try
            {
                var confirmation = ReadPassphrase("Repete a frase secreta: ");
                try
                {
                    if (!passphrase.AsSpan().SequenceEqual(confirmation)) throw new ArgumentException("As frases secretas não coincidem.");
                }
                finally { CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(confirmation.AsSpan())); }
                var pair = UpdateManifestSigning.CreateKeyPair(passphrase);
                await File.WriteAllBytesAsync(args[1], pair.EncryptedPrivateKey);
                await File.WriteAllTextAsync(args[2], Convert.ToBase64String(pair.PublicKey) + "\n", new UTF8Encoding(false));
                Console.WriteLine($"Chave P-256 criada e cifrada. KeyId: {pair.KeyId}");
            }
            finally { CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(passphrase.AsSpan())); }
            return 0;
        }
        case "sign" when args.Length == 4:
        {
            EnsureNewFiles(args[3]);
            var passphrase = ReadPassphrase("Frase secreta da chave: ");
            try
            {
                var manifest = await File.ReadAllBytesAsync(args[1]);
                var encryptedKey = await File.ReadAllBytesAsync(args[2]);
                var signature = UpdateManifestSigning.Sign(manifest, encryptedKey, passphrase);
                await File.WriteAllBytesAsync(args[3], signature);
                Console.WriteLine("Manifesto assinado (ECDSA P-256/SHA-256/P1363).");
            }
            finally { CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(passphrase.AsSpan())); }
            return 0;
        }
        case "verify" when args.Length == 7:
        {
            var publicKey = Convert.FromBase64String((await File.ReadAllTextAsync(args[3])).Trim());
            var manifest = await File.ReadAllBytesAsync(args[1]);
            var signature = await File.ReadAllBytesAsync(args[2]);
            UpdateManifestSigning.Verify(manifest, signature, publicKey, args[4], args[5], args[6]);
            Console.WriteLine("Manifesto, assinatura, versão, tamanho e SHA-256 válidos.");
            return 0;
        }
        default:
            PrintUsage();
            return 2;
    }
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException
                           or InvalidDataException or FormatException or ArgumentException)
{
    Console.Error.WriteLine("Operação recusada: os ficheiros ou a assinatura não são válidos.");
    return 1;
}

static char[] ReadPassphrase(string prompt)
{
    Console.Write(prompt);
    var value = new List<char>();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace)
        {
            if (value.Count > 0) value.RemoveAt(value.Count - 1);
            continue;
        }
        if (!char.IsControl(key.KeyChar)) value.Add(key.KeyChar);
    }
    Console.WriteLine();
    var result = value.ToArray();
    value.Clear();
    return result;
}

static void EnsureNewFiles(params string[] paths)
{
    if (paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length
        || paths.Any(path => File.Exists(path) || Directory.Exists(path)))
        throw new IOException("O destino já existe ou os caminhos não são distintos.");
}

static void PrintUsage() => Console.WriteLine("PocketVault.UpdateManifestSigner check-key <public.txt> | generate <private.p8> <public.txt> | sign <manifest.json> <private.p8> <manifest.sig> | verify <manifest.json> <manifest.sig> <public.txt> <version> <setup.exe> <expected-package-url>");
