// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Text;
using System.Windows.Input;
using PocketVault.App.Presentation;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Core.Lifecycle;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;
using PocketVault.App.Localization;
namespace PocketVault.App;

public sealed partial class ShellViewModel
{
    private IVaultSession? _pendingSession;

    private bool _isAwaitingSecondFactor;

    public bool IsAwaitingSecondFactor { get => _isAwaitingSecondFactor; private set { _isAwaitingSecondFactor = value; Changed(nameof(IsAwaitingSecondFactor)); Changed(nameof(ShowUnlockForm)); SubmitSecondFactorCommand.NotifyCanExecuteChanged(); CancelSecondFactorCommand.NotifyCanExecuteChanged(); } }

    public string SecondFactorCode
    {
        get => _secondFactorCode;
        set
        {
            _secondFactorCode = value ?? "";
            Changed(nameof(SecondFactorCode));
            // Voltar a escrever depois de um código recusado tira o erro: a mensagem falava do
            // código anterior. Limpar as células (o próprio view model o faz) não conta.
            if (_secondFactorCode.Length > 0 && HasSecondFactorError) SecondFactorError = null;
            SubmitSecondFactorCommand?.NotifyCanExecuteChanged();
        }
    }

    public string? SecondFactorError { get => _secondFactorError; private set { _secondFactorError = value; Changed(nameof(SecondFactorError)); Changed(nameof(HasSecondFactorError)); } }

    public bool HasSecondFactorError => !string.IsNullOrEmpty(_secondFactorError);

    public AsyncRelayCommand SubmitSecondFactorCommand { get; }

    private const int SecondFactorDigits = 6;

    public AsyncRelayCommand CancelSecondFactorCommand { get; }

    /// <summary>
    /// Verifica o código e só então revela o cofre.
    /// </summary>
    /// <remarks>
    /// Um código errado não bloqueia a sessão: quem se engana a escrever seis dígitos não
    /// devia ter de repetir a password e esperar pelo Argon2id outra vez. Desistir bloqueia,
    /// porque uma sessão aberta à espera de ninguém é precisamente o que este passo evita.
    /// </remarks>
    private async Task SubmitSecondFactorAsync()
    {
        var session = _pendingSession;
        if (_totp is null || session is null) { await CancelSecondFactorAsync(); return; }
        var generation = _generation;
        var verified = false;
        try
        {
            if (!await _totp.VerifyAsync(session, SecondFactorCode))
            {
                SecondFactorError = Loc.Get("ShellSecondFactor_CodigoErradoOuForaDo");
                SecondFactorCode = "";
                return;
            }
            verified = true;
            if (generation != _generation) { _totp.RevokeVerification(); await CancelSecondFactorAsync(); return; }
            await CompleteUnlockAsync(session, generation);
            if (generation != _generation || !ReferenceEquals(Session, session) || !session.IsUnlocked) return;
            _pendingSession = null;
            IsAwaitingSecondFactor = false;
            SecondFactorError = null;
            SecondFactorCode = "";
        }
        catch (ApplicationShuttingDownException) { }
        catch (OperationCanceledException) when (_operations.IsShuttingDown) { }
        catch (Exception ex) when (ex is VaultLockedException or VaultFormatException or InvalidOperationException or IOException)
        {
            await CancelSecondFactorAsync();
            if (verified)
            {
                string message = Loc.Get("ShellSecondFactor_OCodigoFoiConfirmadoMas");
                Status = message;
                UnlockError = message;
            }
            else
            {
                string message = Loc.Get("ShellSecondFactor_NaoFoiPossivelVerificarO");
                Status = message;
                UnlockError = message;
            }
        }
    }

    private async Task CancelSecondFactorAsync()
    {
        // LockAsync clears the pending session synchronously before it awaits teardown. If
        // shutdown/manual lock already did that, a late VerifyAsync continuation must not
        // queue a second lock behind disposal of the session manager.
        if (_pendingSession is null && !IsAwaitingSecondFactor)
        {
            _totp?.RevokeVerification();
            return;
        }

        await LockAsync();
        _totp?.RevokeVerification();
    }
}
