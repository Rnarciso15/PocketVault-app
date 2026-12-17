// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using MailKit.Net.Smtp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Hosting;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.IntegrationTests;

public sealed class EmailStartupPolicyTests
{
    private const string SyntheticPassword = "synthetic-only-secret-value";

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "PocketVault.Web";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static Dictionary<string, string?> ValidEmail(bool delivery) => new()
    {
        ["PocketVault:Email:Host"] = MonsterAspSmtpOptions.RequiredHost,
        ["PocketVault:Email:Port"] = "587",
        ["PocketVault:Email:Username"] = "notifications@pocketvault.pt",
        ["PocketVault:Email:Password"] = SyntheticPassword,
        ["PocketVault:Email:From"] = "notifications@pocketvault.pt",
        ["PocketVault:Email:ReplyTo"] = "support@pocketvault.pt",
        ["PocketVault:Email:DeliveryEnabled"] = delivery ? "true" : "false"
    };

    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static InvalidOperationException Fails(Dictionary<string, string?> values, string environment)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => EmailStartupPolicy.EnsureConfigured(Config(values), new Env(environment)));
        // Mensagens com nomes de opções; nunca valores nem o segredo.
        Assert.DoesNotContain(SyntheticPassword, failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("mailasp", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("notifications@", failure.Message, StringComparison.OrdinalIgnoreCase);
        return failure;
    }

    [Fact]
    public void Production_without_any_email_configuration_refuses_to_start_and_names_the_options()
    {
        var failure = Fails([], Environments.Production);
        Assert.Contains("PocketVault__Email__Host", failure.Message);
        Assert.Contains("PocketVault__Email__Password", failure.Message);
    }

    [Theory]
    [InlineData("Host", "smtp.example.test")]
    [InlineData("Port", "25")]
    [InlineData("Username", "")]
    [InlineData("Password", "")]
    [InlineData("From", "someone@pocketvault.pt")]
    [InlineData("ReplyTo", "not an address")]
    [InlineData("FeedbackRecipient", "not an address")]
    [InlineData("DisplayName", "PocketVault\r\nBcc: attacker@example.test")]
    [InlineData("PublicOrigin", "http://pocketvault.pt")]
    [InlineData("PublicOrigin", "https://example.test")]
    [InlineData("TimeoutSeconds", "1")]
    [InlineData("TimeoutSeconds", "600")]
    public void Production_refuses_each_invalid_email_option(string option, string value)
    {
        var values = ValidEmail(delivery: true);
        values["PocketVault:Email:" + option] = value;
        Assert.Contains("PocketVault__Email__" + option, Fails(values, Environments.Production).Message);
    }

    [Fact]
    public void Production_with_a_valid_email_configuration_and_delivery_starts()
    {
        var values = ValidEmail(delivery: true);
        values["PocketVault:Email:DisplayName"] = "PocketVault";
        values["PocketVault:Email:FeedbackRecipient"] = "support@pocketvault.pt";
        EmailStartupPolicy.EnsureConfigured(Config(values), new Env(Environments.Production));
    }

    [Fact]
    public void Delivery_enabled_in_any_environment_requires_a_valid_configuration()
    {
        Fails(new() { ["PocketVault:Email:DeliveryEnabled"] = "true" }, Environments.Development);
        Fails(new() { ["PocketVault:Email:DeliveryEnabled"] = "true" }, "Testing");
    }

    [Fact]
    public void Explicit_public_registration_requires_a_valid_email_configuration_outside_production_too()
    {
        Fails(new() { ["PocketVault:Academic:PublicRegistrationEnabled"] = "true" }, Environments.Development);
    }

    [Fact]
    public void Production_academic_registration_open_with_delivery_off_refuses_to_start()
    {
        var values = ValidEmail(delivery: false);
        values["PocketVault:Deployment:Mode"] = "Academic";
        values["PocketVault:Academic:PublicRegistrationEnabled"] = "true";
        values["ConnectionStrings:PocketVaultAuth"] = "Server=synthetic;Database=synthetic";
        var failure = Fails(values, Environments.Production);
        Assert.Contains("DeliveryEnabled", failure.Message);
        // Fechar o registo (o estado por omissão) é uma saída válida (a entrega fica desligada até ao teste de SPF/DKIM/DMARC).
        values["PocketVault:Academic:PublicRegistrationEnabled"] = "false";
        EmailStartupPolicy.EnsureConfigured(Config(values), new Env(Environments.Production));
    }

    [Fact]
    public void Development_and_testing_without_delivery_do_not_require_email()
    {
        EmailStartupPolicy.EnsureConfigured(Config([]), new Env(Environments.Development));
        EmailStartupPolicy.EnsureConfigured(Config([]), new Env("Testing"));
    }

    [Fact]
    public void The_sender_never_disables_certificate_validation()
    {
        var settings = new MonsterAspSmtpOptions { TimeoutSeconds = 10 };
        using var client = MailKitEmailSender.CreateClient(settings);
        Assert.Null(client.ServerCertificateValidationCallback);
        Assert.True(client.CheckCertificateRevocation);
        Assert.Equal(10_000, client.Timeout);
        Assert.Equal(System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13, client.SslProtocols);
    }

    [Fact]
    public async Task An_invalid_configuration_never_reaches_the_network_and_does_not_leak_the_secret()
    {
        var sender = new MailKitEmailSender(Microsoft.Extensions.Options.Options.Create(new MonsterAspSmtpOptions { Password = SyntheticPassword }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MailKitEmailSender>.Instance);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync(new TransactionalEmail("synthetic@example.invalid", "S", "T", "<p>T</p>"), CancellationToken.None));
        Assert.DoesNotContain(SyntheticPassword, failure.Message, StringComparison.Ordinal);
        Assert.Contains("Host", failure.Message);
    }

    [Fact]
    public void The_display_name_is_used_without_allowing_header_injection()
    {
        var settings = new MonsterAspSmtpOptions
        {
            Host = MonsterAspSmtpOptions.RequiredHost, Username = "notifications@pocketvault.pt", From = "notifications@pocketvault.pt",
            Password = SyntheticPassword, DisplayName = "PocketVault"
        };
        Assert.True(settings.IsValid());
        var mail = MailKitEmailSender.BuildMessage(new TransactionalEmail("synthetic@example.invalid", "S", "T", "<p>T</p>"), settings);
        Assert.Equal("PocketVault", mail.From.Mailboxes.Single().Name);
        Assert.Equal("notifications@pocketvault.pt", mail.From.Mailboxes.Single().Address);
        settings.DisplayName = "PocketVault\r\nBcc: attacker@example.test";
        Assert.Contains(nameof(MonsterAspSmtpOptions.DisplayName), settings.Validate());
    }

    [Theory]
    [InlineData(MailKit.Net.Smtp.SmtpStatusCode.MailboxBusy, EmailDeliveryOutcome.Retryable)]
    [InlineData(MailKit.Net.Smtp.SmtpStatusCode.InsufficientStorage, EmailDeliveryOutcome.Retryable)]
    [InlineData(MailKit.Net.Smtp.SmtpStatusCode.MailboxUnavailable, EmailDeliveryOutcome.Permanent)]
    [InlineData(MailKit.Net.Smtp.SmtpStatusCode.AuthenticationRequired, EmailDeliveryOutcome.Permanent)]
    public void Temporary_smtp_replies_are_retried_and_permanent_ones_are_not(MailKit.Net.Smtp.SmtpStatusCode status, EmailDeliveryOutcome expected)
    {
        var failure = new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, status, "synthetic");
        Assert.Equal(expected, MailKitEmailSender.ClassifyFailure(failure, sendStarted: true));
    }
}
