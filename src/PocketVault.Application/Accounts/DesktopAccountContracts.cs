// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Accounts;

public sealed record DesktopAccountCredential(Guid DeviceId, string AccessToken, DateTimeOffset ExpiresUtc, Uri? IssuerOrigin = null);
public sealed record DesktopAccountProfile(Guid AccountId, Guid DeviceId, string? DisplayName, string Email,
    bool EmailVerified, string DeviceName, DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc, bool CanWriteProfilePhoto = false, bool CanShare = false);
/// <summary>
/// Membro como o servidor o devolve (identificador opaco da pertença; nome, email, uso e teto só na vista do titular).
/// <paramref name="AvatarVersion"/> (versão opaca do avatar de família) só existe na vista do titular, para quem o membro o partilhou.
/// </summary>
public sealed record DesktopFamilyMember(Guid MembershipId, string Role, string? DisplayName = null, string? Email = null,
    long? UsedBytes = null, long? CapBytes = null, Guid? AvatarVersion = null);
public sealed record DesktopFamilyInvitation(Guid Id, DateTimeOffset ExpiresUtc);
public sealed record DesktopFamilySnapshot(string Role, Guid? FamilyId, int? Seats, long? PoolQuotaBytes,
    IReadOnlyList<DesktopFamilyMember> Members, IReadOnlyList<DesktopFamilyInvitation> PendingInvitations,
    long? PoolUsedBytes = null, long? OwnUsedBytes = null, long? OwnCapBytes = null, string? OwnerDisplayName = null,
    bool OwnAvatarShared = false);

public enum DesktopAccountState { NotLinked, Online, Offline, Expired, Revoked, Error }

public sealed record DesktopAccountStatus(DesktopAccountState State, DesktopAccountProfile? Profile,
    DateTimeOffset? ExpiresUtc, Guid? DeviceId = null);
public sealed record DesktopFamilyStatus(DesktopAccountState State, DesktopFamilySnapshot? Family,
    DateTimeOffset? ExpiresUtc, Guid? DeviceId = null);

public sealed class AccountGatewayUnavailableException() : Exception("The account service is unavailable.");
public sealed class AccountCredentialRejectedException() : Exception("The account credential was rejected.");
public sealed class AccountAuthorizationCancelledException() : Exception("The account authorization was cancelled.");
public sealed class AccountProfilePhotoRejectedException(string message) : Exception(message);
public sealed class AccountProfilePhotoPermissionRequiredException() : Exception("Autoriza a gestão da fotografia para este dispositivo.");

public interface IDesktopAccountCredentialStore
{
    Task<Guid> GetOrCreateDeviceIdAsync(CancellationToken cancellationToken);
    Task<DesktopAccountCredential?> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    Task ClearCredentialAsync(CancellationToken cancellationToken);
}

public interface IDesktopAccountGateway
{
    Task<DesktopAccountCredential> LinkAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken);
    Task<DesktopAccountProfile> GetProfileAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    Task<DesktopFamilySnapshot> GetFamilyAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    Task RevokeAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
}

public interface IDesktopAccountProfilePhotoGateway
{
    Task<DesktopAccountCredential> LinkWithProfilePhotoWriteAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken);
    Task<byte[]?> GetProfilePhotoAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    Task ReplaceProfilePhotoAsync(DesktopAccountCredential credential, byte[] image, CancellationToken cancellationToken);
    Task RemoveProfilePhotoAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
}

/// <summary>Autorização opcional da partilha direta entre contas (ADR-0100): âmbito próprio, consentido à parte.</summary>
public interface IDesktopAccountSharingLinkGateway
{
    Task<DesktopAccountCredential> LinkWithSharingAsync(Guid deviceId, string deviceName, bool includeProfilePhoto, CancellationToken cancellationToken);
}

/// <summary>Avatar de família de um membro (ADR-0086 §10). Só o titular o lê, com o bearer de conta; só leitura.</summary>
public interface IDesktopFamilyAvatarGateway
{
    /// <summary>JPEG validado (assinatura, até 16 KiB) ou <c>null</c> se o membro já não o partilha.</summary>
    Task<byte[]?> GetFamilyMemberAvatarAsync(DesktopAccountCredential credential, Guid membershipId, CancellationToken cancellationToken);
}

