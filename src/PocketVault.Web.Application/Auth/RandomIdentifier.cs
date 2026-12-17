// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Web.Application.Auth;

/// <summary>
/// Fonte única de identificadores opacos (16 bytes de <see cref="RandomNumberGenerator"/>, sem bits de versão). Os identificadores
/// reais e os da resposta simulada do registo têm de sair daqui para não se distinguirem pelo formato.
/// </summary>
public static class RandomIdentifier
{
    public static Guid NewGuid()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        return new Guid(bytes);
    }
}
