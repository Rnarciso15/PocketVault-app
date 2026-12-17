// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.App.Presentation;
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

public sealed class AccountProfilePhotoViewModelTests
{
    [Fact]
    public async Task Replaces_removes_and_clears_the_photo_when_the_account_changes_or_signs_out()
    {
        var accountA = Guid.NewGuid();
        var accountB = Guid.NewGuid();
        var credentials = new SyntheticCredentialStore();
        credentials.Credential = NewCredential();
        var gateway = new SyntheticAccountGateway(accountA) { CanWrite = true };
        gateway.Photos[accountA] = CreateJpeg(0xff, 0x10, 0x20);
        using var service = new DesktopAccountService(new SyntheticEndpointStore(), credentials, gateway);
        var tempDirectory = Path.Combine(Path.GetTempPath(), "PocketVault-photo-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var selectedPath = Path.Combine(tempDirectory, "synthetic.jpg");
        File.WriteAllBytes(selectedPath, CreateJpeg(0x10, 0x20, 0xff));
        var viewModel = new AccountProfilePhotoViewModel(service, new SyntheticPicker(selectedPath));

        try
        {
            await viewModel.RefreshAsync(CancellationToken.None);
            var firstPhoto = Assert.IsType<BitmapImage>(viewModel.Photo);
            Assert.True(viewModel.CanManagePhoto);

            gateway.AccountId = accountB;
            await viewModel.RefreshAsync(CancellationToken.None);
            Assert.Null(viewModel.Photo);

            await viewModel.ReplaceCommand.ExecuteAsync();
            var replacement = Assert.IsType<BitmapImage>(viewModel.Photo);
            Assert.NotSame(firstPhoto, replacement);
            Assert.Equal(File.ReadAllBytes(selectedPath), gateway.Photos[accountB]);

            await viewModel.RemoveCommand.ExecuteAsync();
            Assert.Null(viewModel.Photo);
            Assert.False(gateway.Photos.ContainsKey(accountB));

            gateway.Photos[accountB] = CreateJpeg(0x20, 0xff, 0x10);
            await viewModel.RefreshAsync(CancellationToken.None);
            Assert.NotNull(viewModel.Photo);

            await viewModel.SignOutCommand.ExecuteAsync();
            Assert.Null(viewModel.Photo);
            Assert.Equal(DesktopAccountState.NotLinked, viewModel.Status.State);
            Assert.Null(credentials.Credential);
        }
        finally
        {
            TestDirectory.Delete(tempDirectory);
        }
    }

    [Fact]
    public async Task Rejected_photo_credential_clears_the_local_account_state()
    {
        var credentials = new SyntheticCredentialStore { Credential = NewCredential() };
        var gateway = new SyntheticAccountGateway(Guid.NewGuid()) { RejectPhotoRead = true, CanWrite = true };
        using var service = new DesktopAccountService(new SyntheticEndpointStore(), credentials, gateway);
        var viewModel = new AccountProfilePhotoViewModel(service, new SyntheticPicker(null));

        await viewModel.RefreshAsync(CancellationToken.None);

        Assert.Equal(DesktopAccountState.Revoked, viewModel.Status.State);
        Assert.False(viewModel.CanManagePhoto);
        Assert.Null(credentials.Credential);
    }

    [Fact]
    public async Task Remote_photo_is_not_upscaled_beyond_its_bounded_source_dimensions()
    {
        var accountId = Guid.NewGuid();
        var credentials = new SyntheticCredentialStore { Credential = NewCredential() };
        var gateway = new SyntheticAccountGateway(accountId) { CanWrite = true };
        gateway.Photos[accountId] = CreateJpeg(1, 10);
        using var service = new DesktopAccountService(new SyntheticEndpointStore(), credentials, gateway);
        var viewModel = new AccountProfilePhotoViewModel(service, new SyntheticPicker(null));

        await viewModel.RefreshAsync(CancellationToken.None);

        var photo = Assert.IsType<BitmapImage>(viewModel.Photo);
        Assert.Equal(1, photo.PixelWidth);
        Assert.Equal(10, photo.PixelHeight);
    }

    [Fact]
    public async Task Remote_photo_with_dimensions_outside_the_server_contract_is_rejected()
    {
        var accountId = Guid.NewGuid();
        var credentials = new SyntheticCredentialStore { Credential = NewCredential() };
        var gateway = new SyntheticAccountGateway(accountId) { CanWrite = true };
        gateway.Photos[accountId] = CreateJpeg(257, 1);
        using var service = new DesktopAccountService(new SyntheticEndpointStore(), credentials, gateway);
        var viewModel = new AccountProfilePhotoViewModel(service, new SyntheticPicker(null));

        await viewModel.RefreshAsync(CancellationToken.None);

        Assert.Null(viewModel.Photo);
    }

    private static DesktopAccountCredential NewCredential() => new(Guid.NewGuid(), new string('A', 43), DateTimeOffset.UtcNow.AddDays(3));

    private static byte[] CreateJpeg(byte red, byte green, byte blue)
    {
        var pixels = new[] { blue, green, red, (byte)255 };
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
        return EncodeJpeg(bitmap);
    }

    private static byte[] CreateJpeg(int width, int height)
    {
        var pixels = Enumerable.Repeat((byte)255, checked(width * height * 4)).ToArray();
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, checked(width * 4));
        return EncodeJpeg(bitmap);
    }

