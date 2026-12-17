// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.WebBackup.Acquisition;

namespace PocketVault.WebBackup.Tests.Acquisition;

public sealed class SftpHostKeyPinTests
{
    [Fact]
    public void Accepts_only_the_pinned_SHA256_host_key()
    {
        var hostKey = "synthetic ssh host key"u8.ToArray();
        var fingerprint = SftpHostKeyPin.Format(hostKey);

        Assert.True(SftpHostKeyPin.Matches(hostKey, fingerprint));
        Assert.False(SftpHostKeyPin.Matches(hostKey, SftpHostKeyPin.Format("different synthetic key"u8.ToArray())));
        Assert.False(SftpHostKeyPin.Matches(hostKey, "SHA256:invalid"));
    }

    [Fact]
    public void Fingerprint_uses_the_SHA256_digest_without_padding()
    {
        var hostKey = "synthetic ssh host key"u8.ToArray();
        var expected = "SHA256:" + Convert.ToBase64String(SHA256.HashData(hostKey)).TrimEnd('=');

        Assert.Equal(expected, SftpHostKeyPin.Format(hostKey));
    }
}
