// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

internal sealed class AuthDbContext(DbContextOptions<AuthDbContext> options) : DbContext(options)
{
    internal DbSet<PasskeyChallengeRow> PasskeyChallenges => Set<PasskeyChallengeRow>();
    internal DbSet<AccountRow> Accounts => Set<AccountRow>();
    internal DbSet<VaultRootRow> Vaults => Set<VaultRootRow>();
    internal DbSet<VaultMembershipRow> Memberships => Set<VaultMembershipRow>();
    internal DbSet<BootstrapStateRow> Bootstrap => Set<BootstrapStateRow>();
    internal DbSet<PendingRegistrationRow> Registrations => Set<PendingRegistrationRow>();
    internal DbSet<TotpEnrollmentRow> Enrollments => Set<TotpEnrollmentRow>();
    internal DbSet<TotpCredentialRow> TotpCredentials => Set<TotpCredentialRow>();
    internal DbSet<DesktopClientRow> DesktopClients => Set<DesktopClientRow>();
    internal DbSet<ExtensionAuthTransactionRow> ExtensionTransactions => Set<ExtensionAuthTransactionRow>();
    internal DbSet<ExtensionGrantRow> ExtensionGrants => Set<ExtensionGrantRow>();
    internal DbSet<ExtensionAuthorizationCodeRow> ExtensionCodes => Set<ExtensionAuthorizationCodeRow>();
    internal DbSet<ExtensionAccessTokenRow> ExtensionTokens => Set<ExtensionAccessTokenRow>();
    internal DbSet<IdentityPasskeyRow> IdentityPasskeys => Set<IdentityPasskeyRow>();
    internal DbSet<AccountLoginChallengeRow> LoginChallenges => Set<AccountLoginChallengeRow>();
    internal DbSet<WebSessionRow> WebSessions => Set<WebSessionRow>();
    internal DbSet<AccountRecoveryCodeRow> RecoveryCodes => Set<AccountRecoveryCodeRow>();
    internal DbSet<AccountEmailProofRow> EmailProofs => Set<AccountEmailProofRow>();
    internal DbSet<AccountEmailTokenRow> EmailTokens => Set<AccountEmailTokenRow>();
    internal DbSet<EmailOutboxRow> EmailOutbox => Set<EmailOutboxRow>();
    internal DbSet<DesktopAccountDeviceRow> AccountDevices => Set<DesktopAccountDeviceRow>();
    internal DbSet<DesktopAccountAuthorizationCodeRow> AccountDeviceCodes => Set<DesktopAccountAuthorizationCodeRow>();
    internal DbSet<AccountProfilePhotoRow> ProfilePhotos => Set<AccountProfilePhotoRow>();
    internal DbSet<ExternalIdentityRow> ExternalIdentities => Set<ExternalIdentityRow>();
    internal DbSet<SharingIdentityRow> SharingIdentities => Set<SharingIdentityRow>();
    internal DbSet<AccountShareRow> AccountShares => Set<AccountShareRow>();
    internal DbSet<ShareBlockRow> ShareBlocks => Set<ShareBlockRow>();
    internal DbSet<FeedbackInvitationRow> FeedbackInvitations => Set<FeedbackInvitationRow>();
    internal DbSet<AccountInviteRow> Invites => Set<AccountInviteRow>();
    internal DbSet<BetaAccessSettingsRow> BetaSettings => Set<BetaAccessSettingsRow>();
    internal DbSet<CloudStorageUsageRow> CloudStorageUsage => Set<CloudStorageUsageRow>();
    internal DbSet<BetaAccessAuditRow> BetaAudit => Set<BetaAccessAuditRow>();
    internal DbSet<ProCloudDemoTermRow> DemoTerms => Set<ProCloudDemoTermRow>();
    internal DbSet<PocketVault.Web.Infrastructure.Auth.Onboarding.AcademicOnboardingRow> AcademicOnboardings => Set<PocketVault.Web.Infrastructure.Auth.Onboarding.AcademicOnboardingRow>();

    /// <summary>
    /// Contas (qualquer estado; o chamador filtra o estado) cujo email atual tem prova duradoura. A comparação é binária e por tamanho em bytes
    /// (<c>Latin1_General_100_BIN2</c> + <c>DATALENGTH</c>), como a regra original: a colação da base nunca decide se
    /// duas grafias do email são «o mesmo» email (sem equivalência por caixa ou acentos).
    /// </summary>
    internal IQueryable<AccountRow> AccountsWithCurrentEmailProof() => Accounts.Where(a => a.EmailNormalized != null && EmailProofs.Any(p => p.AccountId == a.AccountId
            && EF.Functions.Collate(p.EmailNormalized, "Latin1_General_100_BIN2") == EF.Functions.Collate(a.EmailNormalized, "Latin1_General_100_BIN2")
            && EF.Functions.DataLength(p.EmailNormalized) == EF.Functions.DataLength(a.EmailNormalized)));

