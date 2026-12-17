// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using QRCoder;

namespace PocketVault.Web.Infrastructure.Auth;

/// <summary>
/// Turns the enrolment URI into a module matrix. The library only ever runs here, on the server; the
/// browser receives rows of 0 and 1 and draws them. It sees the TOTP secret, which ADR-0033 records.
/// </summary>
public sealed class QrCoderTotpQrRenderer : ITotpQrRenderer
{
    public string[] Rows(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var rows = new string[data.ModuleMatrix.Count];
        for (var row = 0; row < rows.Length; row++)
        {
            var modules = data.ModuleMatrix[row];
            var line = new char[modules.Count];
            for (var column = 0; column < line.Length; column++) line[column] = modules[column] ? '1' : '0';
            rows[row] = new string(line);
        }
        return rows;
    }
}
