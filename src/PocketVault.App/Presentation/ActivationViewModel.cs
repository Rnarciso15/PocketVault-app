// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows.Input;
using PocketVault.Application.Accounts;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>Em que ponto está o ecrã de ativação.</summary>
public enum ActivationViewState
{
    /// <summary>A ler a prova local; nada para o utilizador fazer.</summary>
    Checking,
    /// <summary>Falta ativar: espera o clique em «Iniciar sessão ou criar conta».</summary>
    Required,
    /// <summary>O browser está aberto: o utilizador entra com email, password e código MFA na conta Web.</summary>
    WaitingForBrowser,
    /// <summary>Sem Internet: a primeira ativação não avança até haver ligação.</summary>
    NoNetwork,
    /// <summary>Erro que não é de rede (servidor mal configurado, ativação recusada).</summary>
    Failed,
    Activated,
}

/// <summary>Porque é que o ecrã de ativação aparece; decide as mensagens (nunca o que é pedido ao utilizador).</summary>
public enum ActivationReason
{
    /// <summary>Primeira ativação (ou arranque sem ativação).</summary>
    First,
    /// <summary>A prova local desapareceu ou ficou ilegível a meio da sessão e não foi possível readotá-la.</summary>
    Lost,
    /// <summary>O servidor recusou esta instalação (ligação revogada) ou a conta é outra.</summary>
    Revoked,
}

/// <summary>
/// Ecrã de ativação mostrado antes de abrir o cofre (ADR-0062, adenda de 2026-11-17). Não pede nem vê a password da
/// conta nem o código MFA — esses passos acontecem no browser —, não toca no cofre e não envia nada dele.
/// </summary>
public sealed class ActivationViewModel : ObservableViewModel
{
    private readonly DesktopActivationService _activation;
    private readonly Func<bool> _isNetworkAvailable;
    private readonly string _deviceName;
    private readonly ActivationReason _reason;
    private CancellationTokenSource? _attempt;
    private ActivationViewState _state = ActivationViewState.Checking;
    private string? _detail;

    public ActivationViewModel(DesktopActivationService activation,
        Func<bool>? isNetworkAvailable = null, string? deviceName = null, ActivationReason reason = ActivationReason.First)
    {
        _reason = reason;
        _activation = activation ?? throw new ArgumentNullException(nameof(activation));
        _isNetworkAvailable = isNetworkAvailable ?? System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable;
        var name = string.IsNullOrWhiteSpace(deviceName) ? Environment.MachineName : deviceName.Trim();
        _deviceName = new string(name.Where(character => !char.IsControl(character)).Take(100).ToArray());
        if (_deviceName.Length == 0) _deviceName = "PocketVault Desktop";
        ActivateCommand = new AsyncRelayCommand((_, token) => ActivateAsync(token), _ => CanActivate);
        CancelCommand = new RelayCommand(_ => _attempt?.Cancel(), _ => IsWaiting);
        ExitCommand = new RelayCommand(_ => ExitRequested?.Invoke(this, EventArgs.Empty));
    }

    public ICommand ExitCommand { get; }
    public ICommand CancelCommand { get; }
    public AsyncRelayCommand ActivateCommand { get; }

    /// <summary>A janela fecha com sucesso: a aplicação pode abrir o cofre.</summary>
    public event EventHandler? Activated;
    /// <summary>O utilizador desistiu: sem ativação a aplicação não avança.</summary>
    public event EventHandler? ExitRequested;

