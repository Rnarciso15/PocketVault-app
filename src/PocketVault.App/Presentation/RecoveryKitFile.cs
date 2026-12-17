// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.IO;
using System.Text;
using PocketVault.Core.Persistence;

namespace PocketVault.App.Presentation;

public enum RecoveryKitFileOutcome { Saved, Cancelled, Failed }

/// <summary>Resultado de guardar o kit num ficheiro escolhido pela pessoa. <see cref="Path"/> nunca é registado em logs.</summary>
public sealed record RecoveryKitFileResult(RecoveryKitFileOutcome Outcome, string? Path = null, string? Message = null);

/// <summary>
/// Guardar o kit num ficheiro de texto, num local escolhido pela pessoa. É uma ação deliberada e repetível:
/// o PocketVault não decide o destino, não regista o conteúdo nem o caminho e não afirma que o local é seguro.
/// </summary>
public interface IRecoveryKitFileSaver
{
    Task<RecoveryKitFileResult> SaveAsync(string document, CancellationToken cancellationToken = default);
}

/// <summary>O texto do ficheiro do kit: o código, o que é, e o que a pessoa deve (e não deve) fazer com ele.</summary>
public static class RecoveryKitDocument
{
    public const string DefaultFileName = "PocketVault-kit-de-recuperacao.txt";

    public static string Build(string recoveryCode, DateTimeOffset createdUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recoveryCode);
        var text = new StringBuilder();
        text.AppendLine("PocketVault — Kit de recuperação do cofre");
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Criado em {createdUtc:yyyy-MM-dd} (UTC)"));
        text.AppendLine();
        text.AppendLine("Código de recuperação:");
        text.AppendLine(recoveryCode);
        text.AppendLine();
        text.AppendLine("Para que serve: se te esqueceres da palavra-passe principal, este código deixa-te criar uma nova.");
        text.AppendLine();
        text.AppendLine("Guarda-o assim:");
        text.AppendLine("- Guarda-o fora deste computador, por exemplo numa pen USB ou impresso num papel arquivado.");
        text.AppendLine("- Nunca dentro do cofre que ele recupera.");
        text.AppendLine();
        text.AppendLine("Atenção:");
        text.AppendLine("- Quem tiver este código e uma cópia do cofre consegue ler os teus dados. Não o partilhes nem o envies por email ou mensagem.");
        text.AppendLine("- O PocketVault nunca te pede este código por email nem por telefone.");
        text.AppendLine("- O código não substitui uma cópia de segurança do cofre.");
        return text.ToString();
    }
}

/// <summary>Diálogo «Guardar como» do Windows. Recusa a pasta de dados do PocketVault e confirma a gravação a ler o ficheiro de volta.</summary>
public sealed class WpfRecoveryKitFileSaver : IRecoveryKitFileSaver
{
    public Task<RecoveryKitFileResult> SaveAsync(string document, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Guardar o kit de recuperação",
            FileName = RecoveryKitDocument.DefaultFileName,
            Filter = "Texto (*.txt)|*.txt",
            DefaultExt = ".txt",
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog() != true) return Task.FromResult(new RecoveryKitFileResult(RecoveryKitFileOutcome.Cancelled));
        return Task.FromResult(Write(dialog.FileName, document));
    }

    internal static RecoveryKitFileResult Write(string path, string document)
    {
        try
        {
            var full = Path.GetFullPath(path);
#if POCKETVAULT_PORTABLE
            // Canal Portable (ADR-0104): o kit principal não pode ficar na mesma unidade do cofre, senão perder a pen perde tudo.
            if (string.Equals(Path.GetPathRoot(full), Path.GetPathRoot(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase))
                return new RecoveryKitFileResult(RecoveryKitFileOutcome.Failed, null,
                    "Escolhe um local noutra unidade, fora da pen do PocketVault Portable: o kit não deve ficar junto do cofre que recupera.");
#endif
            if (IsInsideApplicationData(full))
                return new RecoveryKitFileResult(RecoveryKitFileOutcome.Failed, null,
                    "Escolhe um local fora da pasta de dados do PocketVault: o kit não deve ficar junto do cofre que recupera.");
            File.WriteAllText(full, document, new UTF8Encoding(false));
            // Lê de volta: confirma que os bytes chegaram ao suporte. Não prova que o local é seguro nem que continuará acessível.
            if (File.ReadAllText(full, Encoding.UTF8) != document)
                return new RecoveryKitFileResult(RecoveryKitFileOutcome.Failed, null,
                    "O ficheiro foi escrito mas o conteúdo lido de volta não coincide. Tenta outro local.");
            return new RecoveryKitFileResult(RecoveryKitFileOutcome.Saved, full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new RecoveryKitFileResult(RecoveryKitFileOutcome.Failed, null,
                "Não foi possível gravar o ficheiro neste local. Escolhe outro (por exemplo, uma pen USB) ou transcreve o código à mão.");
        }
    }

    internal static bool IsInsideApplicationData(string fullPath)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppDataVaultPaths.Root)) + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