    protected override void OnModelCreating(ModelBuilder model)
    {
        PocketVault.Web.Infrastructure.Auth.Onboarding.AcademicOnboardingDbContext.Configure(model);
        model.Entity<PocketVault.Web.Infrastructure.Auth.Onboarding.AcademicOnboardingRow>().HasOne<AccountRow>()
            .WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        var challenge = model.Entity<PasskeyChallengeRow>();
        challenge.ToTable("webauthn_challenges");
        challenge.HasKey(x => x.ChallengeId);
        challenge.Property(x => x.ChallengeId).HasColumnName("challenge_id").ValueGeneratedNever();
        challenge.Property(x => x.Challenge).HasColumnName("challenge").HasMaxLength(1024);
        challenge.Property(x => x.Purpose).HasColumnName("purpose").HasConversion<short>();
        challenge.Property(x => x.OptionsJson).HasColumnName("options_json");
        challenge.Property(x => x.AccountId).HasColumnName("account_id");
        challenge.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        challenge.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        challenge.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");

        var account = model.Entity<AccountRow>();
        account.ToTable("accounts");
        account.HasKey(x => x.AccountId);
        account.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        account.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(128);
        account.Property(x => x.Status).HasColumnName("status").HasConversion<short>();
        account.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(2048);
        account.Property(x => x.EmailNormalized).HasColumnName("email_normalized").HasMaxLength(320);
        account.Property(x => x.EmailVerified).HasColumnName("email_verified");
        account.Property(x => x.AuthRevokedUtc).HasColumnName("auth_revoked_utc");
        account.Property(x => x.DeletedUtc).HasColumnName("deleted_utc");
        // Valor da base (SYSDATETIMEOFFSET) quando o código não define a data (valor por omissão do tipo).
        account.Property(x => x.CreatedUtc).HasColumnName("created_utc").HasDefaultValueSql("SYSDATETIMEOFFSET()").ValueGeneratedOnAdd();

        // ADR-0098: convite único ao feedback. Sem FK de propósito: contas eliminadas são tombstones e a linha só guarda o hash.
        var invitation = model.Entity<FeedbackInvitationRow>();
        invitation.ToTable("feedback_invitations");
        invitation.HasKey(x => x.AccountId);
        invitation.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        invitation.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(32).IsFixedLength();
        invitation.Property(x => x.State).HasColumnName("state").HasMaxLength(8).IsUnicode(false);
        invitation.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        invitation.Property(x => x.DeclinedUtc).HasColumnName("declined_utc");

        var profilePhoto = model.Entity<AccountProfilePhotoRow>();
        profilePhoto.ToTable("account_profile_photos");
        profilePhoto.HasKey(x => x.AccountId);
        profilePhoto.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        profilePhoto.Property(x => x.PhotoData).HasColumnName("photo_data").HasColumnType("varbinary(max)");
        profilePhoto.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        // ADR-0111: identidades externas ligadas (Google); só fornecedor + `sub`, sem email nem tokens.
        var external = model.Entity<ExternalIdentityRow>();
        external.ToTable("account_external_identities");
        external.HasKey(x => new { x.Provider, x.Subject });
        external.Property(x => x.AccountId).HasColumnName("account_id");
        external.Property(x => x.Provider).HasColumnName("provider");
        external.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(255).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        external.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        external.HasIndex(x => new { x.AccountId, x.Provider }).IsUnique().HasDatabaseName("UX_account_external_identities_account_provider");
        external.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        var sharingIdentity = model.Entity<SharingIdentityRow>();
        sharingIdentity.ToTable("account_sharing_identities");
        sharingIdentity.HasKey(x => x.AccountId);
        sharingIdentity.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        sharingIdentity.Property(x => x.SigningPublic).HasColumnName("signing_public").HasColumnType("varbinary(65)");
        sharingIdentity.Property(x => x.EncapsulationPublic).HasColumnName("encapsulation_public").HasColumnType("varbinary(65)");
        sharingIdentity.Property(x => x.KeyVersion).HasColumnName("key_version");
        sharingIdentity.Property(x => x.SelfSignature).HasColumnName("self_signature").HasColumnType("varbinary(64)");
        sharingIdentity.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        sharingIdentity.Property(x => x.WrappedPrivate).HasColumnName("wrapped_private").HasColumnType("varbinary(92)");
        sharingIdentity.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        var shareBlock = model.Entity<ShareBlockRow>();
        shareBlock.ToTable("account_share_blocks");
        shareBlock.HasKey(x => new { x.BlockerAccountId, x.BlockedAccountId });
        shareBlock.Property(x => x.BlockerAccountId).HasColumnName("blocker_account_id").ValueGeneratedNever();
        shareBlock.Property(x => x.BlockedAccountId).HasColumnName("blocked_account_id").ValueGeneratedNever();
        shareBlock.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        shareBlock.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.BlockerAccountId).OnDelete(DeleteBehavior.Restrict);
        shareBlock.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.BlockedAccountId).OnDelete(DeleteBehavior.Restrict);
        var share = model.Entity<AccountShareRow>();
        share.ToTable("account_shares");
        share.HasKey(x => x.ShareId);
        share.Property(x => x.ShareId).HasColumnName("share_id").ValueGeneratedNever();
        share.Property(x => x.OwnerAccountId).HasColumnName("owner_account_id");
        share.Property(x => x.RecipientAccountId).HasColumnName("recipient_account_id");
        share.Property(x => x.ItemType).HasColumnName("item_type");
        share.Property(x => x.ItemVersion).HasColumnName("item_version");
        share.Property(x => x.Format).HasColumnName("format");
        share.Property(x => x.OwnerKeyVersion).HasColumnName("owner_key_version");
        share.Property(x => x.RecipientKeyVersion).HasColumnName("recipient_key_version");
        share.Property(x => x.Enc).HasColumnName("enc").HasColumnType("varbinary(65)");
        share.Property(x => x.WrappedItemKey).HasColumnName("wrapped_item_key").HasColumnType("varbinary(48)");
        share.Property(x => x.Nonce).HasColumnName("nonce").HasColumnType("varbinary(12)");
        share.Property(x => x.Payload).HasColumnName("payload").HasColumnType("varbinary(max)");
        share.Property(x => x.Signature).HasColumnName("signature").HasColumnType("varbinary(64)");
        share.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        share.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        share.Property(x => x.State).HasColumnName("state");
        share.Property(x => x.RevokedUtc).HasColumnName("revoked_utc");
        share.Property(x => x.AcceptedUtc).HasColumnName("accepted_utc");
        share.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.OwnerAccountId).OnDelete(DeleteBehavior.Restrict);
        share.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.RecipientAccountId).OnDelete(DeleteBehavior.Restrict);
        var vault = model.Entity<VaultRootRow>();
        vault.ToTable("vaults");
        vault.HasKey(x => x.VaultId);
        vault.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        var member = model.Entity<VaultMembershipRow>();
        member.ToTable("vault_memberships");
        member.HasKey(x => new { x.AccountId, x.VaultId });
        member.Property(x => x.AccountId).HasColumnName("account_id");
        member.Property(x => x.VaultId).HasColumnName("vault_id");
        member.Property(x => x.Role).HasColumnName("role").HasConversion<short>();
        member.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        member.HasOne<VaultRootRow>().WithMany().HasForeignKey(x => x.VaultId).OnDelete(DeleteBehavior.Restrict);
        var bootstrap = model.Entity<BootstrapStateRow>();
        bootstrap.ToTable("bootstrap_state");
        bootstrap.HasKey(x => x.Singleton);
        bootstrap.Property(x => x.Singleton).HasColumnName("singleton").ValueGeneratedNever();
        bootstrap.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        var registration = model.Entity<PendingRegistrationRow>();
        registration.ToTable("pending_account_registrations");
        registration.HasKey(x => x.RegistrationId);
        registration.Property(x => x.RegistrationId).HasColumnName("registration_id").ValueGeneratedNever();
        registration.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        registration.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        registration.Property(x => x.AccountId).HasColumnName("account_id");
        registration.Property(x => x.EmailNormalized).HasColumnName("email_normalized").HasMaxLength(320);
        registration.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(2048);
        registration.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        registration.Property(x => x.InviteId).HasColumnName("invite_id");
        registration.Property(x => x.AcademicPlan).HasColumnName("academic_plan");
        registration.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(128);

        var invite = model.Entity<AccountInviteRow>();
        invite.ToTable("account_invites");
        invite.HasKey(x => x.InviteId);
        invite.Property(x => x.InviteId).HasColumnName("invite_id").ValueGeneratedNever();
        invite.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(32);
        invite.Property(x => x.Label).HasColumnName("label").HasMaxLength(64);
        invite.Property(x => x.CreatedByAdminId).HasColumnName("created_by_admin_id");
        invite.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        invite.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        invite.Property(x => x.UsedUtc).HasColumnName("used_utc");
        invite.Property(x => x.UsedByAccountId).HasColumnName("used_by_account_id");
        invite.Property(x => x.RevokedUtc).HasColumnName("revoked_utc");
        invite.Property(x => x.RevokedByAdminId).HasColumnName("revoked_by_admin_id");
        var settings = model.Entity<BetaAccessSettingsRow>();
        settings.ToTable("beta_access_settings");
        settings.HasKey(x => x.Singleton);
        settings.Property(x => x.Singleton).HasColumnName("singleton").ValueGeneratedNever();
        settings.Property(x => x.MaxActiveAccounts).HasColumnName("max_active_accounts");
        settings.Property(x => x.MaxStorageBytes).HasColumnName("max_storage_bytes");
        settings.Property(x => x.EmergencyStop).HasColumnName("emergency_stop");
        settings.Property(x => x.UpdatedUtc).HasColumnName("updated_utc");
        settings.Property(x => x.UpdatedByAdminId).HasColumnName("updated_by_admin_id");
        var storageUsage = model.Entity<CloudStorageUsageRow>();
        storageUsage.ToTable("cloud_storage_usage");
        storageUsage.HasKey(x => x.Singleton);
        storageUsage.Property(x => x.Singleton).HasColumnName("singleton").ValueGeneratedNever();
        storageUsage.Property(x => x.UsedBytes).HasColumnName("used_bytes");
        var betaAudit = model.Entity<BetaAccessAuditRow>();
        betaAudit.ToTable("beta_access_audit", table => table.HasTrigger("trg_beta_access_audit_immutable"));
        betaAudit.HasKey(x => x.AuditId);
        betaAudit.Property(x => x.AuditId).HasColumnName("audit_id").ValueGeneratedNever();
        betaAudit.Property(x => x.AtUtc).HasColumnName("at_utc");
        betaAudit.Property(x => x.AdministratorId).HasColumnName("administrator_id");
        betaAudit.Property(x => x.Action).HasColumnName("action").HasMaxLength(40);
        betaAudit.Property(x => x.InviteId).HasColumnName("invite_id");
        betaAudit.Property(x => x.Detail).HasColumnName("detail").HasMaxLength(200);
        betaAudit.Property(x => x.CorrelationId).HasColumnName("correlation_id");
        var demoTerm = model.Entity<ProCloudDemoTermRow>();
        demoTerm.ToTable("pro_cloud_demo_terms");
        demoTerm.HasKey(x => x.AccountId);
        demoTerm.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        demoTerm.Property(x => x.StartedUtc).HasColumnName("started_utc");
        demoTerm.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        demoTerm.Property(x => x.Renewals).HasColumnName("renewals");
        demoTerm.Property(x => x.UpdatedUtc).HasColumnName("updated_utc");
        demoTerm.Property(x => x.UpdatedByAdminId).HasColumnName("updated_by_admin_id");
        var enrollment = model.Entity<TotpEnrollmentRow>();
        enrollment.ToTable("totp_enrollments");
        enrollment.HasKey(x => x.EnrollmentId);
        enrollment.Property(x => x.EnrollmentId).HasColumnName("enrollment_id").ValueGeneratedNever();
        enrollment.Property(x => x.AccountId).HasColumnName("account_id");
        enrollment.Property(x => x.RegistrationId).HasColumnName("registration_id");
        enrollment.Property(x => x.SecretProtected).HasColumnName("secret_protected").HasMaxLength(1024);
        enrollment.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        enrollment.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        enrollment.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        enrollment.HasOne<PendingRegistrationRow>().WithMany().HasForeignKey(x => x.RegistrationId).OnDelete(DeleteBehavior.Restrict);
        var credential = model.Entity<TotpCredentialRow>();
        credential.ToTable("totp_credentials");
        credential.HasKey(x => x.AccountId);
        credential.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        credential.Property(x => x.SecretProtected).HasColumnName("secret_protected").HasMaxLength(1024);
        credential.Property(x => x.ConfirmedUtc).HasColumnName("confirmed_utc");
        credential.Property(x => x.LastStep).HasColumnName("last_step");
        credential.Property(x => x.FailedAttempts).HasColumnName("failed_attempts");
        credential.Property(x => x.LockedUntil).HasColumnName("locked_until");
        credential.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        var desktop = model.Entity<DesktopClientRow>();
        desktop.ToTable("desktop_clients");
        desktop.HasKey(x => x.ClientId);
        desktop.Property(x => x.ClientId).HasColumnName("client_id").ValueGeneratedNever();
        desktop.Property(x => x.AccountId).HasColumnName("account_id");
        desktop.Property(x => x.VaultId).HasColumnName("vault_id");
        desktop.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(128);
        desktop.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(32);
        desktop.HasIndex(x => x.TokenHash).IsUnique();
        desktop.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        desktop.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        desktop.Property(x => x.RevokedUtc).HasColumnName("revoked_utc");
        desktop.Property(x => x.AccountDeviceId).HasColumnName("account_device_id");
        desktop.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        desktop.HasOne<VaultRootRow>().WithMany().HasForeignKey(x => x.VaultId).OnDelete(DeleteBehavior.Restrict);

        var transaction = model.Entity<ExtensionAuthTransactionRow>();
        transaction.ToTable("extension_auth_transactions");
        transaction.HasKey(x => x.TransactionId);
        transaction.Property(x => x.TransactionId).HasColumnName("transaction_id").ValueGeneratedNever();
        transaction.Property(x => x.ClientId).HasColumnName("client_id").HasMaxLength(128);
        transaction.Property(x => x.RedirectUri).HasColumnName("redirect_uri").HasMaxLength(2048);
        transaction.Property(x => x.State).HasColumnName("state").HasMaxLength(512);
        transaction.Property(x => x.Challenge).HasColumnName("challenge").HasMaxLength(256);
        transaction.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(512);
        transaction.Property(x => x.AccountId).HasColumnName("account_id");
        transaction.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        transaction.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        transaction.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        var grant = model.Entity<ExtensionGrantRow>();
        grant.ToTable("extension_grants");
        grant.HasKey(x => x.GrantId);
        grant.Property(x => x.GrantId).HasColumnName("grant_id").ValueGeneratedNever();
        grant.Property(x => x.AccountId).HasColumnName("account_id");
        grant.Property(x => x.ClientId).HasColumnName("client_id").HasMaxLength(128);
        grant.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(512);
        grant.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        grant.Property(x => x.RevokedUtc).HasColumnName("revoked_utc");
        grant.Property(x => x.Incarnation).HasColumnName("incarnation").ValueGeneratedNever();
        grant.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        var code = model.Entity<ExtensionAuthorizationCodeRow>();
        code.ToTable("extension_authorization_codes");
        code.HasKey(x => x.CodeHash);
        code.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(32).ValueGeneratedNever();
        code.Property(x => x.GrantId).HasColumnName("grant_id");
        code.Property(x => x.ClientId).HasColumnName("client_id").HasMaxLength(128);
        code.Property(x => x.RedirectUri).HasColumnName("redirect_uri").HasMaxLength(2048);
        code.Property(x => x.Challenge).HasColumnName("challenge").HasMaxLength(256);
        code.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(512);
        code.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        code.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        code.Property(x => x.Incarnation).HasColumnName("incarnation");
        code.HasOne<ExtensionGrantRow>().WithMany().HasForeignKey(x => x.GrantId).OnDelete(DeleteBehavior.Restrict);
        var token = model.Entity<ExtensionAccessTokenRow>();
        token.ToTable("extension_access_tokens");
        token.HasKey(x => x.TokenHash);
        token.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(32).ValueGeneratedNever();
        token.Property(x => x.GrantId).HasColumnName("grant_id");
        token.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        token.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        token.Property(x => x.RevokedUtc).HasColumnName("revoked_utc");
        token.Property(x => x.Incarnation).HasColumnName("incarnation");
        token.HasOne<ExtensionGrantRow>().WithMany().HasForeignKey(x => x.GrantId).OnDelete(DeleteBehavior.Restrict);

        var passkey = model.Entity<IdentityPasskeyRow>();
        passkey.ToTable("passkey_credentials");
        passkey.HasKey(x => x.CredentialId);
        passkey.Property(x => x.CredentialId).HasColumnName("credential_id").HasMaxLength(1024).ValueGeneratedNever();
        passkey.Property(x => x.AccountId).HasColumnName("account_id");
        passkey.Property(x => x.PublicKey).HasColumnName("public_key");
        passkey.Property(x => x.UserHandle).HasColumnName("user_handle").HasMaxLength(128);
        passkey.Property(x => x.SignCount).HasColumnName("sign_count");
        passkey.Property(x => x.CredentialType).HasColumnName("credential_type").HasMaxLength(64);
        passkey.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        passkey.Property(x => x.IdentityJson).HasColumnName("identity_passkey_json");
        passkey.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

        var login = model.Entity<AccountLoginChallengeRow>();
        login.ToTable("account_login_challenges");
        login.HasKey(x => x.ChallengeId);
        login.Property(x => x.ChallengeId).HasColumnName("challenge_id").ValueGeneratedNever();
        login.Property(x => x.AccountId).HasColumnName("account_id");
        login.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        login.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        login.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        login.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

        var session = model.Entity<WebSessionRow>();
        session.ToTable("web_sessions");
        session.HasKey(x => x.TokenHash);
        session.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(32).ValueGeneratedNever();
        session.Property(x => x.AccountId).HasColumnName("account_id");
        session.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        session.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        session.Property(x => x.RevokedUtc).HasColumnName("revoked_utc");

        var recovery = model.Entity<AccountRecoveryCodeRow>();
        recovery.ToTable("account_recovery_codes");
        recovery.HasKey(x => new { x.AccountId, x.CodeHash });
        recovery.Property(x => x.AccountId).HasColumnName("account_id");
        recovery.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(32);
        recovery.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        recovery.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        recovery.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

        var proof = model.Entity<AccountEmailProofRow>();
        proof.ToTable("account_email_proofs");
        proof.HasKey(x => x.AccountId);
        proof.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        proof.Property(x => x.EmailNormalized).HasColumnName("email_normalized").HasMaxLength(320);
        proof.Property(x => x.VerificationEventId).HasColumnName("verification_event_id");
        proof.Property(x => x.Method).HasColumnName("method").HasMaxLength(16).IsUnicode(false);
        proof.Property(x => x.ConfirmedUtc).HasColumnName("confirmed_utc");
        proof.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

        var emailToken = model.Entity<AccountEmailTokenRow>();
        emailToken.ToTable("account_email_tokens");
        emailToken.HasKey(x => x.TokenHash);
        emailToken.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(32).ValueGeneratedNever();
        emailToken.Property(x => x.AccountId).HasColumnName("account_id");
        emailToken.Property(x => x.Purpose).HasColumnName("purpose").HasMaxLength(16).IsUnicode(false);
        emailToken.Property(x => x.EmailAtIssue).HasColumnName("email_at_issue").HasMaxLength(320);
        emailToken.Property(x => x.TargetEmail).HasColumnName("target_email").HasMaxLength(320);
        emailToken.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        emailToken.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        emailToken.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        emailToken.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

        var outbox = model.Entity<EmailOutboxRow>();
        outbox.ToTable("transactional_email_outbox");
        outbox.HasKey(x => x.MessageId);
        outbox.Property(x => x.MessageId).HasColumnName("message_id").ValueGeneratedNever();
        outbox.Property(x => x.AccountId).HasColumnName("account_id");
        outbox.Property(x => x.Payload).HasColumnName("payload");
        outbox.Property(x => x.State).HasColumnName("state").HasMaxLength(16).IsUnicode(false);
        outbox.Property(x => x.Attempts).HasColumnName("attempts");
        outbox.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        outbox.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        outbox.Property(x => x.NextAttemptUtc).HasColumnName("next_attempt_utc");
        outbox.Property(x => x.LeaseId).HasColumnName("lease_id");
        outbox.Property(x => x.LeaseUntilUtc).HasColumnName("lease_until_utc");
        outbox.Property(x => x.CompletedUtc).HasColumnName("completed_utc");
        outbox.Property(x => x.FailureCode).HasColumnName("failure_code").HasMaxLength(32).IsUnicode(false);

        var device = model.Entity<DesktopAccountDeviceRow>();
        device.ToTable("desktop_account_devices");
        device.HasKey(x => new { x.AccountId, x.DeviceId });
        device.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        device.Property(x => x.DeviceId).HasColumnName("device_id").ValueGeneratedNever();
        device.Property(x => x.DeviceName).HasColumnName("device_name").HasMaxLength(128);
        device.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(512);
        device.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(32);
        device.HasIndex(x => x.TokenHash).IsUnique();
        device.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        device.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        device.Property(x => x.RevokedUtc).HasColumnName("revoked_utc");
        device.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

        var deviceCode = model.Entity<DesktopAccountAuthorizationCodeRow>();
        deviceCode.ToTable("desktop_account_authorization_codes");
        deviceCode.HasKey(x => x.CodeHash);
        deviceCode.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(32).ValueGeneratedNever();
        deviceCode.Property(x => x.AccountId).HasColumnName("account_id");
        deviceCode.Property(x => x.ClientId).HasColumnName("client_id").HasMaxLength(128);
        deviceCode.Property(x => x.RedirectUri).HasColumnName("redirect_uri").HasMaxLength(512);
        deviceCode.Property(x => x.State).HasColumnName("state").HasMaxLength(128);
        deviceCode.Property(x => x.Challenge).HasColumnName("challenge").HasMaxLength(43).IsUnicode(false);
        deviceCode.Property(x => x.DeviceId).HasColumnName("device_id");
        deviceCode.Property(x => x.DeviceName).HasColumnName("device_name").HasMaxLength(128);
        deviceCode.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(512);
        deviceCode.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        deviceCode.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        deviceCode.Property(x => x.ConsumedUtc).HasColumnName("consumed_utc");
        deviceCode.HasOne<AccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AccountRow
{
    public Guid AccountId { get; set; }
    public string DisplayName { get; set; } = "";
    public AccountStatus Status { get; set; }
    public string? PasswordHash { get; set; }
    public string? EmailNormalized { get; set; }
    public bool EmailVerified { get; set; }
    public DateTimeOffset? AuthRevokedUtc { get; set; }
    public DateTimeOffset? DeletedUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}

