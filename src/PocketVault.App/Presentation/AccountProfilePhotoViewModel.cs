// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.Application.Accounts;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

public sealed class AccountProfilePhotoViewModel : ObservableViewModel
{
    private const int MaximumUploadBytes = 2 * 1024 * 1024;
    private readonly DesktopAccountService? _accounts;
    private readonly IDocumentFilePicker? _picker;
    private DesktopAccountStatus _status = new(DesktopAccountState.NotLinked, null, null);
    private ImageSource? _photo;
    private string _message = Loc.Get("AccountProfilePhoto_AFotografiaDePerfilE");
    private bool _isBusy;
    private long _generation;

    public AccountProfilePhotoViewModel(DesktopAccountService? accounts, IDocumentFilePicker? picker)
    {
        _accounts = accounts;
        _picker = picker;
        RefreshCommand = new AsyncRelayCommand((_, ct) => RefreshAsync(ct), _ => CanUseService);
        AuthorizeCommand = new AsyncRelayCommand((_, ct) => AuthorizeAsync(ct), _ => CanUseService);
        ReplaceCommand = new AsyncRelayCommand((_, ct) => ReplaceAsync(ct), _ => CanManagePhoto);
        RemoveCommand = new AsyncRelayCommand((_, ct) => RemoveAsync(ct), _ => CanManagePhoto);
        SignOutCommand = new AsyncRelayCommand((_, ct) => SignOutAsync(ct), _ => CanUseService && IsLinked);
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand AuthorizeCommand { get; }
    public AsyncRelayCommand ReplaceCommand { get; }
    public AsyncRelayCommand RemoveCommand { get; }
    public AsyncRelayCommand SignOutCommand { get; }
    public DesktopAccountStatus Status { get => _status; private set { if (Set(ref _status, value)) NotifyState(); } }
    public ImageSource? Photo { get => _photo; private set { if (Set(ref _photo, value)) Changed(nameof(HasPhoto)); } }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) NotifyState(); } }
    public bool IsLinked => Status.Profile is not null || Status.State == DesktopAccountState.Offline;
    public bool CanManagePhoto => !IsBusy && Status.State == DesktopAccountState.Online && Status.Profile?.CanWriteProfilePhoto == true;
    public bool NeedsConsent => !CanManagePhoto && _accounts is not null;
    public bool HasPhoto => Photo is not null;

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (_accounts is null) return;
        var generation = Interlocked.Increment(ref _generation);
        IsBusy = true;
        try
        {
            ApplyStatus(await _accounts.LoadAsync(cancellationToken).ConfigureAwait(true));
            if (generation != _generation) return;
            if (Status.State == DesktopAccountState.Online)
                await LoadPhotoAsync(generation, cancellationToken).ConfigureAwait(true);
            Message = Status.State switch
            {
                DesktopAccountState.Online => Loc.Get("AccountProfilePhoto_ContaLigadaAEsteDispositivo"),
                DesktopAccountState.Offline => Loc.Get("AccountProfilePhoto_SemLigacaoAoServicoA"),
                DesktopAccountState.NotLinked => Loc.Get("AccountProfilePhoto_LigaAContaParaConsultar"),
                DesktopAccountState.Expired or DesktopAccountState.Revoked => Loc.Get("AccountProfilePhoto_ALigacaoExpirouOuFoi"),
                _ => Loc.Get("AccountProfilePhoto_NaoFoiPossivelConsultarA")
            };
        }
        catch (AccountCredentialRejectedException) { MarkRevoked(); Message = Loc.Get("AccountProfilePhoto_ALigacaoDaContaFoi"); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { ClearPhoto(); Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelConsultarA2"); }
        finally { IsBusy = false; }
    }

    private async Task AuthorizeAsync(CancellationToken cancellationToken)
    {
        if (_accounts is null) return;
        var generation = Interlocked.Increment(ref _generation);
        IsBusy = true;
        try
        {
            ApplyStatus(await _accounts.LinkWithProfilePhotoWriteAsync(Environment.MachineName, cancellationToken).ConfigureAwait(true));
            if (generation == _generation && Status.State == DesktopAccountState.Online)
            {
                await LoadPhotoAsync(generation, cancellationToken).ConfigureAwait(true);
                Message = Loc.Get("AccountProfilePhoto_GestaoDaFotografiaAutorizadaNeste");
            }
            else Message = Loc.Get("AccountProfilePhoto_AContaFoiLigadaMas");
        }
        catch (AccountAuthorizationCancelledException) { Message = Loc.Get("AccountProfilePhoto_ConsentimentoRecusadoAsRestantesFunc"); }
        catch (AccountCredentialRejectedException) { MarkRevoked(); Message = Loc.Get("AccountProfilePhoto_ALigacaoDaContaFoi2"); }
        catch (AccountGatewayUnavailableException) { Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelLigarAo"); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelAutorizarA"); }
        finally { IsBusy = false; }
    }

    private async Task ReplaceAsync(CancellationToken cancellationToken)
    {
        if (_accounts is null || _picker is null) return;
        var path = _picker.PickProfilePhoto();
        if (path is null) return;
        var generation = Interlocked.Increment(ref _generation);
        IsBusy = true;
        byte[]? bytes = null;
        try
        {
            bytes = await ReadBoundedAsync(path, cancellationToken).ConfigureAwait(true);
            await _accounts.ReplaceProfilePhotoAsync(bytes, cancellationToken).ConfigureAwait(true);
            if (generation == _generation)
            {
                await LoadPhotoAsync(generation, cancellationToken).ConfigureAwait(true);
                Message = Loc.Get("AccountProfilePhoto_FotografiaDePerfilAtualizada");
            }
        }
        catch (AccountProfilePhotoRejectedException error) { Message = error.Message; }
        catch (AccountProfilePhotoPermissionRequiredException) { ClearPhoto(); Message = Loc.Get("AccountProfilePhoto_AutorizaAGestaoDaFotografia"); }
        catch (AccountCredentialRejectedException) { MarkRevoked(); Message = Loc.Get("AccountProfilePhoto_ALigacaoDaContaFoi"); }
        catch (IOException) { Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelLerO"); }
        catch (UnauthorizedAccessException) { Message = Loc.Get("AccountProfilePhoto_OPocketVaultNaoTemAcesso"); }
        catch (AccountGatewayUnavailableException) { Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelAtualizarA"); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelAtualizarA2"); }
        finally
        {
            if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
            IsBusy = false;
        }
    }

    private async Task RemoveAsync(CancellationToken cancellationToken)
    {
        if (_accounts is null) return;
        var generation = Interlocked.Increment(ref _generation);
        IsBusy = true;
        try
        {
            await _accounts.RemoveProfilePhotoAsync(cancellationToken).ConfigureAwait(true);
            if (generation == _generation) { ClearPhoto(); Message = Loc.Get("AccountProfilePhoto_FotografiaRemovidaEstaASer"); }
        }
        catch (AccountProfilePhotoPermissionRequiredException) { Message = Loc.Get("AccountProfilePhoto_AutorizaAGestaoDaFotografia"); }
        catch (AccountCredentialRejectedException) { MarkRevoked(); Message = Loc.Get("AccountProfilePhoto_ALigacaoDaContaFoi"); }
        catch (AccountGatewayUnavailableException) { Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelRemoverA"); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelRemoverA2"); }
        finally { IsBusy = false; }
    }

    private async Task SignOutAsync(CancellationToken cancellationToken)
    {
        if (_accounts is null) return;
        Interlocked.Increment(ref _generation);
        IsBusy = true;
        try
        {
            await _accounts.RevokeAsync(cancellationToken).ConfigureAwait(true);
            Status = new DesktopAccountStatus(DesktopAccountState.NotLinked, null, null);
            ClearPhoto();
            Message = Loc.Get("AccountProfilePhoto_ContaDesligadaDesteDispositivo");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { Message = Loc.Get("AccountProfilePhoto_NaoFoiPossivelDesligarA"); }
        finally { IsBusy = false; }
    }

    private async Task LoadPhotoAsync(long generation, CancellationToken cancellationToken)
    {
        if (_accounts is null) return;
        var bytes = await _accounts.GetProfilePhotoAsync(cancellationToken).ConfigureAwait(true);
        if (generation != _generation) { if (bytes is not null) CryptographicOperations.ZeroMemory(bytes); return; }
        if (bytes is null) { ClearPhoto(); return; }
        try
        {
            using (var metadata = new MemoryStream(bytes, writable: false))
            {
                var decoder = BitmapDecoder.Create(metadata, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
                if (decoder is not JpegBitmapDecoder || decoder.Frames.Count != 1
                    || decoder.Frames[0].PixelWidth is < 1 or > 256
                    || decoder.Frames[0].PixelHeight is < 1 or > 256)
                    throw new InvalidDataException("A fotografia do servidor excede os limites de dimensão.");
            }

            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            Photo = bitmap;
        }
        catch (Exception) { ClearPhoto(); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static async Task<byte[]> ReadBoundedAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length is < 1 or > MaximumUploadBytes)
            throw new AccountProfilePhotoRejectedException(Loc.Get("AccountProfilePhoto_FileSize"));
        var bytes = new byte[(int)stream.Length];
        try
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(true);
            if (stream.ReadByte() != -1) throw new AccountProfilePhotoRejectedException(Loc.Get("AccountProfilePhoto_FileTooBig"));
            return bytes;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw;
        }
    }

    private void ApplyStatus(DesktopAccountStatus status)
    {
        if (Status.Profile?.AccountId != status.Profile?.AccountId) ClearPhoto();
        Status = status;
    }

    private void MarkRevoked()
    {
        ClearPhoto();
        Status = new DesktopAccountStatus(DesktopAccountState.Revoked, null, Status.ExpiresUtc, Status.DeviceId);
    }

    private void ClearPhoto() => Photo = null;

    private bool CanUseService => !IsBusy && _accounts is not null;

    private void NotifyState()
    {
        Changed(nameof(IsLinked));
        Changed(nameof(CanManagePhoto));
        Changed(nameof(NeedsConsent));
        Changed(nameof(HasPhoto));
        AuthorizeCommand?.NotifyCanExecuteChanged();
        ReplaceCommand?.NotifyCanExecuteChanged();
        RemoveCommand?.NotifyCanExecuteChanged();
        SignOutCommand?.NotifyCanExecuteChanged();
        RefreshCommand?.NotifyCanExecuteChanged();
    }
}