    private static byte[] EncodeJpeg(BitmapSource bitmap)
    {
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private sealed class SyntheticEndpointStore : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DesktopServerEndpoint?>(new(new Uri("https://cloud.example.invalid/")));
        public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class SyntheticCredentialStore : IDesktopAccountCredentialStore
    {
        public DesktopAccountCredential? Credential { get; set; }
        public Guid DeviceId { get; } = Guid.NewGuid();
        public Task<Guid> GetOrCreateDeviceIdAsync(CancellationToken cancellationToken) => Task.FromResult(DeviceId);
        public Task<DesktopAccountCredential?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Credential);
        public Task SaveAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) { Credential = credential; return Task.CompletedTask; }
        public Task ClearCredentialAsync(CancellationToken cancellationToken) { Credential = null; return Task.CompletedTask; }
    }

    private sealed class SyntheticAccountGateway(Guid accountId) : IDesktopAccountGateway, IDesktopAccountProfilePhotoGateway
    {
        public Guid AccountId { get; set; } = accountId;
        public bool CanWrite { get; set; }
        public bool RejectPhotoRead { get; init; }
        public Dictionary<Guid, byte[]> Photos { get; } = [];
        public Task<DesktopAccountCredential> LinkAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken) =>
            Task.FromResult(new DesktopAccountCredential(deviceId, new string('B', 43), DateTimeOffset.UtcNow.AddDays(3)));
        public Task<DesktopAccountCredential> LinkWithProfilePhotoWriteAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken) =>
            Task.FromResult(new DesktopAccountCredential(deviceId, new string('C', 43), DateTimeOffset.UtcNow.AddDays(3)));
        public Task<DesktopFamilySnapshot> GetFamilyAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) =>
            Task.FromException<DesktopFamilySnapshot>(new NotSupportedException());
        public Task<DesktopAccountProfile> GetProfileAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) =>
            Task.FromResult(new DesktopAccountProfile(AccountId, credential.DeviceId, "Synthetic", "synthetic@example.invalid", true,
                "Synthetic device", DateTimeOffset.UtcNow, credential.ExpiresUtc, CanWrite));
        public Task<byte[]?> GetProfilePhotoAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) =>
            RejectPhotoRead ? Task.FromException<byte[]?>(new AccountCredentialRejectedException())
                : Task.FromResult(Photos.TryGetValue(AccountId, out var photo) ? photo.ToArray() : null);
        public Task ReplaceProfilePhotoAsync(DesktopAccountCredential credential, byte[] image, CancellationToken cancellationToken)
        {
            Photos[AccountId] = image.ToArray();
            return Task.CompletedTask;
        }
        public Task RemoveProfilePhotoAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
        {
            Photos.Remove(AccountId);
            return Task.CompletedTask;
        }
        public Task RevokeAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class SyntheticPicker(string? path) : IDocumentFilePicker
    {
        public string? PickToImport(string title) => null;
        public string? PickProfilePhoto() => path;
        public string? PickExportDestination(string suggestedName) => null;
    }
}
