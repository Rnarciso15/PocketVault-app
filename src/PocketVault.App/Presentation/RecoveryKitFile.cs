// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.IO;
using System.Text;
using PocketVault.Core.Persistence;
using PocketVault.App.Localization;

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
        text.AppendLine(Loc.Get("RecoveryKitFile_PocketVaultKitDeRecuperacaoDo"));
        text.AppendLine(Loc.Get("RecoveryKitFile_CriadoEm0YyyyMM", createdUtc));
        text.AppendLine();
        text.AppendLine(Loc.Get("RecoveryKitFile_CodigoDeRecuperacao"));
        text.AppendLine(recoveryCode);
        text.AppendLine();
        text.AppendLine(Loc.Get("RecoveryKitFile_ParaQueServeSeTe"));
        text.AppendLine();
        text.AppendLine(Loc.Get("RecoveryKitFile_GuardaOAssim"));
        text.AppendLine(Loc.Get("RecoveryKitFile_GuardaOForaDesteComputador"));
        text.AppendLine(Loc.Get("RecoveryKitFile_NuncaDentroDoCofreQue"));
        text.AppendLine();
        text.AppendLine(Loc.Get("RecoveryKitFile_Atencao"));
        text.AppendLine(Loc.Get("RecoveryKitFile_QuemTiverEsteCodigoE"));
        text.AppendLine(Loc.Get("RecoveryKitFile_OPocketVaultNuncaTePede"));
        text.AppendLine(Loc.Get("RecoveryKitFile_OCodigoNaoSubstituiUma"));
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
            Title = Loc.Get("FirstSteps_GuardarOKitDeRecuperacao"),
            FileName = RecoveryKitDocument.DefaultFileName,
            Filter = Loc.Get("RecoveryKitFile_TextoTxtTxt"),
            DefaultExt = ".txt",
            AddExtension = true,
            OverwritePrompt = true
        };
        NativeDialogLanguage.Apply();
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
                    Loc.Get("RecoveryKitFile_EscolheUmLocalNoutraUnidade"));
#endif
            if (IsInsideApplicationData(full))
                return new RecoveryKitFileResult(RecoveryKitFileOutcome.Failed, null,
                    Loc.Get("RecoveryKitFile_EscolheUmLocalForaDa"));
            File.WriteAllText(full, document, new UTF8Encoding(false));
            // Lê de volta: confirma que os bytes chegaram ao suporte. Não prova que o local é seguro nem que continuará acessível.
            if (File.ReadAllText(full, Encoding.UTF8) != document)
                return new RecoveryKitFileResult(RecoveryKitFileOutcome.Failed, null,
                    Loc.Get("RecoveryKitFile_OFicheiroFoiEscritoMas"));
            return new RecoveryKitFileResult(RecoveryKitFileOutcome.Saved, full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new RecoveryKitFileResult(RecoveryKitFileOutcome.Failed, null,
                Loc.Get("RecoveryKitFile_NaoFoiPossivelGravarO"));
        }
    }

    internal static bool IsInsideApplicationData(string fullPath)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppDataVaultPaths.Root)) + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
