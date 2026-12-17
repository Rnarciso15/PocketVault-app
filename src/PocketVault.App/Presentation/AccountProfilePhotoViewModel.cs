// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.Application.Accounts;

namespace PocketVault.App.Presentation;

public sealed class AccountProfilePhotoViewModel : ObservableViewModel
{
    private const int MaximumUploadBytes = 2 * 1024 * 1024;
    private readonly DesktopAccountService? _accounts;
    private readonly IDocumentFilePicker? _picker;
    private DesktopAccountStatus _status = new(DesktopAccountState.NotLinked, null, null);
    private ImageSource? _photo;
    private string _message = "A fotografia de perfil é opcional.";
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
                DesktopAccountState.Online => "Conta ligada a este dispositivo.",
                DesktopAccountState.Offline => "Sem ligação ao serviço. A fotografia não foi guardada neste computador.",
                DesktopAccountState.NotLinked => "Liga a conta para consultar e gerir a fotografia.",
                DesktopAccountState.Expired or DesktopAccountState.Revoked => "A ligação expirou ou foi revogada. Liga novamente para continuar.",
                _ => "Não foi possível consultar a conta. Confirma o endereço do serviço."
            };
        }
        catch (AccountCredentialRejectedException) { MarkRevoked(); Message = "A ligação da conta foi rejeitada. Liga novamente."; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { ClearPhoto(); Message = "Não foi possível consultar a conta."; }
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
                Message = "Gestão da fotografia autorizada neste dispositivo.";
            }
            else Message = "A conta foi ligada, mas o serviço ainda não confirmou o estado atual.";
        }
        catch (AccountAuthorizationCancelledException) { Message = "Consentimento recusado. As restantes funções da aplicação continuam disponíveis."; }
        catch (AccountCredentialRejectedException) { MarkRevoked(); Message = "A ligação da conta foi rejeitada. Tenta novamente."; }
        catch (AccountGatewayUnavailableException) { Message = "Não foi possível ligar ao serviço da conta."; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { Message = "Não foi possível autorizar a gestão da fotografia."; }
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
                Message = "Fotografia de perfil atualizada.";
            }
        }
        catch (AccountProfilePhotoRejectedException error) { Message = error.Message; }
        catch (AccountProfilePhotoPermissionRequiredException) { ClearPhoto(); Message = "Autoriza a gestão da fotografia para este dispositivo."; }
        catch (AccountCredentialRejectedException) { MarkRevoked(); Message = "A ligação da conta foi rejeitada. Liga novamente."; }
        catch (IOException) { Message = "Não foi possível ler o ficheiro escolhido."; }
        catch (UnauthorizedAccessException) { Message = "O PocketVault não tem acesso ao ficheiro escolhido."; }
        catch (AccountGatewayUnavailableException) { Message = "Não foi possível atualizar a fotografia. Confirma a ligação."; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { Message = "Não foi possível atualizar a fotografia."; }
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
            if (generation == _generation) { ClearPhoto(); Message = "Fotografia removida. Está a ser usado o avatar predefinido."; }
        }
        catch (AccountProfilePhotoPermissionRequiredException) { Message = "Autoriza a gestão da fotografia para este dispositivo."; }
        catch (AccountCredentialRejectedException) { MarkRevoked(); Message = "A ligação da conta foi rejeitada. Liga novamente."; }
        catch (AccountGatewayUnavailableException) { Message = "Não foi possível remover a fotografia. Confirma a ligação."; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { Message = "Não foi possível remover a fotografia."; }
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
            Message = "Conta desligada deste dispositivo.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { Message = "Não foi possível desligar a conta."; }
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
            throw new AccountProfilePhotoRejectedException("O ficheiro tem de ter entre 1 byte e 2 MiB.");
        var bytes = new byte[(int)stream.Length];
        try
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(true);
            if (stream.ReadByte() != -1) throw new AccountProfilePhotoRejectedException("O ficheiro excede o limite de 2 MiB.");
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
