// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.Versioning;
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup.Tests.Operations;

[SupportedOSPlatform("windows")]
public sealed class PrivateDirectoryAclTests
{
    [Fact]
    public void Temporary_directory_has_only_current_user_and_system_access()
    {
        var path = Path.Combine(Path.GetTempPath(), "pv-private-acl-" + Guid.NewGuid().ToString("N"));
        try
        {
            PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(path);
            var security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access);
            Assert.True(security.AreAccessRulesProtected);
            var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier)).OfType<FileSystemAccessRule>().ToArray();
            var identities = rules.Select(rule => rule.IdentityReference.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.Equal(2, identities.Count);
            Assert.Contains(WindowsIdentity.GetCurrent().User!.Value, identities);
            Assert.Contains(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value, identities);
            Assert.All(rules, rule => Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights));
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
}
