// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Updates;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

public sealed class UpdateViewModel : ObservableViewModel, IDisposable
{
    private readonly DesktopUpdateService? _service;
    private readonly IUpdatePackageDownloader? _downloader;
    private readonly IUpdateInstallerHandoff? _installer;
    private readonly Func<bool> _hasUnsavedChanges;
    private readonly Func<Task<bool>> _resolveEntryDraft;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _operation;
    private UpdateRelease? _release;
    private UpdatePresentationState _state = UpdatePresentationState.Checking;
    private bool _isChecking;
    private bool _isDownloading;
    private bool _isPreparingInstall;
    private bool _isPanelOpen;
    private double _downloadProgress;
    private string _statusMessage = Loc.Get("Update_AVerificarAtualizacoes");
    private bool _startupCheckStarted;
    private bool _disposed;
    private readonly bool _storeManaged;

    public UpdateViewModel(IUpdateFeed? feed, IUpdatePackageDownloader? downloader,
        IUpdateInstallerHandoff? installer, string installedVersion, Func<bool> hasUnsavedChanges,
        Func<Task<bool>> resolveEntryDraft, bool? storeManaged = null)
    {
        _storeManaged = storeManaged ?? PocketVault.Infrastructure.Windows.PackagedApp.IsPackaged;
        InstalledVersion = installedVersion ?? throw new ArgumentNullException(nameof(installedVersion));
        _service = feed is null ? null : new DesktopUpdateService(feed);
        _downloader = downloader;
        _installer = installer;
        _hasUnsavedChanges = hasUnsavedChanges ?? throw new ArgumentNullException(nameof(hasUnsavedChanges));
        _resolveEntryDraft = resolveEntryDraft ?? throw new ArgumentNullException(nameof(resolveEntryDraft));

        TogglePanelCommand = new AsyncRelayCommand(_ => TogglePanelAsync(), _ => !IsPreparingInstall && !IsApplying);
        CheckNowCommand = new AsyncRelayCommand(_ => CheckNowAsync(), _ => !IsChecking && !IsDownloading && !IsPreparingInstall && !IsApplying);
        InstallCommand = new AsyncRelayCommand(_ => InstallAsync(), _ => CanInstall);
        LaterCommand = new AsyncRelayCommand(_ => LaterAsync(), _ => !IsPreparingInstall && !IsApplying);
        CancelDownloadCommand = new AsyncRelayCommand(_ => CancelDownloadAsync(), _ => IsDownloading);
    }

    public string InstalledVersion { get; }
    public UpdatePresentationState State { get => _state; private set { if (Set(ref _state, value)) RefreshStateProperties(); } }
    public string? AvailableVersion => _release?.Version;
    public string ReleaseNotes => _release?.ReleaseNotes ?? "";
    private LoadingGate? _checkGate;
    private LoadingGate CheckingGate => _checkGate ??= new LoadingGate(() => Changed(nameof(ShowCheckingSkeleton)));
    /// <summary>Esqueleto enquanto a verificação remota passa de ~150 ms.</summary>
    public bool ShowCheckingSkeleton => CheckingGate.IsVisible;
    public bool IsChecking { get => _isChecking; private set { if (Set(ref _isChecking, value)) RefreshCommandState(); } }
    public bool IsDownloading { get => _isDownloading; private set { if (Set(ref _isDownloading, value)) RefreshCommandState(); } }
    public bool IsPreparingInstall { get => _isPreparingInstall; private set { if (Set(ref _isPreparingInstall, value)) RefreshCommandState(); } }
    public bool IsApplying => State == UpdatePresentationState.Applying;
    public bool IsPanelOpen { get => _isPanelOpen; private set => Set(ref _isPanelOpen, value); }
    public double DownloadProgress { get => _downloadProgress; private set => Set(ref _downloadProgress, Math.Clamp(value, 0, 1)); }
    public string StatusMessage { get => _statusMessage; private set => Set(ref _statusMessage, value); }
    public bool HasUpdate => State == UpdatePresentationState.Available && _release is not null;
    /// <summary>O botão «Atualizar» só existe quando há uma atualização a aplicar e a instalação não é gerida pela Microsoft Store
    /// (a Store atualiza sozinha): na prática, só nas cópias em pens ou discos externos.</summary>
    public bool ShowUpdateAction => !_storeManaged && HasUpdate;
    public string AccessibleName => HasUpdate
        ? Loc.Get("Update_AtualizacaoDoPocketVaultDisponivel0", AvailableVersion)
        : Loc.Get("Update_VerificarAtualizacoesDoPocketVaultAb");
    public bool CanInstall => HasUpdate && !IsDownloading && !IsPreparingInstall && !IsApplying && _downloader is not null && _installer is not null
        && !_hasUnsavedChanges();
    public string InstallBlockedReason => _hasUnsavedChanges()
        ? Loc.Get("Update_GuardaAsAlteracoesDasNotas")
        : "";
    public bool HasInstallBlockedReason => !string.IsNullOrEmpty(InstallBlockedReason);

