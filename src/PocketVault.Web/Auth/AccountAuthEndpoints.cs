// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Auth;

internal static class AccountAuthEndpoints
{
    /// <summary>Mapeia o onboarding, sessões e autenticação da conta Web.</summary>
    public static void MapAccountAuth(this WebApplication app)
    {
        app.MapGet("/api/account/onboarding", async (HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            var service = context.RequestServices.GetService<PocketVault.Web.Application.Auth.Onboarding.AcademicOnboardingService>();
            if (service is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            var state = await service.ReconcileAsync(accountId, ct);
            return Results.Json(new { required = state is not null,
                active = state is null || state.ActivatedUtc.HasValue, emailConfirmed = state?.Snapshot().EmailConfirmed });
        });

        // Nome e Apelido no perfil (ADR-0086 §11): contas antigas sem nome (vazio ou igual ao email) aparecem como «sem nome» na leitura
        // e completam-se aqui. Só a sessão Web identifica a conta; o pedido nunca traz um identificador de conta.
        app.MapGet("/api/account/profile", async (HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            var service = context.RequestServices.GetService<AccountProfileNameService>();
            if (service is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            var profile = await service.ReadAsync(accountId, ct);
            return profile is null ? Results.Unauthorized() : Results.Json(new { displayName = profile.DisplayName, nameRequired = profile.NameRequired });
        }).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);

        app.MapPut("/api/account/profile", async (ProfileNameRequest request, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            var service = context.RequestServices.GetService<AccountProfileNameService>();
            if (service is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            return await service.SaveAsync(accountId, request?.FirstName, request?.LastName, ct) switch
            {
                AccountProfileNameOutcome.Saved => Results.NoContent(),
                AccountProfileNameOutcome.InvalidName => Results.BadRequest(new { error = "invalid-name" }),
                _ => Results.Unauthorized()
            };
        }).WithMetadata(new RequestSizeLimitAttribute(2048)).RequirePocketVaultAntiforgery()
            .RequireRateLimiting(AccountRateLimitPolicies.AccountProfileNameWritesPolicy);

        app.MapGet("/api/auth/session", async (HttpContext context, IAccountIdentityStore identities, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var accountId = WebAuthKeys.IsWebCookie(context) ? context.Items[WebAuthKeys.AuthenticatedAccountId] as Guid? : null;
            var identity = accountId is Guid id ? await identities.FindByAccountIdAsync(id, ct) : null;
            var hasCurrentProof = identity is not null && await identities.HasCurrentEmailProofAsync(identity.AccountId, ct);
            return Results.Json(new
            {
                authenticated = identity is not null,
                requiresUpgrade = identity is { PasswordHash: null },
                hasTotp = identity?.HasTotp == true,
                emailVerified = identity?.EmailVerified ?? false,
                emailProofRequired = identity is not null && !hasCurrentProof
            });
        });

        app.MapGet("/api/auth/antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Results.Json(new { requestToken = tokens.RequestToken });
        });

        app.MapPost("/api/auth/password-reset/request", async (PasswordResetRequest request, HttpContext context,
            AccountEmailService emails, AccountRequestThrottle throttle, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            // Limite por endereço (qualquer origem): excedido, o pedido é descartado em silêncio com a MESMA resposta 202,
            // sem 429 nem cabeçalhos diferentes (o limite aplica-se igual a endereços existentes e inexistentes).
            var normalized = AccountEmail.Normalize(request.Email);
            if (normalized is null || throttle.TryAcquirePasswordReset(normalized))
                await emails.RequestPasswordResetAsync(request.Email, ParseEmailLanguage(request.Language), ct);
            return Results.Accepted();
        }).WithMetadata(new RequestSizeLimitAttribute(4096))
            .RequirePocketVaultAntiforgery().RequireRateLimiting(AccountRateLimitPolicies.PasswordResetRequestPolicy);

        app.MapPost("/api/auth/password-reset/complete", async (PasswordResetCompletionRequest request, HttpContext context,
            AccountEmailService emails, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var language = ParseEmailLanguage(request.Language);
            return await emails.ResetPasswordAsync(request.Token, request.NewPassword, language, ct)
                ? Results.NoContent()
                : Results.BadRequest(new { error = language == EmailLanguage.English
                    ? "This link is invalid, expired, or has already been used. Request a new one."
                    : "Esta ligação é inválida, expirou ou já foi utilizada. Pede uma nova ligação." });
        }).WithMetadata(new RequestSizeLimitAttribute(8192))
            .RequirePocketVaultAntiforgery().RequireRateLimiting(AccountRateLimitPolicies.PasswordResetCompletePolicy);

        app.MapPost("/api/auth/register/begin", async (AccountRegistrationRequest request, HttpContext context,
            AccountRegistrationService registration, CancellationToken ct) =>
        {
            // Nome e Apelido obrigatórios (P-12). A recusa só depende destes dois campos (nunca do email, do convite nem do estado
            // das contas), por isso o código distinto «invalid-name» não é um oráculo de enumeração; vem antes de qualquer hash.
            if (!AccountDisplayName.TryCompose(request.FirstName, request.LastName, out var displayName))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.BadRequest(new { error = "invalid-name" });
            }
            var result = await registration.BeginAsync(request.Email, request.Password, request.BootstrapCode, ct, request.InviteCode, request.Academic == true, displayName);
            if (result is null) return Results.BadRequest(new { error = "Não foi possível iniciar o registo." });
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new
            {
                registrationId = result.RegistrationId,
                expiresUtc = result.ExpiresUtc,
                enrollmentId = result.Totp.EnrollmentId,
                secret = result.Totp.Secret,
                uri = result.Totp.OtpAuthUri,
                qr = result.Totp.QrRows
            });
        }).WithMetadata(new RequestSizeLimitAttribute(8192)).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/legacy/upgrade", async (AccountRegistrationRequest request, HttpContext context,
            AccountRegistrationService registration, AccountEmailService emails, TotpAccountService totp,
            TotpOriginGuard originGuard, AccountRecoveryCodeService recoveryCodes, CancellationToken ct) =>
        {
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            // Atribuir password a uma conta legada exige o autenticador atual (ou um código de recuperação).
            // Conta legada: o TOTP vem do armazenamento do proprietário legado (AuthenticateAsync), não de totp_credentials.
            var hasTotp = !string.IsNullOrWhiteSpace(request.CurrentTotpCode);
            var hasRecovery = !string.IsNullOrWhiteSpace(request.RecoveryCode);
            if (hasTotp == hasRecovery) return Results.Unauthorized();
            if (hasRecovery)
            {
                if (!await recoveryCodes.ConsumeAsync(accountId, request.RecoveryCode, ct)) return Results.Unauthorized();
            }
            else
            {
                // A conta é a da sessão (nunca a escolhida pelo TOTP); falhas por origem+conta antes do contador da conta.
                var origin = ClientOrigin.Key(context);
                if (originGuard.IsBlocked(origin, accountId)) return Results.Unauthorized();
                var proof = await totp.AuthenticateSessionAccountAsync(accountId, request.CurrentTotpCode, ct);
                if (proof.Outcome != TotpSignInOutcome.Signed || proof.AccountId != accountId)
                {
                    if (proof.Outcome != TotpSignInOutcome.Locked) originGuard.RecordFailure(origin, accountId);
                    return Results.Unauthorized();
                }
                originGuard.Reset(origin, accountId);
            }
            if (!await registration.UpgradeLegacyAsync(accountId, request.Email, request.Password, ct))
                return Results.BadRequest(new { error = "Não foi possível atualizar a conta." });
            await emails.RequestVerificationAsync(request.Email, ct);
            context.Response.Headers.CacheControl = "no-store";
            return Results.NoContent();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/login/password", async (PasswordLoginRequest request, HttpContext context,
            AccountPasswordService passwordLogin, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            try
            {
                var result = await passwordLogin.BeginAsync(request.Email, request.Password, ct);
                return Results.Json(new { challengeId = result.ChallengeId });
            }
            catch (PasswordVerificationBusyException)
            {
                // Rajada acima da capacidade de CPU: recusa curta e igual para todos, antes do hash, para não esgotar as leituras de quem já está ligado.
                context.Response.Headers.RetryAfter = "2";
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Sign-in is busy.",
                    extensions: new Dictionary<string, object?> { ["error"] = "sign-in-busy" });
            }
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/login/totp", async (AccountTotpLoginRequest request, HttpContext context,
            AccountPasswordService passwordLogin, CancellationToken ct) =>
        {
            var signedIn = await passwordLogin.CompleteTotpAsync(request.ChallengeId, request.Code, ct);
            switch (signedIn.Outcome)
            {
                case TotpSignInOutcome.Signed:
                    AppendSessionCookie(context, signedIn.Token!, signedIn.Session!);
                    context.Response.Headers.CacheControl = "no-store";
                    return Results.NoContent();
                case TotpSignInOutcome.Locked:
                    context.Response.Headers.RetryAfter = ((int)TotpPolicy.LockDuration.TotalSeconds).ToString();
                    return Results.StatusCode(StatusCodes.Status429TooManyRequests);
                default:
                    return Results.Unauthorized();
            }
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/login/recovery", async (AccountRecoveryLoginRequest request, HttpContext context,
            AccountPasswordService passwordLogin, CancellationToken ct) =>
        {
            var signedIn = await passwordLogin.CompleteRecoveryCodeAsync(request.ChallengeId, request.Code, ct);
            if (signedIn.Outcome != TotpSignInOutcome.Signed || signedIn.Token is null || signedIn.Session is null)
                return Results.Unauthorized();
            AppendSessionCookie(context, signedIn.Token, signedIn.Session);
            context.Response.Headers.CacheControl = "no-store";
            return Results.NoContent();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/register/confirm", async (AccountRegistrationConfirmRequest request, HttpContext context,
            AccountRegistrationService registration, AccountEmailService emails, IAccountIdentityStore identities,
            UnverifiedRegistrationOriginLimiter originLimiter, UnverifiedPoolAlert poolAlert,
            PocketVault.Web.Application.Beta.IBetaAccessStore betaStore, PocketVault.Web.Application.Beta.AccountLimitsOptions accountLimits,
            TimeProvider clock, CancellationToken ct) =>
        {
            // I2: a mesma resposta de qualquer outra recusa do registo (sem enumeração); reserva antes de criar e devolve-a
            // se a confirmação recusar ou lançar (M1).
            var origin = ClientOrigin.Key(context);
            var signedIn = await originLimiter.RunReservedAsync(origin,
                () => registration.ConfirmAsync(request.RegistrationId, request.EnrollmentId, request.Code, ct));
            if (signedIn is null) return Results.BadRequest(new { error = "Não foi possível confirmar o registo." });
            // M2: a leitura do uso da pool (várias consultas) só corre uma vez por minuto e fora do arrefecimento do alerta.
            if (poolAlert.TryBeginEvaluation())
            {
                try { poolAlert.Evaluate((await betaStore.GetUsageAsync(clock.GetUtcNow(), ct)).UnverifiedAccounts, accountLimits.MaxUnverifiedAccounts); }
                catch (Exception) when (!ct.IsCancellationRequested) { /* o alerta nunca falha o registo */ }
            }
            AppendSessionCookie(context, signedIn.Value.Token, signedIn.Value.Session);
            var identity = await identities.FindByAccountIdAsync(signedIn.Value.Session.AccountId, ct);
            if (identity?.EmailNormalized is not null)
                await emails.RequestVerificationAsync(identity.EmailNormalized, RequestLanguage(context, request.Language), ct);
            context.Response.Headers.CacheControl = "no-store";
            return Results.NoContent();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        // Só a sessão identifica a conta: o corpo é ignorado. Um email enviado por um anónimo fazia trabalho diferente
        // (transação e outbox) consoante a conta existisse, um oráculo temporal; sem email no pedido não há o que distinguir.
        app.MapPost("/api/auth/email/verification/resend", async (EmailVerificationResendRequest? request, HttpContext context,
            IAccountIdentityStore identities, AccountEmailService emails, AccountRequestThrottle throttle, CancellationToken ct) =>
        {
            var accountId = WebAuthKeys.IsWebCookie(context) ? context.Items[WebAuthKeys.AuthenticatedAccountId] as Guid? : null;
            var identity = accountId is Guid id ? await identities.FindByAccountIdAsync(id, ct) : null;
            // Limite por conta além do arrefecimento de 1 minuto do armazenamento; excedido, descarta com o mesmo 202.
            if (identity?.EmailNormalized is { } email && throttle.TryAcquireVerificationResend(identity.AccountId))
                await emails.RequestVerificationAsync(email, RequestLanguage(context, request?.Language), ct);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Accepted();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/email/verify", async (EmailTokenRequest request, HttpContext context, AccountEmailService emails, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return await emails.ConfirmEmailAsync(request.Token, ct) ? Results.NoContent() : Results.BadRequest();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/email/change/request", async (EmailChangeRequest request, HttpContext context,
            AccountEmailService emails, TotpAccountService totp, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            var hasTotp = !string.IsNullOrWhiteSpace(request.TotpCode);
            var hasRecovery = !string.IsNullOrWhiteSpace(request.RecoveryCode);
            if (hasTotp == hasRecovery) return Results.BadRequest();
            if (hasTotp)
            {
                if (!await emails.VerifyCurrentPasswordAsync(accountId, request.CurrentPassword, ct)) return Results.BadRequest();
                var verification = await totp.AuthenticateAccountAsync(accountId, request.TotpCode, ct);
                if (verification.Outcome == TotpSignInOutcome.Locked)
                {
                    context.Response.Headers.RetryAfter = ((int)TotpPolicy.LockDuration.TotalSeconds).ToString();
                    return Results.StatusCode(StatusCodes.Status429TooManyRequests);
                }
                if (verification.Outcome != TotpSignInOutcome.Signed) return Results.Unauthorized();
                return await emails.RequestEmailChangeAsync(accountId, request.CurrentPassword, request.NewEmail, ct)
                    ? Results.Accepted() : Results.BadRequest();
            }
            return await emails.RequestEmailChangeWithRecoveryCodeAsync(accountId, request.CurrentPassword, request.NewEmail, request.RecoveryCode, ct)
                ? Results.Accepted() : Results.BadRequest();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/email/change/confirm", async (EmailTokenRequest request, HttpContext context,
            AccountEmailService emails, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return await emails.ConfirmEmailChangeAsync(request.Token, ct) ? Results.NoContent() : Results.BadRequest();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        // Eliminação da conta (RGPD art. 17, ADR-0080): a conta vem só da sessão Web; todas as falhas de confirmação
        // respondem igual (400). Não depende de Vault:WritesEnabled: é apagamento e tem de estar sempre disponível.
        app.MapPost("/api/auth/account/delete", async (AccountDeletionRequest request, HttpContext context,
            AccountDeletionService deletion, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            switch (await deletion.DeleteAsync(accountId, request, ct))
            {
                case AccountDeletionResult.Deleted:
                    context.Response.Cookies.Delete(WebAuthKeys.SessionCookie, WebAuthKeys.SessionCookieOptions());
                    return Results.NoContent();
                case AccountDeletionResult.Locked:
                    context.Response.Headers.RetryAfter = ((int)TotpPolicy.LockDuration.TotalSeconds).ToString();
                    return Results.StatusCode(StatusCodes.Status429TooManyRequests);
                case AccountDeletionResult.Unavailable:
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                default:
                    return Results.BadRequest();
            }
        }).RequirePocketVaultAntiforgery().RequireRateLimiting(AccountRateLimitPolicies.AccountDeletionPolicy)
          .AddEndpointFilter<QuotaLockUnavailableFilter>();

        app.MapPost("/api/auth/logout", async (HttpContext context, IAuthStore store, CancellationToken ct) =>
        {
            if (!WebAuthKeys.IsWebCookie(context)) return Results.Unauthorized();
            if (context.Request.Cookies.TryGetValue(WebAuthKeys.SessionCookie, out var token)) await store.RevokeSessionAsync(token, ct);
            context.Response.Cookies.Delete(WebAuthKeys.SessionCookie, WebAuthKeys.SessionCookieOptions());
            return Results.NoContent();
        }).RequirePocketVaultAntiforgery();

        app.MapPost("/api/auth/sessions/revoke-others", async (HttpContext context, IAuthStore store, CancellationToken ct) =>
        {
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
                || !context.Request.Cookies.TryGetValue(WebAuthKeys.SessionCookie, out var token)) return Results.Unauthorized();
            var revoked = await store.RevokeOtherSessionsAsync(accountId, token, ct);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { revoked });
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/recovery-codes", async (AccountRecoveryCodesRequest request, HttpContext context,
            TotpAccountService totp, AccountRecoveryCodeService recoveryCodes, CancellationToken ct) =>
        {
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            var verification = await totp.AuthenticateAccountAsync(accountId, request.TotpCode, ct);
            if (verification.Outcome == TotpSignInOutcome.Locked) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            if (verification.Outcome != TotpSignInOutcome.Signed) return Results.Unauthorized();
            var codes = await recoveryCodes.IssueAsync(accountId, ct);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { codes });
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/totp/enroll/begin", async (HttpContext context, TotpAccountService totp, CancellationToken ct) =>
        {
            EnrollmentAuthority? authority = WebAuthKeys.IsWebCookie(context)
                && context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid account
                && context.Request.Cookies.TryGetValue(WebAuthKeys.SessionCookie, out var token)
                ? new EnrollmentAuthority.Session(account, token)
                : null;
            if (authority is null) return Results.NotFound();
            var start = await totp.BeginEnrollmentAsync(authority, ct);
            if (start is null) return Results.NotFound();
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { enrollmentId = start.EnrollmentId, secret = start.Secret, uri = start.OtpAuthUri, qr = start.QrRows });
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/totp/enroll/confirm", async (TotpConfirmRequest request, HttpContext context, TotpAccountService totp,
            AccountRecoveryCodeService recoveryCodes, CancellationToken ct) =>
        {
            EnrollmentAuthority? authority = WebAuthKeys.IsWebCookie(context)
                && context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid account
                && context.Request.Cookies.TryGetValue(WebAuthKeys.SessionCookie, out var token)
                ? new EnrollmentAuthority.Session(account, token)
                : null;
            if (authority is not EnrollmentAuthority.Session session) return Results.Unauthorized();
            // Substituir o autenticador exige provar o fator atual (TOTP ou código de recuperação), não só a sessão.
            if (!await VerifyExistingFactorAsync(session.AccountId, request.CurrentTotpCode, request.RecoveryCode, totp, recoveryCodes, ct))
                return Results.Unauthorized();
            var signedIn = await totp.ConfirmEnrollmentAsync(request.EnrollmentId, request.Code, authority, ct);
            if (signedIn is null) return Results.BadRequest();
            AppendSessionCookie(context, signedIn.Value.Token, signedIn.Value.Session);
            return Results.NoContent();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapPost("/api/auth/legacy/login/totp", async (TotpLoginRequest request, HttpContext context, TotpAccountService totp,
            TotpOriginGuard originGuard, CancellationToken ct) =>
        {
            // Única rota anónima que escolhe a conta (o Owner legado SEM password do cofre inicial; contas com password nunca
            // são alcançadas). As falhas contam primeiro por origem, com um balde próprio desta rota (Guid.Empty), de modo
            // que uma origem não esgota o contador partilhado da conta.
            var origin = ClientOrigin.Key(context);
            if (originGuard.IsBlocked(origin, Guid.Empty)) return Results.Unauthorized();
            var result = await totp.SignInAsync(request.Code, ct);
            if (result.Outcome == TotpSignInOutcome.Signed) originGuard.Reset(origin, Guid.Empty);
            else if (result.Outcome != TotpSignInOutcome.Locked) originGuard.RecordFailure(origin, Guid.Empty);
            switch (result.Outcome)
            {
                case TotpSignInOutcome.Signed:
                    AppendSessionCookie(context, result.Token!, result.Session!);
                    return Results.NoContent();
                case TotpSignInOutcome.Locked:
                    context.Response.Headers.RetryAfter = ((int)TotpPolicy.LockDuration.TotalSeconds).ToString();
                    return Results.StatusCode(StatusCodes.Status429TooManyRequests);
                default:
                    return Results.Unauthorized();
            }
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");
    }

    /// <summary>
    /// Prova do fator atual para operações sensíveis: exatamente um de TOTP ou código de recuperação, ligado à
    /// conta da sessão. Uma sessão sozinha nunca basta.
    /// </summary>
    internal static async Task<bool> VerifyExistingFactorAsync(Guid accountId, string? currentTotpCode, string? recoveryCode,
        TotpAccountService totp, AccountRecoveryCodeService recoveryCodes, CancellationToken ct)
    {
        var hasTotp = !string.IsNullOrWhiteSpace(currentTotpCode);
        var hasRecovery = !string.IsNullOrWhiteSpace(recoveryCode);
        if (hasTotp == hasRecovery) return false;
        if (hasRecovery) return await recoveryCodes.ConsumeAsync(accountId, recoveryCode, ct);
        var result = await totp.AuthenticateAccountAsync(accountId, currentTotpCode, ct);
        return result is { Outcome: TotpSignInOutcome.Signed } && result.AccountId == accountId;
    }

    private static void AppendSessionCookie(HttpContext context, string token, AuthSession session) =>
        context.Response.Cookies.Append(WebAuthKeys.SessionCookie, token, WebAuthKeys.SessionCookieOptions(session.ExpiresUtc));

    private static EmailLanguage ParseEmailLanguage(string? language) => EmailLanguages.FromLocale(language);
    /// <summary>Idioma pedido pelo browser (corpo ou, na falta dele, o primeiro Accept-Language). Nada disto é guardado.</summary>
    private static EmailLanguage RequestLanguage(HttpContext context, string? explicitLanguage)
    {
        if (!string.IsNullOrWhiteSpace(explicitLanguage)) return ParseEmailLanguage(explicitLanguage);
        var first = context.Request.Headers.AcceptLanguage.ToString().Split(',', ';')[0];
        return ParseEmailLanguage(first);
    }
}

internal sealed record AccountRegistrationRequest(string? Email, string? Password, string? BootstrapCode = null,
    string? CurrentTotpCode = null, string? RecoveryCode = null, string? InviteCode = null, bool? Academic = null, string? FirstName = null, string? LastName = null);
internal sealed record ProfileNameRequest(string? FirstName, string? LastName);
internal sealed record AccountRegistrationConfirmRequest(Guid RegistrationId, Guid EnrollmentId, string? Code, string? Language = null);
internal sealed record PasswordLoginRequest(string? Email, string? Password);
internal sealed record AccountTotpLoginRequest(Guid ChallengeId, string? Code);
internal sealed record AccountRecoveryLoginRequest(Guid ChallengeId, string? Code);
internal sealed record AccountRecoveryCodesRequest(string? TotpCode);
internal sealed record EmailChangeRequest(string? CurrentPassword, string? NewEmail, string? TotpCode, string? RecoveryCode);
internal sealed record EmailTokenRequest(string? Token);
internal sealed record EmailVerificationResendRequest(string? Language);
internal sealed record PasswordResetRequest(string? Email, string? Language);
internal sealed record PasswordResetCompletionRequest(string? Token, string? NewPassword, string? Language);
