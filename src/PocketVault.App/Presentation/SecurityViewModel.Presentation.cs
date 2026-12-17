// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;

namespace PocketVault.App.Presentation;

/// <summary>O separador Segurança sem botão «Aplicar»: cada escolha é guardada logo a seguir.</summary>
/// <remarks>
/// Cada mudança corre o caminho do antigo botão (valida, guarda no cofre e só depois configura o bloqueio). Gravações
/// seguidas não correm em paralelo: a última escolha é a que fica. Se falhar, os controlos regressam aos últimos valores
/// guardados. <see cref="ReloadFromVaultAsync"/> escreve nas propriedades de sempre, por isso o desbloqueio nunca regrava.
/// </remarks>
public sealed partial class SecurityViewModel
{
    private readonly IUiDialogService? _dialogs;
    private AutoLockSettings _saved;
    private Task? _applying;
    private CancellationTokenSource? _applyCancellation;
    private bool _applyAgain;

    /// <summary>Bloquear automaticamente, tal como escolhido na página.</summary>
    public int SelectedMinutes
    {
        get => Minutes;
        set { if (value == Minutes) return; Minutes = value; Changed(); QueueApply(); }
    }

    public bool SelectedLockOnMinimize
    {
        get => LockOnMinimize;
        set { if (value == LockOnMinimize) return; LockOnMinimize = value; Changed(); QueueApply(); }
    }

    public int SelectedClipboardSeconds
    {
        get => ClipboardClearAfterSeconds;
        set { if (value == ClipboardClearAfterSeconds) return; ClipboardClearAfterSeconds = value; Changed(); QueueApply(); }
    }

    /// <summary>Termina quando a última gravação pedida terminar. Para os testes e para quem sai da página.</summary>
    public Task WhenSettingsSavedAsync() => _applying ?? Task.CompletedTask;

    /// <summary>Uma falha que não aconteceu no diálogo de inscrição (desativar, por exemplo).</summary>
    public bool ShowTotpMessageOnPage => HasTotpMessage && !IsEnrolling;

    public string TotpStateText => IsTotpEnrolled ? "Ligada" : "Desligada";

    public string TotpDescription => IsTotpEnrolled
        ? "Depois da palavra-passe, é pedido o código da aplicação do telemóvel. Vale enquanto o PocketVault estiver aberto; volta a ser pedido quando a aplicação é reaberta."
        : "Pede um código do telemóvel depois da palavra-passe.";

    private void QueueApply()
    {
        if (_applying is { IsCompleted: false }) { _applyAgain = true; return; }
        StartApplySequence();
    }

    private void StartApplySequence()
    {
        var cancellation = new CancellationTokenSource();
        _applyCancellation = cancellation;
        _applying = ApplyLatestAsync(Volatile.Read(ref _generation), cancellation);
    }

    private async Task ApplyLatestAsync(long generation, CancellationTokenSource cancellation)
    {
        var activeCancellation = cancellation;
        try
        {
            while (true)
            {
                try
                {
                    do
                    {
                        if (!IsSettingsSaveCurrent(generation, activeCancellation.Token)) break;
                        _applyAgain = false;
                        if (!await TryApplyAsync(activeCancellation.Token, generation) && !_applyAgain
                            && IsSettingsSaveCurrent(generation, activeCancellation.Token)) RevertToSaved();
                    }
                    while (_applyAgain && IsSettingsSaveCurrent(generation, activeCancellation.Token));
                }
                catch (OperationCanceledException) when (activeCancellation.IsCancellationRequested) { }

                if (!_applyAgain) break;
                _applyAgain = false;
                generation = Volatile.Read(ref _generation);
                activeCancellation.Dispose();
                activeCancellation = new CancellationTokenSource();
                _applyCancellation = activeCancellation;
            }
        }
        finally
        {
            _applyAgain = false;
            if (ReferenceEquals(_applyCancellation, activeCancellation)) _applyCancellation = null;
            activeCancellation.Dispose();
        }
    }

    private bool IsSettingsSaveCurrent(long generation, CancellationToken cancellationToken) =>
        generation == Volatile.Read(ref _generation) && !cancellationToken.IsCancellationRequested;

    private void CancelPendingSettingsSave()
    {
        _applyAgain = false;
        try { _applyCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void RevertToSaved()
    {
        Minutes = _saved.Minutes;
        LockOnMinimize = _saved.LockOnMinimize;
        ClipboardClearAfterSeconds = _saved.ClipboardSeconds;
        NotifySelections();
    }

    private void NotifySelections()
    {
        Changed(nameof(SelectedMinutes));
        Changed(nameof(SelectedLockOnMinimize));
        Changed(nameof(SelectedClipboardSeconds));
    }

    private Task<bool> ConfirmDisableTotpAsync() => _dialogs is null
        ? Task.FromResult(true)
        : _dialogs.ConfirmAsync(
            "Ao desbloquear, passa a ser pedida só a palavra-passe principal. Podes voltar a ativar quando quiseres, com um código novo.",
            "Desativar a verificação em dois passos?", "Desativar");
}
