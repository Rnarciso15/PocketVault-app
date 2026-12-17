// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows.Input;
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;

namespace PocketVault.App.Presentation;

/// <summary>
/// Aviso de renovação da ligação à conta (token de dispositivo, 30 dias; ADR-0062, adenda de 2026-11-18). Aparece alguns dias
/// antes de expirar (<see cref="DesktopActivationService.RenewalWarningWindow"/>) e mantém-se, com outro texto, depois de expirar.
/// Nunca bloqueia nada: o cofre abre e funciona offline; só uma recusa explícita do servidor volta a pedir ativação.
/// «Renovar agora» reutiliza o fluxo «Ligar conta» (autorização no browser): email, password e MFA nunca passam por aqui.
/// </summary>
public sealed class ConnectionRenewalViewModel : ObservableViewModel
{
    private readonly DesktopActivationService _activation;
    private readonly Func<bool> _isNetworkAvailable;
    private readonly string _deviceName;
    private CancellationTokenSource? _attempt;
    private DesktopConnectionRenewal _status = new(DesktopConnectionRenewalKind.None, null, 0);
    private string? _detail;
    private bool _isBusy;

    public ConnectionRenewalViewModel(DesktopActivationService activation, Func<bool>? isNetworkAvailable = null, string? deviceName = null)
    {
        _activation = activation ?? throw new ArgumentNullException(nameof(activation));
        _isNetworkAvailable = isNetworkAvailable ?? System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable;
        var name = string.IsNullOrWhiteSpace(deviceName) ? Environment.MachineName : deviceName.Trim();
        _deviceName = new string(name.Where(character => !char.IsControl(character)).Take(100).ToArray());
        if (_deviceName.Length == 0) _deviceName = "PocketVault Desktop";
        RenewCommand = new AsyncRelayCommand((_, token) => RenewAsync(token), _ => CanRenew);
        CancelCommand = new RelayCommand(_ => _attempt?.Cancel(), _ => IsBusy);
    }

    public AsyncRelayCommand RenewCommand { get; }
    public ICommand CancelCommand { get; }

    /// <summary>A renovação foi feita com outra conta: a ativação foi retirada e a aplicação tem de pedir ativação outra vez.</summary>
    public event EventHandler? ActivationLost;

    public bool IsVisible => _status.Kind != DesktopConnectionRenewalKind.None;
    public bool IsExpired => _status.Kind == DesktopConnectionRenewalKind.Expired;
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) NotifyAll(); } }
    public bool CanRenew => IsVisible && !IsBusy;
    public string ActionLabel => IsBusy ? "A aguardar o browser…" : "Renovar agora";

    public string Title => _status.Kind switch
    {
        DesktopConnectionRenewalKind.ExpiringSoon => _status.DaysLeft <= 1
            ? "A ligação à tua conta expira nas próximas 24 horas."
            : $"A ligação à tua conta expira dentro de {_status.DaysLeft} dias.",
        DesktopConnectionRenewalKind.Expired => "A ligação à tua conta expirou.",
        _ => "",
    };

    public string Message => _detail ?? _status.Kind switch
    {
        DesktopConnectionRenewalKind.ExpiringSoon =>
            "O PocketVault continua a funcionar, mesmo sem Internet. Renova a ligação quando puderes: abrimos o browser e confirmas lá, com o email, a palavra-passe e o código MFA.",
        DesktopConnectionRenewalKind.Expired =>
            "Continuas a abrir e a usar o cofre, mesmo sem Internet. Renova a ligação quando puderes: abrimos o browser e confirmas lá, com o email, a palavra-passe e o código MFA.",
        _ => "",
    };

    /// <summary>Lê o estado local (sem rede). Chamar ao arrancar, ao desbloquear e depois de cada revalidação.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy) return;
        DesktopConnectionRenewal status;
        try { status = await _activation.GetRenewalStatusAsync(cancellationToken).ConfigureAwait(true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Sem prova legível não há o que avisar; o ecrã de ativação trata desse caso.
            status = new(DesktopConnectionRenewalKind.None, null, 0);
        }
        Apply(status, detail: null);
    }

    private async Task RenewAsync(CancellationToken cancellationToken)
    {
        if (!CanRenew) return;
        if (!_isNetworkAvailable())
        {
            Apply(_status, "Sem Internet neste momento. Não faz mal: o PocketVault continua a funcionar. Tenta renovar quando estiveres ligado.");
            return;
        }

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _attempt = attempt;
        _detail = null;
        IsBusy = true;
        DesktopRenewalAttempt result;
        try { result = await _activation.RenewAsync(_deviceName, attempt.Token).ConfigureAwait(true); }
        catch (OperationCanceledException)
        {
            IsBusy = false;
            Apply(_status, "Renovação cancelada. Quando quiseres, tenta outra vez.");
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            IsBusy = false;
            Apply(_status, "Não foi possível guardar a renovação neste computador. Tenta outra vez.");
            return;
        }
        finally { _attempt = null; }

        IsBusy = false;
        switch (result)
        {
            case DesktopRenewalAttempt.Renewed: await RefreshAsync(cancellationToken).ConfigureAwait(true); break;
            case DesktopRenewalAttempt.NoNetwork:
                Apply(_status, "Não foi possível falar com o servidor. O PocketVault continua a funcionar; tenta outra vez mais tarde."); break;
            case DesktopRenewalAttempt.Cancelled:
                Apply(_status, "Recusaste a ligação no browser. Quando quiseres, tenta outra vez."); break;
            case DesktopRenewalAttempt.ServerNotConfigured:
                Apply(_status, "O endereço do servidor não está configurado. Confirma-o nas definições e tenta outra vez."); break;
            case DesktopRenewalAttempt.DifferentAccount:
                Apply(new(DesktopConnectionRenewalKind.None, null, 0), null);
                ActivationLost?.Invoke(this, EventArgs.Empty);
                break;
            default: Apply(_status, "A conta não ficou ligada. Tenta outra vez."); break;
        }
    }

    private void Apply(DesktopConnectionRenewal status, string? detail)
    {
        _status = status;
        _detail = detail;
        NotifyAll();
    }

    private void NotifyAll()
    {
        Changed(nameof(IsVisible)); Changed(nameof(IsExpired)); Changed(nameof(CanRenew)); Changed(nameof(ActionLabel));
        Changed(nameof(Title)); Changed(nameof(Message));
        RenewCommand.NotifyCanExecuteChanged();
        ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
    }
}