    public AsyncRelayCommand TogglePanelCommand { get; }
    public AsyncRelayCommand CheckNowCommand { get; }
    public AsyncRelayCommand InstallCommand { get; }
    public AsyncRelayCommand LaterCommand { get; }
    public AsyncRelayCommand CancelDownloadCommand { get; }

    public void CheckOnStartup()
    {
        if (_startupCheckStarted || _disposed) return;
        _startupCheckStarted = true;
        _ = CheckAsync(manual: false);
    }

    public void RefreshInstallAvailability()
    {
        Changed(nameof(CanInstall));
        Changed(nameof(InstallBlockedReason));
        Changed(nameof(HasInstallBlockedReason));
        InstallCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _operation?.Cancel();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private async Task TogglePanelAsync()
    {
        IsPanelOpen = !IsPanelOpen;
    }

    private Task CheckNowAsync()
    {
        IsPanelOpen = true;
        return CheckAsync(manual: true);
    }

    private async Task CheckAsync(bool manual)
    {
        if (_storeManaged)
        {
            // Instalado pela Microsoft Store: o Windows descarrega e aplica as atualizações; o atualizador interno não corre.
            _release = null;
            State = UpdatePresentationState.Current;
            StatusMessage = Loc.Get("Update_AsAtualizacoesDoPocketVaultSao");
            Changed(nameof(AvailableVersion)); Changed(nameof(ReleaseNotes));
            if (manual) IsPanelOpen = true;
            return;
        }
        if (_service is null)
        {
            SetUnavailable(manual);
            return;
        }

        using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _operation = operation;
        IsChecking = true;
        using var skeleton = CheckingGate.Begin();
        State = UpdatePresentationState.Checking;
        StatusMessage = Loc.Get("Update_AVerificarAtualizacoes");
        try
        {
            var result = await _service.CheckAsync(InstalledVersion, operation.Token);
            switch (result.State)
            {
                case UpdateCheckState.Available when result.Release is not null:
                    _release = result.Release;
                    State = UpdatePresentationState.Available;
                    StatusMessage = Loc.Get("Update_EstaDisponivelAVersao0", result.Release.Version);
                    Changed(nameof(AvailableVersion)); Changed(nameof(ReleaseNotes));
                    break;
                case UpdateCheckState.Current:
                    _release = null;
                    State = UpdatePresentationState.Current;
                    StatusMessage = Loc.Get("Update_JaTensAVersaoMais");
                    Changed(nameof(AvailableVersion)); Changed(nameof(ReleaseNotes));
                    break;
                default:
                    SetUnavailable(manual);
                    break;
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            if (!_disposed) SetUnavailable(manual);
        }
        catch (Exception)
        {
            SetUnavailable(manual);
        }
        finally
        {
            IsChecking = false;
            if (ReferenceEquals(_operation, operation)) _operation = null;
            RefreshInstallAvailability();
        }
    }

    private async Task InstallAsync()
    {
        if (!CanInstall || _release is null || _downloader is null || _installer is null) return;
        if (_hasUnsavedChanges())
        {
            StatusMessage = InstallBlockedReason;
            return;
        }
        IsPreparingInstall = true;
        try
        {
            if (!await _resolveEntryDraft())
            {
                StatusMessage = Loc.Get("Update_ResolveOuCancelaORascunho");
                return;
            }
        }
        finally { IsPreparingInstall = false; }

        var release = _release;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _operation = operation;
        var handoffStarted = false;
        try
        {
            IsDownloading = true;
            State = UpdatePresentationState.Downloading;
            DownloadProgress = 0;
            StatusMessage = Loc.Get("Update_ATransferirAAtualizacao");
            var progress = new Progress<UpdateDownloadProgress>(value =>
            {
                DownloadProgress = value.TotalBytes > 0 ? (double)value.BytesReceived / value.TotalBytes : 0;
                Changed(nameof(DownloadProgress));
            });
            var package = await _downloader.DownloadAndVerifyAsync(release, progress, operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            if (_hasUnsavedChanges())
            {
                State = UpdatePresentationState.Available;
                StatusMessage = InstallBlockedReason;
                return;
            }
            if (!await _resolveEntryDraft())
            {
                State = UpdatePresentationState.Available;
                StatusMessage = Loc.Get("Update_ResolveOuCancelaORascunho");
                return;
            }

            IsDownloading = false;
            State = UpdatePresentationState.Applying;
            StatusMessage = Loc.Get("Update_AFecharOPocketVaultE");
            await _installer.StartApplyAsync(package, release, operation.Token);
            handoffStarted = true;
            StatusMessage = Loc.Get("Update_AAtualizacaoFoiIniciadaO");
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            if (!_disposed)
            {
                State = UpdatePresentationState.Available;
                StatusMessage = Loc.Get("Update_TransferenciaCanceladaPodesVoltarA");
            }
        }
        catch (Exception)
        {
            if (!_disposed)
            {
                State = UpdatePresentationState.Available;
                StatusMessage = Loc.Get("Update_NaoFoiPossivelPrepararA");
            }
        }
        finally
        {
            IsDownloading = false;
            if (!_disposed && !handoffStarted && State is UpdatePresentationState.Downloading or UpdatePresentationState.Applying)
                State = UpdatePresentationState.Available;
            if (ReferenceEquals(_operation, operation)) _operation = null;
            RefreshInstallAvailability();
        }
    }

    private Task LaterAsync()
    {
        if (IsDownloading) _operation?.Cancel();
        IsPanelOpen = false;
        return Task.CompletedTask;
    }

    private Task CancelDownloadAsync()
    {
        _operation?.Cancel();
        return Task.CompletedTask;
    }

    private void SetUnavailable(bool manual)
    {
        _release = null;
        State = UpdatePresentationState.Offline;
        StatusMessage = Loc.Get("Update_NaoFoiPossivelVerificarAgora");
        Changed(nameof(AvailableVersion)); Changed(nameof(ReleaseNotes));
        if (manual) IsPanelOpen = true;
    }

    private void RefreshStateProperties()
    {
        Changed(nameof(IsApplying)); Changed(nameof(HasUpdate)); Changed(nameof(ShowUpdateAction)); Changed(nameof(CanInstall));
        Changed(nameof(InstallBlockedReason)); Changed(nameof(HasInstallBlockedReason)); Changed(nameof(AccessibleName));
        RefreshCommandState();
    }

    private void RefreshCommandState()
    {
        Changed(nameof(CanInstall));
        TogglePanelCommand?.NotifyCanExecuteChanged();
        CheckNowCommand?.NotifyCanExecuteChanged();
        InstallCommand?.NotifyCanExecuteChanged();
        LaterCommand?.NotifyCanExecuteChanged();
        CancelDownloadCommand?.NotifyCanExecuteChanged();
    }
}