/// <summary>
/// Conta que conta para o teto (ADR-0091 adenda (iii)): ativa e com o email verificado. Contas por verificar não ocupam vaga,
/// para que registos que nunca provam o email não esgotem o teto nem o tornem sondável.
/// </summary>
internal static class AccountCeilingQueries
{
    public static IQueryable<AccountRow> CountedAgainstCeiling(this IQueryable<AccountRow> accounts) =>
        accounts.Where(x => x.Status == AccountStatus.Active && x.EmailVerified);

    /// <summary>
    /// Conta por verificar (ADR-0091 adenda 2026-11-18): ativa, não eliminada e com o email por provar. Tem teto próprio
    /// (<c>PocketVault:Accounts:MaxUnverifiedAccounts</c>), independente do das verificadas.
    /// </summary>
    public static IQueryable<AccountRow> AwaitingVerification(this IQueryable<AccountRow> accounts) =>
        accounts.Where(x => x.Status == AccountStatus.Active && !x.EmailVerified && x.DeletedUtc == null);
}

internal sealed class VaultMembershipRow
{
    public Guid AccountId { get; set; }
    public Guid VaultId { get; set; }
    public VaultRole Role { get; set; }
}
internal sealed class BootstrapStateRow
{
    public bool Singleton { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
}
internal sealed class PendingRegistrationRow
{
    public int? AcademicPlan { get; set; }
    public Guid RegistrationId { get; set; }
    public Guid AccountId { get; set; }
    public string EmailNormalized { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
    public Guid? InviteId { get; set; }
    public string? DisplayName { get; set; }
}
internal sealed class AccountInviteRow
{
    public Guid InviteId { get; set; }
    public byte[] CodeHash { get; set; } = [];
    public string? Label { get; set; }
    public Guid CreatedByAdminId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? UsedUtc { get; set; }
    public Guid? UsedByAccountId { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
    public Guid? RevokedByAdminId { get; set; }
}
internal sealed class BetaAccessSettingsRow
{
    public bool Singleton { get; set; } = true;
    public int MaxActiveAccounts { get; set; }
    public long MaxStorageBytes { get; set; }
    public bool EmergencyStop { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public Guid? UpdatedByAdminId { get; set; }
}
internal sealed class CloudStorageUsageRow
{
    public bool Singleton { get; set; } = true;
    public long? UsedBytes { get; set; }
}
internal sealed class BetaAccessAuditRow
{
    public Guid AuditId { get; set; }
    public DateTimeOffset AtUtc { get; set; }
    public Guid? AdministratorId { get; set; }
    public string Action { get; set; } = "";
    public Guid? InviteId { get; set; }
    public string? Detail { get; set; }
    public Guid CorrelationId { get; set; }
}
internal sealed class ProCloudDemoTermRow
{
    public Guid AccountId { get; set; }
    public DateTimeOffset StartedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public int Renewals { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public Guid? UpdatedByAdminId { get; set; }
}
internal sealed class TotpEnrollmentRow
{
    public Guid EnrollmentId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? RegistrationId { get; set; }
    public byte[] SecretProtected { get; set; } = [];
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
}
internal sealed class TotpCredentialRow
{
    public Guid AccountId { get; set; }
    public byte[] SecretProtected { get; set; } = [];
    public DateTimeOffset ConfirmedUtc { get; set; }
    public long LastStep { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
}
internal sealed class DesktopClientRow
{
    public Guid ClientId { get; set; }
    public Guid AccountId { get; set; }
    public Guid VaultId { get; set; }
    public string DisplayName { get; set; } = "";
    public byte[] TokenHash { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
    public Guid? AccountDeviceId { get; set; }
}
internal sealed class ExtensionAuthTransactionRow
{
    public Guid TransactionId { get; set; }
    public string ClientId { get; set; } = "";
    public string RedirectUri { get; set; } = "";
    public string State { get; set; } = "";
    public string Challenge { get; set; } = "";
    public string Scope { get; set; } = "";
    public Guid? AccountId { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
}
internal sealed class ExtensionGrantRow
{
    public Guid GrantId { get; set; }
    public Guid AccountId { get; set; }
    public string ClientId { get; set; } = "";
    public string Scope { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
    public Guid Incarnation { get; set; }
}
internal sealed class ExtensionAuthorizationCodeRow
{
    public byte[] CodeHash { get; set; } = [];
    public Guid GrantId { get; set; }
    public string ClientId { get; set; } = "";
    public string RedirectUri { get; set; } = "";
    public string Challenge { get; set; } = "";
    public string Scope { get; set; } = "";
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
    public Guid Incarnation { get; set; }
}
internal sealed class ExtensionAccessTokenRow
{
    public byte[] TokenHash { get; set; } = [];
    public Guid GrantId { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
    public Guid Incarnation { get; set; }
}

internal sealed class PasskeyChallengeRow
{
    public Guid ChallengeId { get; set; }
    public byte[] Challenge { get; set; } = [];
    public PasskeyCeremonyPurpose Purpose { get; set; }
    public string OptionsJson { get; set; } = "";
    public Guid? AccountId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
}

internal sealed class IdentityPasskeyRow
{
    public byte[] CredentialId { get; set; } = [];
    public Guid AccountId { get; set; }
    public byte[] PublicKey { get; set; } = [];
    public byte[] UserHandle { get; set; } = [];
    public long SignCount { get; set; }
    public string CredentialType { get; set; } = "public-key";
    public DateTimeOffset CreatedUtc { get; set; }
    public string? IdentityJson { get; set; }
}
internal sealed class AccountLoginChallengeRow
{
    public Guid ChallengeId { get; set; }
    public Guid AccountId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
}
internal sealed class WebSessionRow
{
    public byte[] TokenHash { get; set; } = [];
    public Guid AccountId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
}
internal sealed class AccountRecoveryCodeRow
{
    public Guid AccountId { get; set; }
    public byte[] CodeHash { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
}

internal sealed class FeedbackInvitationRow
{
    public Guid AccountId { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public string State { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset? DeclinedUtc { get; set; }
}

internal sealed class AccountEmailProofRow
{
    public Guid AccountId { get; set; }
    public string EmailNormalized { get; set; } = "";
    public Guid VerificationEventId { get; set; }
    public string Method { get; set; } = "";
    public DateTimeOffset ConfirmedUtc { get; set; }
}
internal sealed class AccountEmailTokenRow
{
    public byte[] TokenHash { get; set; } = [];
    public Guid AccountId { get; set; }
    public string Purpose { get; set; } = "";
    public string EmailAtIssue { get; set; } = "";
    public string? TargetEmail { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
}
internal sealed class EmailOutboxRow
{
    public Guid MessageId { get; set; }
    public Guid? AccountId { get; set; }
    public byte[]? Payload { get; set; }
    public string State { get; set; } = "";
    public int Attempts { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset NextAttemptUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntilUtc { get; set; }
    public DateTimeOffset? CompletedUtc { get; set; }
    public string? FailureCode { get; set; }
}
internal sealed class DesktopAccountDeviceRow
{
    public Guid AccountId { get; set; }
    public Guid DeviceId { get; set; }
    public string DeviceName { get; set; } = "";
    public string Scope { get; set; } = "";
    public byte[] TokenHash { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
}
internal sealed class DesktopAccountAuthorizationCodeRow
{
    public byte[] CodeHash { get; set; } = [];
    public Guid AccountId { get; set; }
    public string ClientId { get; set; } = "";
    public string RedirectUri { get; set; } = "";
    public string State { get; set; } = "";
    public string Challenge { get; set; } = "";
    public Guid DeviceId { get; set; }
    public string DeviceName { get; set; } = "";
    public string Scope { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? ConsumedUtc { get; set; }
}

internal sealed class SharingIdentityRow
{
    public Guid AccountId { get; set; }
    public byte[] SigningPublic { get; set; } = [];
    public byte[] EncapsulationPublic { get; set; } = [];
    public int KeyVersion { get; set; }
    public byte[] SelfSignature { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; set; }
    public byte[]? WrappedPrivate { get; set; }
}

internal sealed class ShareBlockRow
{
    public Guid BlockerAccountId { get; set; }
    public Guid BlockedAccountId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}

internal sealed class AccountShareRow
{
    public Guid ShareId { get; set; }
    public Guid OwnerAccountId { get; set; }
    public Guid RecipientAccountId { get; set; }
    public byte ItemType { get; set; }
    public int ItemVersion { get; set; }
    public byte Format { get; set; }
    public int OwnerKeyVersion { get; set; }
    public int RecipientKeyVersion { get; set; }
    public byte[] Enc { get; set; } = [];
    public byte[] WrappedItemKey { get; set; } = [];
    public byte[] Nonce { get; set; } = [];
    public byte[] Payload { get; set; } = [];
    public byte[] Signature { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset? ExpiresUtc { get; set; }
    public byte State { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
    public DateTimeOffset? AcceptedUtc { get; set; }
}

internal sealed class ExternalIdentityRow
{
    public Guid AccountId { get; set; }
    public short Provider { get; set; }
    public string Subject { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
}

internal sealed class AccountProfilePhotoRow
{
    public Guid AccountId { get; set; }
    public byte[] PhotoData { get; set; } = [];
}
