// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using PocketVault.Web.Billing;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Registo público fechado por omissão; abre só com configuração explícita e SQL configurado (decisão do proprietário).</summary>
public sealed class AcademicRegistrationSettingTests
{
    private static IConfiguration Config(bool prerequisites, string? explicitValue)
    {
        var values = new Dictionary<string, string?>();
        if (prerequisites)
        {
            values["ConnectionStrings:PocketVaultAuth"] = "Server=synthetic;Database=synthetic;";
        }
        if (explicitValue is not null) values[AcademicRegistrationSetting.Key] = explicitValue;
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Synthetic";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    public void Registration_is_closed_by_default_even_when_sql_exists() =>
        Assert.False(AcademicRegistrationSetting.IsEnabled(Config(true, null), new Env("Testing")));

    [Fact]
    public void An_explicit_true_with_sql_opens_registration() =>
        Assert.True(AcademicRegistrationSetting.IsEnabled(Config(true, "true"), new Env("Testing")));

    [Fact]
    public void Registration_stays_closed_without_the_prerequisites_and_is_not_reported_as_explicit()
    {
        var configuration = Config(false, null);
        Assert.False(AcademicRegistrationSetting.IsEnabled(configuration, new Env("Testing")));
        Assert.False(AcademicRegistrationSetting.IsExplicitlyEnabled(configuration));
    }

    [Fact]
    public void An_explicit_false_closes_registration_even_with_the_prerequisites() =>
        Assert.False(AcademicRegistrationSetting.IsEnabled(Config(true, "false"), new Env("Testing")));

    [Fact]
    public void An_explicit_true_is_reported_so_startup_can_refuse_missing_prerequisites()
    {
        var configuration = Config(false, "true");
        Assert.True(AcademicRegistrationSetting.IsExplicitlyEnabled(configuration));
        Assert.False(AcademicRegistrationSetting.PrerequisitesPresent(configuration, new Env("Testing")));
    }

    [Fact]
    public void Production_without_an_explicit_opening_stays_closed() =>
        Assert.False(AcademicRegistrationSetting.IsEnabled(Config(true, null), new Env("Production")));
}
