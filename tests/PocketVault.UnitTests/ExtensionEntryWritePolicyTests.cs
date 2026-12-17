// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
namespace PocketVault.UnitTests;

public sealed class ExtensionEntryWritePolicyTests
{
    [Fact]
    public void Disabling_writes_does_not_invalidate_the_read_only_configuration()
    {
        const string extensionId = "abcdefghijklmnopabcdefghijklmnop";
        var options = new ExtensionAuthOptions { ClientId="synthetic-client", ExtensionId=extensionId,
            RedirectUris=[$"https://{extensionId}.chromiumapp.org/"], CorsOrigins=[$"chrome-extension://{extensionId}"],
            Scopes=[ExtensionAuthOptions.ReadScope,ExtensionAuthOptions.EntryWriteScope] };
        Assert.True(options.IsValid());
        Assert.True(options.AllowsScope(ExtensionAuthOptions.ReadScope));
        Assert.False(options.AllowsScope(ExtensionAuthOptions.EntryWriteScope));
        options.Scopes=[ExtensionAuthOptions.ReadScope,"vault.write"];
        Assert.False(options.IsValid());
    }

    [Fact]
    public void Write_scope_requires_both_explicit_configuration_and_review()
    {
        var options = new ExtensionAuthOptions();
        Assert.True(options.AllowsScope(ExtensionAuthOptions.ReadScope));
        Assert.False(options.AllowsScope(ExtensionAuthOptions.EntryWriteScope));
        options.EntryWritesEnabled = true;
        Assert.False(options.AllowsScope(ExtensionAuthOptions.EntryWriteScope));
        options.EntryWriteSecurityReviewApproved = true;
        Assert.True(options.AllowsScope(ExtensionAuthOptions.EntryWriteScope));
        Assert.False(options.AllowsScope("vault.write"));
        Assert.False(options.AllowsScope("vault.entries.write"));
        Assert.False(options.AllowsScope("vault.read vault.entries.write "));
    }

    [Fact]
    public void Narrow_writer_never_gains_sync_or_read_and_unknown_credentials_fail_closed()
    {
        var active = new CloudEntitlementEvaluation(CloudEntitlementStatus.Active, 150_000_000, DateTimeOffset.UtcNow);
        Assert.True(active.Allows(CloudCredentialKind.ExtensionEntryWriter, CloudRequestOperation.Write));
        Assert.False(active.Allows(CloudCredentialKind.ExtensionEntryWriter, CloudRequestOperation.Sync));
        Assert.False(active.Allows(CloudCredentialKind.ExtensionEntryWriter, CloudRequestOperation.Read));
        Assert.False(active.Allows(CloudCredentialKind.ExtensionBearer, CloudRequestOperation.Write));
        Assert.False(active.Allows((CloudCredentialKind)999, CloudRequestOperation.Write));
        Assert.False(active.Allows(CloudCredentialKind.WebCookie, (CloudRequestOperation)999));
        Assert.False((active with { Status = CloudEntitlementStatus.Expired }).Allows(CloudCredentialKind.ExtensionEntryWriter, CloudRequestOperation.Write));
    }
}
