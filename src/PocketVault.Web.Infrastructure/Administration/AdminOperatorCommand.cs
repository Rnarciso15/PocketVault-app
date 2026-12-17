// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Infrastructure.Administration;
using PocketVault.Web.Infrastructure.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.Infrastructure.Administration;

/// <summary>Ferramenta presencial de operação. Não mapeia HTTP nem executa migrações.</summary>
public static class AdminOperatorCommand
{
    public static readonly string[] Arguments = ["--admin-provision", "--admin-reset-factors", "--admin-revoke-sessions"];
    public static async Task RunAsync(string command, IConfiguration configuration)
    {
        if (!OperatingSystem.IsWindows() || Console.IsInputRedirected || Console.IsOutputRedirected)
            throw new InvalidOperationException("Administrative provisioning requires a private interactive Windows console.");
        var connection = configuration.GetConnectionString("PocketVaultAuthMigration");
        if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("Explicit operator database configuration is required.");
        var provider = new SqlServerConnectionProvider(connection);
        await using var lease = await new SqlServerAuthSchemaReadinessChecker(provider).AcquireServingLeaseAsync(requireLeastPrivilege: false);
        var protector = new DpapiTotpSecretProtector();
        var provisioner = new AdminOperatorProvisioner(provider, protector, TimeProvider.System);
        Console.WriteLine("Operação administrativa local. Não continuar numa sessão gravada ou partilhada.");
        var target = Read(command == "--admin-provision" ? "Login administrativo" : "ID administrativo (GUID)");
        var reason = Read("Motivo (sem segredos)");
        var operatorId = WindowsIdentity.GetCurrent().Name;
        if (Read("Escreve CONFIRMAR para autorizar esta operação") != "CONFIRMAR") throw new ArgumentException("Operation not confirmed.");
        if (command == "--admin-revoke-sessions")
        {
            await new SqlServerAdminIdentityStore(provider, protector, TimeProvider.System).RevokeAllAsync(Guid.Parse(target), operatorId, reason, default);
            Console.WriteLine("Sessões revogadas."); return;
        }
        var permissions = (AdminPermission)0;
        if (command == "--admin-provision")
        {
            foreach (var name in Read("Permissões explícitas separadas por vírgula (nomes AdminPermission)").Split(','))
            {
                var trimmed = name.Trim();
                if (!Enum.GetNames<AdminPermission>().Contains(trimmed, StringComparer.Ordinal)) throw new ArgumentException("Invalid permission.");
                permissions |= Enum.Parse<AdminPermission>(trimmed);
            }
        }
        var password = ReadSecret("Password administrativa (16 a 128 caracteres)");
        if (password != ReadSecret("Confirmar password")) throw new ArgumentException("Passwords do not match.");
        var secret = RandomNumberGenerator.GetBytes(24);
        try
        {
            Console.WriteLine("Regista este segredo no autenticador pessoal (TOTP SHA1, 6 dígitos, 30 segundos). Não guardar no terminal/logs:");
            Console.WriteLine(Base32.Encode(secret));
            var code = ReadSecret("Código TOTP de confirmação");
            Guid id;
            if (command == "--admin-provision") id = await provisioner.CreateAsync(target, password, secret, code, permissions, operatorId, reason, default);
            else
            {
                id = Guid.Parse(target);
                if (!await provisioner.ResetFactorsAsync(id, password, secret, code, operatorId, reason, default)) throw new ArgumentException("Administrator not found.");
            }
            Console.WriteLine($"Operação concluída. ID administrativo: {id:D}. Aguarda um novo código antes de iniciar sessão.");
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }
    private static string Read(string prompt) { Console.Write(prompt + ": "); return Console.ReadLine() ?? throw new ArgumentException("Input required."); }
    private static string ReadSecret(string prompt)
    {
        Console.Write(prompt + ": ");
        var value = new StringBuilder();
        var tooLong = false;
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; }
            else if (!char.IsControl(key.KeyChar))
            { if (value.Length < 128) value.Append(key.KeyChar); else tooLong = true; }
        }
        Console.WriteLine();
        if (tooLong) throw new ArgumentException("Input is too long.");
        return value.ToString();
    }
}
