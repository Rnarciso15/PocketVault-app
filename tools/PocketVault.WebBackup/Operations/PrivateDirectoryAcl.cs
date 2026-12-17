// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.Versioning;

namespace PocketVault.WebBackup.Operations;

public static class PrivateDirectoryAcl
{
    public static void RestrictToCurrentUserAndSystem(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Private backup staging ACLs are supported on Windows only.");
        RestrictWindowsDirectory(directory);
    }

    [SupportedOSPlatform("windows")]
    private static void RestrictWindowsDirectory(string directory)
    {
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        Directory.CreateDirectory(directory);
        var currentUserSid = WindowsIdentity.GetCurrent().User
            ?? throw new UnauthorizedAccessException("The current Windows user identity is unavailable.");
        var security = new DirectorySecurity();
        security.SetOwner(currentUserSid);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(currentUserSid, FileSystemRights.FullControl, inheritance,
            PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(systemSid, FileSystemRights.FullControl, inheritance,
            PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(Path.GetFullPath(directory)).SetAccessControl(security);

        var applied = new DirectoryInfo(Path.GetFullPath(directory)).GetAccessControl(AccessControlSections.Access);
        if (!applied.AreAccessRulesProtected)
            throw new UnauthorizedAccessException("The staging directory ACL could not be protected from inherited access.");
        var rules = applied.GetAccessRules(includeExplicit: true, includeInherited: false, targetType: typeof(SecurityIdentifier))
            .OfType<FileSystemAccessRule>().ToArray();
        var allowedSids = rules.Where(rule => rule.AccessControlType == AccessControlType.Allow)
            .Select(rule => rule.IdentityReference.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (allowedSids.Count != 2 || !allowedSids.Contains(currentUserSid.Value) || !allowedSids.Contains(systemSid.Value)
            || rules.Any(rule => rule.AccessControlType == AccessControlType.Deny))
            throw new UnauthorizedAccessException("The staging directory ACL does not match the required private principals.");
    }
}
