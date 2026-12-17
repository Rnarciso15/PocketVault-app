// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Num host Development o Program carrega user-secrets do computador do programador. O isolamento tem de fixar, por
/// variável de ambiente (a única via que chega antes das leituras ansiosas do Program e que vence os user-secrets), todas as
/// chaves PocketVault__* que mudam o comportamento — sem nunca ler os segredos.
/// </summary>
public sealed class IsolatedWebTestHostTests
{
    [Fact]
    public void Development_hosts_pin_every_secret_bearing_PocketVault_key_to_a_safe_value()
    {
        using var environment = new EnvironmentValues(IsolatedWebTestHost.DevelopmentSafeDefaults.Keys.Concat(["PocketVault__Billing__Sandbox__Enabled"]));
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder, "Development"));
        using var client = factory.CreateClient();
        var configuration = factory.Services.GetRequiredService<IConfiguration>();

        Assert.Equal("false", configuration["PocketVault:Billing:Sandbox:Enabled"]);
        Assert.Equal("false", configuration["PocketVault:Email:DeliveryEnabled"]);
        Assert.Equal("false", configuration["PocketVault:Distribution:DesktopBetaDownloadEnabled"]);
        Assert.Equal("false", configuration["PocketVault:SqlServer:AllowSchemaModificationPrivileges"]);
        Assert.Equal("Production", configuration["PocketVault:Deployment:Mode"]); // o único valor neutro do modo E2E
        foreach (var key in new[]
        {
            "PocketVault:Auth:OwnerBootstrapCode", "PocketVault:Auth:OwnerBootstrapCodeExpiresUtc",
            "PocketVault:Billing:Stripe:SecretKey", "PocketVault:Billing:Stripe:WebhookSecret", "PocketVault:Billing:Stripe:Mode",
            "PocketVault:Billing:Sandbox:SchemaTargetDatabase", "PocketVault:Licensing:Sandbox:LifetimePrivateKeyPkcs8Base64",
            "PocketVault:Licensing:Sandbox:CloudPrivateKeyPkcs8Base64", "StripeCheckout:SecretKey"
        })
            Assert.True(string.IsNullOrEmpty(configuration[key]), key);
    }

    [Fact]
    public void Explicit_environment_values_are_never_overwritten_by_the_safe_defaults()
    {
        string[] smtp = ["PocketVault__Email__Host", "PocketVault__Email__Username", "PocketVault__Email__Password", "PocketVault__Email__From"];
        using var environment = new EnvironmentValues(IsolatedWebTestHost.DevelopmentSafeDefaults.Keys.Concat(smtp));
        Environment.SetEnvironmentVariable("PocketVault__Email__DeliveryEnabled", "true");
        // Com a entrega ligada o arranque exige SMTP válido (fail-closed): valores sintéticos, nada é enviado.
        Environment.SetEnvironmentVariable("PocketVault__Email__Host", "mail2516.mailasp.net");
        Environment.SetEnvironmentVariable("PocketVault__Email__Username", "synthetic@pocketvault.pt");
        Environment.SetEnvironmentVariable("PocketVault__Email__From", "synthetic@pocketvault.pt");
        Environment.SetEnvironmentVariable("PocketVault__Email__Password", "synthetic-only-password");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder, "Development"));
        using var client = factory.CreateClient();

        Assert.Equal("true", factory.Services.GetRequiredService<IConfiguration>()["PocketVault:Email:DeliveryEnabled"]);
    }

    [Fact]
    public void Non_development_hosts_do_not_receive_the_development_defaults()
    {
        using var environment = new EnvironmentValues(IsolatedWebTestHost.DevelopmentSafeDefaults.Keys);
        IsolatedWebTestHost.ApplyEnvironmentDefaults("Testing");

        Assert.Null(Environment.GetEnvironmentVariable("PocketVault__Email__DeliveryEnabled"));
    }

    /// <summary>Guarda e restaura as variáveis de ambiente tocadas, para não vazar entre testes.</summary>
    private sealed class EnvironmentValues : IDisposable
    {
        private readonly Dictionary<string, string?> _saved;

        public EnvironmentValues(IEnumerable<string> names)
        {
            _saved = names.Distinct().ToDictionary(name => name, Environment.GetEnvironmentVariable);
            foreach (var name in _saved.Keys) Environment.SetEnvironmentVariable(name, null);
        }

        public void Dispose()
        {
            foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value);
        }
    }
}
