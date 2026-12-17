// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Administration;

namespace PocketVault.UnitTests.Licensing;

public sealed class AdminSessionTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-10-11T12:00:00Z");
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(299, true)]
    [InlineData(300, false)]
    [InlineData(301, false)]
    public void Recent_mfa_has_strict_five_minute_boundary(int seconds, bool expected) =>
        Assert.Equal(expected, Session(AdminPermission.AdminRead).HasRecentMfa(At.AddSeconds(seconds)));

    [Theory]
    [InlineData(AdminPermission.AdminRead, true)]
    [InlineData(AdminPermission.CommercialPublish, false)]
    [InlineData(AdminPermission.CommercialDraftEdit, false)]
    [InlineData(AdminPermission.CustomerSupportRead, false)]
    [InlineData(AdminPermission.CustomerSupportOperate, false)]
    [InlineData(AdminPermission.AuditRead, false)]
    [InlineData((AdminPermission)0, false)]
    [InlineData((AdminPermission)64, false)]
    public void Permission_requires_explicit_grant(AdminPermission permission, bool expected) =>
        Assert.Equal(expected, Session(AdminPermission.AdminRead).HasPermission(permission));

    [Fact]
    public void Combined_permissions_require_every_requested_bit()
    {
        var session = Session(AdminPermission.AdminRead | AdminPermission.CommercialDraftEdit);
        Assert.True(session.HasPermission(AdminPermission.AdminRead | AdminPermission.CommercialDraftEdit));
        Assert.False(session.HasPermission(AdminPermission.AdminRead | AdminPermission.CommercialPublish));
    }
    private static AdminSession Session(AdminPermission permissions) => new(Guid.NewGuid(), permissions, At, At, At.AddHours(8), At);
}
