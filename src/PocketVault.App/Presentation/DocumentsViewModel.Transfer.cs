// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.App.Presentation;

public sealed partial class DocumentsViewModel
{
    /// <summary>A primeira vez que alguém pede documentos o cofre sobe de esquema: alteração única e irreversível na compatibilidade, explicada antes e com a Master Password pedida na altura.</summary>
    /// <summary>
    /// Garante que este cofre tem o esquema dos documentos, perguntando primeiro. Uma falha é dita em diálogo (uma linha na
    /// barra de estado seria indistinguível de «não aconteceu nada»); sucesso, recusa e cancelamento não levam modal.
    /// Nada se repete automaticamente, nem a ativação nem o pedido da password.
    /// </summary>
    private async Task<bool> EnsureActivatedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_gateway.IsActivated) return true;

        if (!await _dialogs.ConfirmAsync(
            "Guardar documentos atualiza o formato deste cofre. Versões antigas do PocketVault poderão deixar de o abrir. É uma alteração única.",
            title: "Ativar documentos neste cofre?", confirmLabel: "Ativar documentos")) return false;
        cancellationToken.ThrowIfCancellationRequested();

        var password = await _dialogs.RequestMasterPasswordAsync("A atualização do formato precisa da palavra-passe principal deste cofre.");
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(password)) return false;

        try
        {
            await _gateway.ActivateAsync(password, cancellationToken);
            Changed(nameof(IsActivated));
            _status("✓ Documentos ativados neste cofre");
            return true;
        }
        // O cofre pode ter fechado enquanto o diálogo esperava (o temporizador de bloqueio continua a bater durante o modal).
        // Sem este `catch`, a exceção subia ao `catch { }` do `AsyncRelayCommand` e o utilizador não via nada.
        catch (VaultLockedException)
        {
            await _dialogs.InformAsync(
                "O cofre foi bloqueado durante a operação. O formato não foi atualizado e o documento não foi guardado.",
                title: "Não foi possível ativar os documentos");
            return false;
        }
        catch (VaultAuthenticationException)
        {
            await _dialogs.InformAsync(
                "A palavra-passe principal não está certa. O cofre não foi alterado e o documento não foi guardado.",
                title: "Não foi possível ativar os documentos");
            return false;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await _dialogs.InformAsync(
                "Não foi possível atualizar o formato deste cofre. O cofre não foi alterado e o documento não foi guardado.",
                title: "Não foi possível ativar os documentos");
            return false;
        }
        // `ApplicationShuttingDownException` fica de fora: um modal a abrir enquanto a aplicação fecha seguraria o encerramento.
    }

    private async Task DeleteAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } item) return;
        await RunAsync("apagar", async token =>
        {
            var deletion = await _gateway.DeleteAsync(item.Document, token);
            await RefreshAsync(token);
            token.ThrowIfCancellationRequested();
            _status(deletion.NeedsSweep
                ? $"✓ «{item.FileName}» apagado. O ficheiro ficou por remover e sai no próximo desbloqueio."
                : $"✓ «{item.FileName}» apagado");
        }, cancellationToken);
    }

    private static string UnusableReason(DocumentListItem item) => item.Availability switch
    {
        DocumentAvailability.Missing => $"O ficheiro de «{item.FileName}» não está neste dispositivo.",
        DocumentAvailability.Truncated => $"O ficheiro de «{item.FileName}» está incompleto.",
        _ => $"«{item.FileName}» não pôde ser lido."
    };
}
