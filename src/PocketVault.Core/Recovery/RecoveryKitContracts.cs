// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Core.Recovery;

/// <summary>Metadados públicos do kit e o envelope cifrado da VEK. Nunca contém a chave do kit.</summary>
public sealed record RecoveryKitRecord
{
    private byte[] _wrappedVaultKey;

    public RecoveryKitRecord(byte version, Guid vaultId, Guid vaultKeyId, Guid recoveryId,
        ulong generation, byte[] wrappedVaultKey)
    {
        Version = version;
        VaultId = vaultId;
        VaultKeyId = vaultKeyId;
        RecoveryId = recoveryId;
        Generation = generation;
        _wrappedVaultKey = (wrappedVaultKey ?? throw new ArgumentNullException(nameof(wrappedVaultKey))).ToArray();
    }

    public byte Version { get; init; }
    public Guid VaultId { get; init; }
    public Guid VaultKeyId { get; init; }
    public Guid RecoveryId { get; init; }
    public ulong Generation { get; init; }

    public byte[] WrappedVaultKey
    {
        get => _wrappedVaultKey.ToArray();
        init => _wrappedVaultKey = (value ?? throw new ArgumentNullException(nameof(value))).ToArray();
    }
}

/// <summary>Representação textual transitória, distinta dos códigos de recuperação MFA.</summary>
public static class RecoveryKitKeyCodec
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const string Prefix = "PVKR1";
    private const int EncodedLength = 52;
    private const int MaximumInputLength = 256;

    public static string Format(ReadOnlySpan<byte> key)
    {
        if (key.Length != CryptoSizes.KeySize)
            throw new ArgumentException("A chave do kit tem tamanho inválido.", nameof(key));

        Span<char> encoded = stackalloc char[EncodedLength];
        Span<char> display = stackalloc char[Prefix.Length + 1 + EncodedLength + 12];
        try
        {
            uint accumulator = 0;
            var bits = 0;
            var index = 0;
            foreach (var value in key)
            {
                accumulator = (accumulator << 8) | value;
                bits += 8;
                while (bits >= 5)
                {
                    bits -= 5;
                    encoded[index++] = Alphabet[(int)((accumulator >> bits) & 31)];
                }
            }
            if (bits > 0)
                encoded[index++] = Alphabet[(int)((accumulator << (5 - bits)) & 31)];
            if (index != EncodedLength)
                throw new InvalidOperationException("Não foi possível codificar a chave do kit.");

            Prefix.AsSpan().CopyTo(display);
            var outputIndex = Prefix.Length;
            display[outputIndex++] = '-';
            for (var position = 0; position < encoded.Length; position++)
            {
                if (position > 0 && position % 4 == 0) display[outputIndex++] = '-';
                display[outputIndex++] = encoded[position];
            }
            return new string(display);
        }
        finally
        {
            encoded.Clear();
            display.Clear();
        }
    }

    /// <summary>Descodifica exclusivamente o formato PVKR1 e limpa o destino se a validação falhar.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, Span<byte> destination)
    {
        if (destination.Length != CryptoSizes.KeySize)
            throw new ArgumentException("O destino tem tamanho inválido.", nameof(destination));
        CryptographicOperations.ZeroMemory(destination);
        if (text.Length > MaximumInputLength || text.Length < Prefix.Length + 2 ||
            !text[..Prefix.Length].Equals(Prefix.AsSpan(), StringComparison.OrdinalIgnoreCase))
            return false;

        var position = Prefix.Length;
        if (!IsSeparator(text[position])) return false;
        position++;
        var symbols = 0;
        var written = 0;
        var bits = 0;
        uint accumulator = 0;
        var valid = true;
        foreach (var original in text[position..])
        {
            if (IsSeparator(original)) continue;
            var value = ValueOf(original);
            if (value < 0 || symbols >= EncodedLength)
            {
                valid = false;
                break;
            }
            symbols++;
            accumulator = (accumulator << 5) | (uint)value;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                if (written >= destination.Length)
                {
                    valid = false;
                    break;
                }
                destination[written++] = (byte)(accumulator >> bits);
                accumulator &= bits == 0 ? 0u : (1u << bits) - 1u;
            }
        }

        valid &= symbols == EncodedLength && written == CryptoSizes.KeySize && bits == 4 && accumulator == 0;
        if (!valid) CryptographicOperations.ZeroMemory(destination);
        return valid;
    }

    private static bool IsSeparator(char value) => value is '-' or ' ' or '\t' or '\r' or '\n';

    private static int ValueOf(char value)
    {
        if (value is >= 'a' and <= 'z') value = (char)(value - ('a' - 'A'));
        return value <= 0x7f ? Alphabet.IndexOf(value) : -1;
    }
}

public interface IRecoveryKitCryptography
{
    RecoveryKitRecord Wrap(VaultHeader header, Guid recoveryId, ulong generation, ReadOnlySpan<byte> recoveryKey,
        ReadOnlySpan<byte> vaultKey);

    SensitiveBuffer Unwrap(VaultHeader header, RecoveryKitRecord record, ReadOnlySpan<byte> recoveryKey);
}
