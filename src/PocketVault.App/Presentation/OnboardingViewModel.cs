// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows.Input;
using PocketVault.Application.Onboarding;
using PocketVault.Application.Privacy;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// Modo em que o Desktop está. O cofre local gratuito é o único modo: sem licenças nem planos.
/// </summary>
public enum OnboardingMode { LocalVault }

/// <summary>Que controlo o passo mostra: ação sobre um fluxo existente, os dois tempos, a escolha dos logos ou o resumo.</summary>
public enum OnboardingStepKind { Action, Timings, Logos, Summary }

/// <summary>Um passo do tutorial, já com a nota do modo.</summary>
public sealed record OnboardingStep(string Id, string Title, string Body, string Foot, string Note, OnboardingStepKind Kind);

/// <summary>
/// Tutorial inicial (ADR-0084, T1 a T4): seis passos do guia partilhado com a Web, um ecrã e uma escolha cada, «Saltar»
/// sempre disponível. Mostra-se uma vez após o primeiro desbloqueio e reabre-se em Definições. O estado
/// «concluído/saltado» é local por dispositivo e nunca bloqueia o uso do cofre. Cada escolha só muda a definição
/// correspondente e só quando o utilizador a faz: «Agora não» avança sem alterar nada.
/// </summary>
public sealed class OnboardingViewModel : ObservableViewModel
{
    public static IReadOnlyList<OnboardingStep> DefaultSteps => StepsFor(OnboardingMode.LocalVault);

    /// <summary>Passos do modo. Nenhum afirma ativação online, conta ou sincronização que a aplicação não tenha.</summary>
    public static IReadOnlyList<OnboardingStep> StepsFor(OnboardingMode mode, OnboardingGuide? guide = null)
    {
        guide ??= OnboardingGuide.Default;
        _ = mode;
        const string key = "local";
        return guide.Steps.Select(step => new OnboardingStep(step.Id, step.Title, step.Body, step.Foot,
            step.Notes.GetValueOrDefault(key, ""), KindOf(step.Id))).ToArray();
    }

    private static OnboardingStepKind KindOf(string id) => id switch
    {
        "timings" => OnboardingStepKind.Timings,
        "logos" => OnboardingStepKind.Logos,
        "summary" => OnboardingStepKind.Summary,
        _ => OnboardingStepKind.Action,
    };

    private readonly IOnboardingStateStore _store;
    private readonly ISiteLogosPreferenceStore _logos;
    private readonly Func<CancellationToken, Task<OnboardingMode>>? _modeProvider;
    private OnboardingGuide _guide;
    private readonly bool _followsLanguage;
    private IOnboardingHost? _host;
    private IReadOnlyList<OnboardingStep> _steps;
    private int _index;
    private int _selectedMinutes = 5;
    private int _selectedClipboardSeconds = 30;
    private bool _logosEnabled;
    private string _message = "";

    public OnboardingViewModel(IOnboardingStateStore store, ISiteLogosPreferenceStore logos,
        Func<CancellationToken, Task<OnboardingMode>>? modeProvider = null, OnboardingGuide? guide = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logos = logos ?? throw new ArgumentNullException(nameof(logos));
        _modeProvider = modeProvider;
        _followsLanguage = guide is null;
        _guide = guide ?? OnboardingGuide.Default;
        if (_followsLanguage) PocketVault.App.Localization.Loc.LanguageChanged += OnLanguageChanged;
        _steps = StepsFor(OnboardingMode.LocalVault, _guide);
        PrimaryCommand = new AsyncRelayCommand((_, token) => RunPrimaryAsync(token), _ => CanRunPrimary);
        NotNowCommand = new RelayCommand(_ => Advance(), _ => ShowNotNow);
        PreviousCommand = new RelayCommand(_ => Previous(), _ => CanGoBack);
        SkipCommand = new RelayCommand(_ => Close(OnboardingOutcome.Skipped));
    }

    public IReadOnlyList<OnboardingStep> Steps => _steps;
    public AsyncRelayCommand PrimaryCommand { get; }
    public ICommand NotNowCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand SkipCommand { get; }

    /// <summary>Pedido para fechar a janela, com o resultado que ficou guardado (<c>Pending</c> = fechou sem resposta).</summary>
    public event EventHandler<OnboardingOutcome>? Closed;