public sealed class DesktopAccountService(IDesktopServerEndpointStore endpoints,
    IDesktopAccountCredentialStore credentials, IDesktopAccountGateway gateway, TimeProvider? time = null) : IDisposable
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<DesktopAccountStatus> LoadAsync(CancellationToken cancellationToken)
    {
        var credential = await credentials.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (credential is null) return new(DesktopAccountState.NotLinked, null, null);
        if (credential.ExpiresUtc <= _time.GetUtcNow())
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            return new(DesktopAccountState.Expired, null, credential.ExpiresUtc, credential.DeviceId);
        }
        if (!await HasHttpsEndpointAsync(cancellationToken).ConfigureAwait(false))
            return new(DesktopAccountState.Error, null, credential.ExpiresUtc, credential.DeviceId);

        try
        {
            var profile = await gateway.GetProfileAsync(credential, cancellationToken).ConfigureAwait(false);
            return new(DesktopAccountState.Online, profile, profile.ExpiresUtc, profile.DeviceId);
        }
        catch (AccountCredentialRejectedException)
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            return new(DesktopAccountState.Revoked, null, credential.ExpiresUtc, credential.DeviceId);
        }
        catch (AccountGatewayUnavailableException)
        {
            return new(DesktopAccountState.Offline, null, credential.ExpiresUtc, credential.DeviceId);
        }
    }

    /// <summary>
    /// Só leitura local, sem rede e sem apagar nada: quando expira a ligação desta instalação à conta, ou <c>null</c> se não
    /// existe credencial (nunca ligada, expirada e já limpa, ou recusada). Serve o aviso de renovação.
    /// </summary>
    public async Task<DateTimeOffset?> ReadConnectionExpiryAsync(CancellationToken cancellationToken) =>
        (await credentials.LoadAsync(cancellationToken).ConfigureAwait(false))?.ExpiresUtc;

    public Task<DesktopAccountStatus> LinkAsync(string deviceName, CancellationToken cancellationToken) =>
        LinkAsync(deviceName, withProfilePhotoWrite: false, cancellationToken);

    public Task<DesktopAccountStatus> LinkWithProfilePhotoWriteAsync(string deviceName, CancellationToken cancellationToken) =>
        LinkAsync(deviceName, withProfilePhotoWrite: true, cancellationToken);

    /// <summary>Liga este dispositivo com o âmbito de partilha direta (e, se a pessoa já a tinha, da fotografia).</summary>
    public Task<DesktopAccountStatus> LinkWithSharingAsync(string deviceName, bool includeProfilePhoto, CancellationToken cancellationToken) =>
        LinkCoreAsync(deviceName, (deviceId, token) => (gateway as IDesktopAccountSharingLinkGateway ?? throw new AccountGatewayUnavailableException())
            .LinkWithSharingAsync(deviceId, deviceName, includeProfilePhoto, token), cancellationToken);

    private Task<DesktopAccountStatus> LinkAsync(string deviceName, bool withProfilePhotoWrite, CancellationToken cancellationToken) =>
        LinkCoreAsync(deviceName, (deviceId, token) => withProfilePhotoWrite
            ? GetProfilePhotoGateway().LinkWithProfilePhotoWriteAsync(deviceId, deviceName, token)
            : gateway.LinkAsync(deviceId, deviceName, token), cancellationToken);

    private async Task<DesktopAccountStatus> LinkCoreAsync(string deviceName, Func<Guid, CancellationToken, Task<DesktopAccountCredential>> link, CancellationToken cancellationToken)
    {
        if (!await HasHttpsEndpointAsync(cancellationToken).ConfigureAwait(false))
            return new(DesktopAccountState.Error, null, null);
        var deviceId = await credentials.GetOrCreateDeviceIdAsync(cancellationToken).ConfigureAwait(false);
        var credential = await link(deviceId, cancellationToken).ConfigureAwait(false);
        await credentials.SaveAsync(credential, cancellationToken).ConfigureAwait(false);
        try
        {
            var profile = await gateway.GetProfileAsync(credential, cancellationToken).ConfigureAwait(false);
            return new(DesktopAccountState.Online, profile, profile.ExpiresUtc, profile.DeviceId);
        }
        catch (AccountCredentialRejectedException)
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            return new(DesktopAccountState.Revoked, null, credential.ExpiresUtc, credential.DeviceId);
        }
        catch (AccountGatewayUnavailableException)
        {
            return new(DesktopAccountState.Offline, null, credential.ExpiresUtc, credential.DeviceId);
        }
    }

    public async Task<DesktopFamilyStatus> ReadFamilyAsync(CancellationToken cancellationToken)
    {
        var credential = await credentials.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (credential is null) return new(DesktopAccountState.NotLinked, null, null);
        if (credential.ExpiresUtc <= _time.GetUtcNow())
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            return new(DesktopAccountState.Expired, null, credential.ExpiresUtc, credential.DeviceId);
        }
        if (!await HasHttpsEndpointAsync(cancellationToken).ConfigureAwait(false))
            return new(DesktopAccountState.Error, null, credential.ExpiresUtc, credential.DeviceId);

        try
        {
            var family = await gateway.GetFamilyAsync(credential, cancellationToken).ConfigureAwait(false);
            return new(DesktopAccountState.Online, family, credential.ExpiresUtc, credential.DeviceId);
        }
        catch (AccountCredentialRejectedException)
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            return new(DesktopAccountState.Revoked, null, credential.ExpiresUtc, credential.DeviceId);
        }
        catch (AccountGatewayUnavailableException)
        {
            return new(DesktopAccountState.Offline, null, credential.ExpiresUtc, credential.DeviceId);
        }
    }

    public async Task RevokeAsync(CancellationToken cancellationToken)
    {
        var credential = await credentials.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (credential is null) return;
        try { await gateway.RevokeAsync(credential, cancellationToken).ConfigureAwait(false); }
        catch (AccountCredentialRejectedException) { }
        await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]?> GetFamilyMemberAvatarAsync(Guid membershipId, CancellationToken cancellationToken)
    {
        var credential = await LoadCurrentCredentialAsync(cancellationToken).ConfigureAwait(false);
        if (credential is null) return null;
        try
        {
            return await (gateway as IDesktopFamilyAvatarGateway ?? throw new AccountGatewayUnavailableException())
                .GetFamilyMemberAvatarAsync(credential, membershipId, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountCredentialRejectedException)
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<byte[]?> GetProfilePhotoAsync(CancellationToken cancellationToken)
    {
        var credential = await LoadCurrentCredentialAsync(cancellationToken).ConfigureAwait(false);
        if (credential is null) return null;
        try { return await GetProfilePhotoGateway().GetProfilePhotoAsync(credential, cancellationToken).ConfigureAwait(false); }
        catch (AccountCredentialRejectedException)
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task ReplaceProfilePhotoAsync(byte[] image, CancellationToken cancellationToken)
    {
        var credential = await LoadCurrentCredentialAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new AccountCredentialRejectedException();
        try { await GetProfilePhotoGateway().ReplaceProfilePhotoAsync(credential, image, cancellationToken).ConfigureAwait(false); }
        catch (AccountCredentialRejectedException)
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task RemoveProfilePhotoAsync(CancellationToken cancellationToken)
    {
        var credential = await LoadCurrentCredentialAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new AccountCredentialRejectedException();
        try { await GetProfilePhotoGateway().RemoveProfilePhotoAsync(credential, cancellationToken).ConfigureAwait(false); }
        catch (AccountCredentialRejectedException)
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// A credencial local ainda dentro do prazo (a expirada é apagada e não é devolvida), sem rede. Serve a autorização do
    /// registo de sincronização: quem a recebe envia-a só ao servidor configurado e nunca a regista nem a mostra.
    /// </summary>
    public Task<DesktopAccountCredential?> GetCurrentCredentialAsync(CancellationToken cancellationToken) =>
        LoadCurrentCredentialAsync(cancellationToken);

    private async Task<DesktopAccountCredential?> LoadCurrentCredentialAsync(CancellationToken cancellationToken)
    {
        var credential = await credentials.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (credential is not null && credential.ExpiresUtc <= _time.GetUtcNow())
        {
            await credentials.ClearCredentialAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }
        return credential;
    }

    private IDesktopAccountProfilePhotoGateway GetProfilePhotoGateway() => gateway as IDesktopAccountProfilePhotoGateway
        ?? throw new AccountGatewayUnavailableException();

    private async Task<bool> HasHttpsEndpointAsync(CancellationToken cancellationToken)
    {
        var endpoint = await endpoints.LoadAsync(cancellationToken).ConfigureAwait(false);
        return endpoint?.Address.Scheme == Uri.UriSchemeHttps;
    }

    public void Dispose()
    {
        if (gateway is IDisposable disposable) disposable.Dispose();
    }
}
