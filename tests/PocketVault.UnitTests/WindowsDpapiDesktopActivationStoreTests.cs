// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Accounts;
using PocketVault.Infrastructure.Accounts;

namespace PocketVault.UnitTests;

public sealed class WindowsDpapiDesktopActivationStoreTests
{
    [Fact]
    public async Task Activation_is_protected_on_disk_survives_a_new_instance_and_can_be_cleared()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PocketVault-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "activation.bin");
        var record = new DesktopActivationRecord(Guid.NewGuid(), Guid.NewGuid(),
            DateTimeOffset.Parse("2026-11-17T10:00:00Z"), DateTimeOffset.Parse("2026-11-17T11:00:00Z"));
        try
        {
            Assert.Null(await new WindowsDpapiDesktopActivationStore(path).LoadAsync(CancellationToken.None));
            await new WindowsDpapiDesktopActivationStore(path).SaveAsync(record, CancellationToken.None);

            Assert.DoesNotContain(record.AccountId.ToString(), await File.ReadAllTextAsync(path));
            Assert.Equal(record, await new WindowsDpapiDesktopActivationStore(path).LoadAsync(CancellationToken.None));

            await new WindowsDpapiDesktopActivationStore(path).ClearAsync(CancellationToken.None);
            Assert.Null(await new WindowsDpapiDesktopActivationStore(path).LoadAsync(CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(directory)) TestDirectory.Delete(directory);
        }
    }

    [Fact]
    public async Task A_tampered_or_plain_text_file_counts_as_not_activated()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PocketVault-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "activation.bin");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, "{\"AccountId\":\"" + Guid.NewGuid() + "\"}");

            Assert.Null(await new WindowsDpapiDesktopActivationStore(path).LoadAsync(CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(directory)) TestDirectory.Delete(directory);
        }
    }

    [Fact]
    public async Task An_invalid_record_is_refused_before_touching_the_disk()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PocketVault-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "activation.bin");
        var now = DateTimeOffset.Parse("2026-11-17T10:00:00Z");

        await Assert.ThrowsAsync<ArgumentException>(() => new WindowsDpapiDesktopActivationStore(path)
            .SaveAsync(new(Guid.Empty, Guid.NewGuid(), now, now), CancellationToken.None));
        Assert.False(File.Exists(path));
    }
}