    public int CurrentIndex { get => _index; private set { if (Set(ref _index, value)) NotifyStep(); } }
    public OnboardingStep Current => Steps[_index];
    public bool CanGoBack => _index > 0;
    public bool IsLastStep => _index == Steps.Count - 1;
    public string StepCounter => _guide.Progress(_index + 1, Steps.Count);
    public string Title => _guide.Title;
    public string SkipLabel => _guide.Skip;
    public string PreviousLabel => _guide.Previous;
    public string NotNowLabel => _guide.NotNow;
    public bool ShowNotNow => !IsLastStep && !(Current.Kind == OnboardingStepKind.Timings && !TimingsChanged);
    public bool HasFoot => Current.Foot.Length > 0;
    public bool HasNote => Current.Note.Length > 0;
    public bool IsTimingsStep => Current.Kind == OnboardingStepKind.Timings;
    public bool IsLogosStep => Current.Kind == OnboardingStepKind.Logos;
    public bool IsSummaryStep => Current.Kind == OnboardingStepKind.Summary;

    /// <summary>Texto do botão principal do passo atual.</summary>
    public string PrimaryLabel
    {
        get
        {
            var step = _guide.Steps[_index];
            return Current.Kind switch
            {
                OnboardingStepKind.Timings when !TimingsChanged => _guide.Next,
                OnboardingStepKind.Summary => _guide.Finish,
                OnboardingStepKind.Logos => (_logosEnabled ? step.ActionOff : step.Action) ?? _guide.Next,
                _ => step.Action ?? _guide.Next,
            };
        }
    }

    // --- Passo dos tempos: valores escolhidos (ainda por guardar), partindo dos atuais ---------------------------------
    public IReadOnlyList<int> AllowedMinutes => _host?.AllowedMinutes ?? [1, 5, 15, 30];
    public IReadOnlyList<int> AllowedClipboardSeconds => _host?.AllowedClipboardSeconds ?? [10, 20, 30, 60, 120];
    public int SelectedMinutes { get => _selectedMinutes; set { if (Set(ref _selectedMinutes, value)) TimingsEdited(); } }
    public int SelectedClipboardSeconds { get => _selectedClipboardSeconds; set { if (Set(ref _selectedClipboardSeconds, value)) TimingsEdited(); } }
    public string MinutesLabel => _guide.SummaryAutoLock;
    public string ClipboardLabel => _guide.SummaryClipboard;
    private bool TimingsChanged => _host is not null && (_selectedMinutes != _host.AutoLockMinutes || _selectedClipboardSeconds != _host.ClipboardSeconds);

    // --- Passo dos logos: só pergunta e guarda a definição ---------------------------------------------------------
    public bool SiteLogosEnabled => _logosEnabled;
    public string LogosStateText => _guide.Currently(_logosEnabled ? _guide.ValueOn : _guide.ValueOff);

    // --- Resumo -----------------------------------------------------------------------------------------------------
    public IReadOnlyList<string> SummaryLines =>
    [
        $"{_guide.SummaryAutoLock}: {_guide.Minutes(_host?.AutoLockMinutes ?? _selectedMinutes)}",
        $"{_guide.SummaryClipboard}: {_guide.Seconds(_host?.ClipboardSeconds ?? _selectedClipboardSeconds)}",
        $"{_guide.SummarySiteLogos}: {(_logosEnabled ? _guide.ValueOn : _guide.ValueOff)}",
    ];

    /// <summary>Falha ao guardar o passo atual; anunciada ao leitor de ecrã e limpa ao mudar de passo.</summary>
    public string Message { get => _message; private set { if (Set(ref _message, value)) Changed(nameof(HasMessage)); } }
    public bool HasMessage => _message.Length > 0;

    /// <summary>Só enquanto este dispositivo nunca concluiu nem saltou o tutorial.</summary>
    public bool ShouldShowAutomatically => _store.Load() == OnboardingOutcome.Pending;

