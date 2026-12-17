// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using PocketVault.Application.Recovery;
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Export;

/// <summary>Formato do CSV exportado; os três têm importador no PocketVault (ida e volta).</summary>
public enum ExportFormat { Google, Bitwarden, KeePassXc }

/// <summary>Exporta as palavras-passe para outro gestor, num ficheiro CSV que o destino do utilizador escolhe.</summary>
public interface IPasswordExportService
{
    /// <summary>Verdadeiro se a password dada é a principal do cofre desbloqueado. Não altera nada.</summary>
    Task<bool> VerifyPasswordAsync(IVaultSession session, string password, CancellationToken cancellationToken = default);

    /// <summary>Escreve o CSV em <paramref name="destination"/> e devolve quantas entradas saíram.</summary>
    Task<int> ExportAsync(IVaultSession session, Stream destination, CancellationToken cancellationToken = default);

    /// <summary>Como acima, no formato escolhido. Por omissão só o formato Google existe (implementações antigas).</summary>
    Task<int> ExportAsync(IVaultSession session, Stream destination, ExportFormat format, CancellationToken cancellationToken = default) =>
        format == ExportFormat.Google ? ExportAsync(session, destination, cancellationToken) : throw new NotSupportedException();
}

/// <summary>
/// Formato: <c>name,url,username,password,note</c>, o mesmo que o Google Password Manager exporta e que a generalidade dos
/// gestores importa (o PocketVault também). O ficheiro NÃO é cifrado: quem o abre lê todas as palavras-passe. O serviço não
/// guarda o caminho, não regista conteúdo e não mantém cópia; o texto só existe no <see cref="Stream"/> recebido.
/// </summary>
public sealed class PasswordExportService : IPasswordExportService
{
    public const string Header = "name,url,username,password,note";

    private readonly SessionVaultService _entries;
    private readonly RecoveryKitService _verifier;

    public PasswordExportService(SessionVaultService entries, RecoveryKitService verifier)
    {
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
    }

    public async Task<bool> VerifyPasswordAsync(IVaultSession session, string password, CancellationToken cancellationToken = default)
    {
        var bytes = Encoding.UTF8.GetBytes(password ?? "");
        try { return await _verifier.VerifyCurrentPasswordAsync(session, bytes, cancellationToken).ConfigureAwait(false); }
        finally { Array.Clear(bytes); }
    }

    public const string BitwardenHeader = "folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp";
    public const string KeePassHeader = "Group,Title,Username,Password,URL,Notes,TOTP";

    public Task<int> ExportAsync(IVaultSession session, Stream destination, CancellationToken cancellationToken = default) =>
        ExportAsync(session, destination, ExportFormat.Google, cancellationToken);

    public async Task<int> ExportAsync(IVaultSession session, Stream destination, ExportFormat format, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var entries = await _entries.ReadEntriesAsync(session, cancellationToken).ConfigureAwait(false);
        await using var writer = new StreamWriter(destination, new UTF8Encoding(false), 16 * 1024, leaveOpen: true) { NewLine = "\r\n" };
        await writer.WriteLineAsync(format switch { ExportFormat.Bitwarden => BitwardenHeader, ExportFormat.KeePassXc => KeePassHeader, _ => Header }).ConfigureAwait(false);
        foreach (var entry in entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(Row(entry, format)).ConfigureAwait(false);
        }
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        return entries.Count;
    }

    // Sem proteção contra «injeção de fórmulas»: prefixar uma password que comece por «=» ou «@» alteraria-a e a importação
    // noutro gestor ficaria com uma password errada. O aviso do ecrã diz que o ficheiro não deve ser aberto numa folha de cálculo.
    private static string Row(LoginEntry entry, ExportFormat format) => format switch
    {
        ExportFormat.Bitwarden => string.Join(',', Quote(entry.Category), entry.IsFavorite ? "1" : "0", "login", Quote(entry.Name), Quote(entry.Notes), "", "0",
            Quote(entry.Url), Quote(entry.Username), Quote(entry.Password), ""),
        ExportFormat.KeePassXc => string.Join(',', Quote(entry.Category), Quote(entry.Name), Quote(entry.Username), Quote(entry.Password), Quote(entry.Url), Quote(entry.Notes), ""),
        _ => string.Join(',', Quote(entry.Name), Quote(entry.Url), Quote(entry.Username), Quote(entry.Password), Quote(entry.Notes))
    };

    /// <summary>RFC 4180: aspas quando há vírgula, aspas, quebra de linha ou espaços nas pontas; as aspas duplicam-se.</summary>
    public static string Quote(string? value)
    {
        value ??= "";
        var needs = value.Length > 0 && (value.AsSpan().IndexOfAny(",\"\r\n") >= 0 || char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]));
        return needs ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
