// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Cryptography;

/// <summary>Tamanhos do AES-256-GCM que o formato do cofre fixa, visíveis a quem valida chaves sem depender do adaptador.</summary>
public static class CryptoSizes
{
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;
}