    public ActivationViewState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value)) return;
            Changed(nameof(Title)); Changed(nameof(Message)); Changed(nameof(IsWaiting)); Changed(nameof(IsChecking));
            Changed(nameof(CanActivate)); Changed(nameof(ShowActivate)); Changed(nameof(ActivateLabel)); Changed(nameof(IsProblem));
            ActivateCommand.NotifyCanExecuteChanged();
            ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
        }
    }

    public bool IsWaiting => State == ActivationViewState.WaitingForBrowser;
    public bool IsChecking => State == ActivationViewState.Checking;
    public bool IsProblem => State is ActivationViewState.NoNetwork or ActivationViewState.Failed;
    public bool CanActivate => State is ActivationViewState.Required or ActivationViewState.NoNetwork or ActivationViewState.Failed;
    public bool ShowActivate => CanActivate;
    public string ActivateLabel => State is ActivationViewState.NoNetwork or ActivationViewState.Failed ? Loc.Get("Backups_TentarOutraVez") : Loc.Get("Activation_IniciarSessaoOuCriarConta");

    public string Title => State switch
    {
        ActivationViewState.Checking => Loc.Get("Activation_AVerificarAAtivacao"),
        ActivationViewState.WaitingForBrowser => Loc.Get("Activation_AAguardarAutenticacao"),
        ActivationViewState.NoNetwork => Loc.Get("Activation_SemLigacaoAInternet"),
        ActivationViewState.Failed => Loc.Get("Activation_NaoFoiPossivelAtivar"),
        ActivationViewState.Activated => Loc.Get("Activation_Ativado"),
        _ when _reason == ActivationReason.Lost => Loc.Get("Activation_FaltaAAtivacaoDesteComputador"),
        _ when _reason == ActivationReason.Revoked => Loc.Get("Activation_AtivaOPocketVaultOutraVez"),
        _ => Loc.Get("Activation_BemVindoAoPocketVault"),
    };

    /// <summary>O que aconteceu e o que não aconteceu: o cofre nunca é apagado; o que estava por guardar perde-se ao bloquear.</summary>
    private static string VaultKeptNotice => Loc.Get("Activation_OTeuCofreNaoFoi");
    public string Message => _detail ?? State switch
    {
        ActivationViewState.Checking => Loc.Get("Activation_SoDemoraUmInstante"),
        ActivationViewState.WaitingForBrowser =>
            Loc.Get("Activation_ConcluiAAutenticacaoNoNavegador"),
        ActivationViewState.NoNetwork when _reason != ActivationReason.First =>
            Loc.Get("Activation_SemLigacaoAInternetPara"),
        ActivationViewState.NoNetwork =>
            Loc.Get("Activation_APrimeiraAtivacaoPrecisaDe"),
        ActivationViewState.Failed => Loc.Get("Activation_NaoFoiPossivelConcluirA"),
        ActivationViewState.Activated => Loc.Get("Activation_PodesAbrirOTeuCofre"),
        _ when _reason == ActivationReason.Lost =>
            Loc.Get("Activation_AProvaDeAtivacaoDeste")
            + VaultKeptNotice + Loc.Get("Activation_AtivaOutraVezComA"),
        _ when _reason == ActivationReason.Revoked =>
            Loc.Get("Activation_OServidorRecusouEstaInstalacao")
            + VaultKeptNotice + Loc.Get("Activation_AtivaOutraVezComA"),
        _ => Loc.Get("Activation_IniciaSessaoOuCriaUma"),
    };

    /// <summary>Lê a prova local; se já está ativado, termina de imediato (sem rede quando a prova existe).</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (await _activation.IsActivatedAsync(cancellationToken).ConfigureAwait(true)) { Finish(); return; }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Sem prova legível vale como «não ativado»; o ecrã explica o que fazer.
        }
        _detail = null;
        State = ActivationViewState.Required;
        Changed(nameof(Message));
    }

    private async Task ActivateAsync(CancellationToken cancellationToken)
    {
        if (!CanActivate) return;
        if (!_isNetworkAvailable())
        {
            Show(ActivationViewState.NoNetwork, null);
            return;
        }

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _attempt = attempt;
        Show(ActivationViewState.WaitingForBrowser, null);
        DesktopActivationAttempt result;
        try { result = await _activation.ActivateAsync(_deviceName, attempt.Token).ConfigureAwait(true); }
        catch (OperationCanceledException)
        {
            Show(ActivationViewState.Required, Loc.Get("Activation_AtivacaoCanceladaQuandoQuiseresTenta"));
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Show(ActivationViewState.Failed, Loc.Get("Activation_NaoFoiPossivelGuardarA"));
            return;
        }
        finally { _attempt = null; }

        switch (result)
        {
            case DesktopActivationAttempt.Activated: Finish(); break;
            case DesktopActivationAttempt.NoNetwork: Show(_isNetworkAvailable() ? ActivationViewState.Failed : ActivationViewState.NoNetwork, null); break;
            case DesktopActivationAttempt.Cancelled:
                Show(ActivationViewState.Required, Loc.Get("Activation_RecusasteALigacaoNoBrowser"));
                break;
            case DesktopActivationAttempt.ServerNotConfigured: Show(ActivationViewState.Failed, null); break;
            default: Show(ActivationViewState.Failed, Loc.Get("Activation_AContaNaoFicouLigada")); break;
        }
    }

    private void Show(ActivationViewState state, string? detail)
    {
        _detail = detail;
        State = state;
        Changed(nameof(Message));
    }

    private void Finish()
    {
        _detail = null;
        State = ActivationViewState.Activated;
        Activated?.Invoke(this, EventArgs.Empty);
    }
}