    /// <summary>Liga o tutorial à aplicação (definições de Segurança e fluxos existentes). Chamado pelo shell.</summary>
    public void Attach(IOnboardingHost host) => _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>
    /// Lê o modo atual (licença validada offline) e troca as notas pelas desse modo. Falhas deixam o que está:
    /// o tutorial nunca bloqueia o desbloqueio.
    /// </summary>
    public async Task RefreshModeAsync(CancellationToken cancellationToken = default)
    {
        if (_modeProvider is null) return;
        try
        {
            var mode = await _modeProvider(cancellationToken).ConfigureAwait(true);
            _steps = StepsFor(mode, _guide);
            Start();
            Changed(nameof(Steps));
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { /* mantém as notas base */ }
    }

    /// <summary>Volta ao primeiro passo e relê os valores atuais; usado ao abrir (automaticamente ou a partir das Definições).</summary>
    public void Start()
    {
        _index = 0;
        Message = "";
        ReadCurrentValues();
        NotifyStep();
    }

    /// <summary>O bloqueio do cofre fecha o tutorial sem registar resposta: volta no próximo desbloqueio, se estiver pendente.</summary>
    public void DismissForLock() => Closed?.Invoke(this, OnboardingOutcome.Pending);

    private void ReadCurrentValues()
    {
        if (_host is not null) { _selectedMinutes = _host.AutoLockMinutes; _selectedClipboardSeconds = _host.ClipboardSeconds; }
        _logosEnabled = _logos.Load();
        Changed(nameof(SelectedMinutes)); Changed(nameof(SelectedClipboardSeconds));
    }

    private bool CanRunPrimary => true;

    private async Task RunPrimaryAsync(CancellationToken cancellationToken)
    {
        Message = "";
        switch (Current.Id)
        {
            case "account": _host?.Navigate("Segurança"); Advance(); break;
            case "backup": _host?.Navigate("Backups"); Advance(); break;
            case "extension": _host?.OpenExtensionHelp(); Advance(); break;
            case "timings":
                if (_host is null || !TimingsChanged) { Advance(); return; }
                bool saved;
                try { saved = await _host.ApplyTimingsAsync(_selectedMinutes, _selectedClipboardSeconds, cancellationToken); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException) { saved = false; }
                if (saved) Advance();
                else { ReadCurrentValues(); Message = _guide.SaveFailed; }
                break;
            case "logos":
                try { _logos.Save(!_logosEnabled); _logosEnabled = !_logosEnabled; Changed(nameof(SiteLogosEnabled)); Changed(nameof(LogosStateText)); Advance(); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Message = _guide.SaveFailed; }
                break;
            case "summary": Close(OnboardingOutcome.Completed); break;
            default: Advance(); break;
        }
    }

    private void Advance()
    {
        if (IsLastStep) return;
        CurrentIndex = _index + 1;
        Message = "";
        if (Current.Kind == OnboardingStepKind.Timings) ReadCurrentValues();
    }

    private void Previous()
    {
        if (!CanGoBack) return;
        CurrentIndex = _index - 1;
        Message = "";
        ReadCurrentValues();
    }

    /// <summary>O idioma mudou (seletor do primeiro passo): troca o guia e relê todos os textos do passo atual.</summary>
    private void OnLanguageChanged()
    {
        if (!_followsLanguage) return;
        _guide = OnboardingGuide.Default;
        _steps = StepsFor(OnboardingMode.LocalVault, _guide);
        foreach (var name in new[] { nameof(Steps), nameof(Title), nameof(SkipLabel), nameof(PreviousLabel), nameof(NotNowLabel), nameof(MinutesLabel), nameof(ClipboardLabel) })
            Changed(name);
        NotifyStep();
    }

    private void Close(OnboardingOutcome outcome)
    {
        PocketVault.App.Localization.Loc.LanguageChanged -= OnLanguageChanged;
        try { _store.Save(outcome); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preferência local: se não se consegue gravar, o tutorial voltará a aparecer, mas nunca impede o uso.
        }
        Closed?.Invoke(this, outcome);
    }

    private void NotifyStep()
    {
        foreach (var name in new[] { nameof(Current), nameof(CanGoBack), nameof(IsLastStep), nameof(StepCounter), nameof(PrimaryLabel), nameof(ShowNotNow), nameof(HasFoot),
                     nameof(HasNote), nameof(IsTimingsStep), nameof(IsLogosStep), nameof(IsSummaryStep), nameof(SummaryLines), nameof(SiteLogosEnabled), nameof(LogosStateText) })
            Changed(name);
        ((RelayCommand)PreviousCommand).NotifyCanExecuteChanged();
        ((RelayCommand)NotNowCommand).NotifyCanExecuteChanged();
        PrimaryCommand.NotifyCanExecuteChanged();
    }

    private void TimingsEdited()
    {
        Changed(nameof(PrimaryLabel)); Changed(nameof(ShowNotNow));
        PrimaryCommand.NotifyCanExecuteChanged();
        ((RelayCommand)NotNowCommand).NotifyCanExecuteChanged();
    }
}
