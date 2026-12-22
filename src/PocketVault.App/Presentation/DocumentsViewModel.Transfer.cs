// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.App.Localization;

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
            Loc.Get("DocumentsTransfer_GuardarDocumentosAtualizaOFormato"),
            title: Loc.Get("DocumentsTransfer_AtivarDocumentosNesteCofre"), confirmLabel: Loc.Get("DocumentsTransfer_AtivarDocumentos"))) return false;
        cancellationToken.ThrowIfCancellationRequested();

        var password = await _dialogs.RequestMasterPasswordAsync(Loc.Get("DocumentsTransfer_AAtualizacaoDoFormatoPrecisa"));
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(password)) return false;

        try
        {
            await _gateway.ActivateAsync(password, cancellationToken);
            Changed(nameof(IsActivated));
            _status(Loc.Get("DocumentsTransfer_DocumentosAtivadosNesteCofre"));
            return true;
        }
        // O cofre pode ter fechado enquanto o diálogo esperava (o temporizador de bloqueio continua a bater durante o modal).
        // Sem este `catch`, a exceção subia ao `catch { }` do `AsyncRelayCommand` e o utilizador não via nada.
        catch (VaultLockedException)
        {
            await _dialogs.InformAsync(
                Loc.Get("DocumentsTransfer_OCofreFoiBloqueadoDurante"),
                title: Loc.Get("DocumentsTransfer_NaoFoiPossivelAtivarOs"));
            return false;
        }
        catch (VaultAuthenticationException)
        {
            await _dialogs.InformAsync(
                Loc.Get("DocumentsTransfer_APalavraPassePrincipalNao"),
                title: Loc.Get("DocumentsTransfer_NaoFoiPossivelAtivarOs"));
            return false;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await _dialogs.InformAsync(
                Loc.Get("DocumentsTransfer_NaoFoiPossivelAtualizarO"),
                title: Loc.Get("DocumentsTransfer_NaoFoiPossivelAtivarOs"));
            return false;
        }
        // `ApplicationShuttingDownException` fica de fora: um modal a abrir enquanto a aplicação fecha seguraria o encerramento.
    }

    private async Task DeleteAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } item) return;
        await RunAsync(Loc.Get("DocumentsTransfer_Apagar"), async token =>
        {
            var deletion = await _gateway.DeleteAsync(item.Document, token);
            await RefreshAsync(token);
            token.ThrowIfCancellationRequested();
            _status(deletion.NeedsSweep
                ? Loc.Get("DocumentsTransfer_0ApagadoOFicheiroFicou", item.FileName)
                : Loc.Get("DocumentsTransfer_0Apagado", item.FileName));
        }, cancellationToken);
    }

    private static string UnusableReason(DocumentListItem item) => item.Availability switch
    {
        DocumentAvailability.Missing => Loc.Get("DocumentsTransfer_OFicheiroDe0Nao", item.FileName),
        DocumentAvailability.Truncated => Loc.Get("DocumentsTransfer_OFicheiroDe0Esta", item.FileName),
        _ => Loc.Get("DocumentsTransfer_0NaoPodeSerLido", item.FileName)
    };
}
