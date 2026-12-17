// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using PocketVault.Web;

namespace PocketVault.Web.IntegrationTests;

public sealed class HomologationDataProtectionTests
{
    [Fact]
    public void Testing_environment_uses_ephemeral_data_protection_keys()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        var provider = factory.Services.GetRequiredService<IDataProtectionProvider>();
        var ephemeral = Assert.IsType<EphemeralDataProtectionProvider>(provider);
        var protector = ephemeral.CreateProtector("PocketVault.Homologation");

        Assert.Equal("synthetic", protector.Unprotect(protector.Protect("synthetic")));
    }
}
