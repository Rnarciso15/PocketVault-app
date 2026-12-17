// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Web.Administration;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Auth.Onboarding;

namespace PocketVault.Web.IntegrationTests;

public sealed class AdminCustomerProjectionTests
{
    [Fact]
    public void CustomerProjectionNeverSerializesPasswordHash()
    {
        var account = new AccountIdentity(Guid.NewGuid(), "synthetic@example.test", "synthetic-hash-never-export", true, true);
        var view = AdminCustomerView.From(account, null);
        var json = JsonSerializer.Serialize(view);
        Assert.DoesNotContain(account.PasswordHash!, json);
        Assert.DoesNotContain("PasswordHash", json);
        Assert.Null(view.OnboardingActivated);
        Assert.True(view.EmailVerified);
    }

    [Fact]
    public void PendingAccountIsShownAsPending()
    {
        var id = Guid.NewGuid();
        var identity = new AccountIdentity(id, "synthetic@example.test", null, true);
        var ledger = new StoredAcademicOnboarding(AcademicOnboarding.Start(id), 0);
        var view = AdminCustomerView.From(identity, ledger);
        Assert.False(view.OnboardingActivated);
    }

    [Fact]
    public void ProjectionDoesNotExposeFamilyOrCommercialFields()
    {
        var json = JsonSerializer.Serialize(AdminCustomerView.From(new AccountIdentity(Guid.NewGuid(), "synthetic@example.test", null, true), null));
        Assert.DoesNotContain("Family", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Plan", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Rights", json, StringComparison.OrdinalIgnoreCase);
    }
}