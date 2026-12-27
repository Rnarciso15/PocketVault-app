// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.RateLimiting;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Auth;
using PocketVault.Web.Billing;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Components;
using PocketVault.Web.EncryptedReplica;
using PocketVault.Web.Hosting;
using PocketVault.Web.Infrastructure;
using PocketVault.Web.Infrastructure.Accounts;
using PocketVault.Web.Infrastructure.Auth;
using PocketVault.Web.Infrastructure.Vault;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Administration;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Infrastructure.Administration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using PocketVault.Web.Feedback;
using PocketVault.Web.Kpi;

var adminCommand = args.SingleOrDefault(arg => AdminOperatorCommand.Arguments.Contains(arg, StringComparer.Ordinal));
if (adminCommand is not null && args.Length != 1)
    throw new InvalidOperationException("Administrative operator commands do not accept additional arguments.");
var migrationRequested = args.Contains(SqlServerSchemaMigrationCommand.Argument, StringComparer.Ordinal);
if (migrationRequested && args.Length != 1)
    throw new InvalidOperationException("The schema migration command does not accept additional arguments.");
var migrationCommand = migrationRequested;
var recountRequested = args.Contains(SqlServerCloudStorageRecountCommand.Argument, StringComparer.Ordinal);
if (recountRequested && args.Length != 1)
    throw new InvalidOperationException("The storage recount command does not accept additional arguments.");
var builder = WebApplication.CreateBuilder(migrationCommand || recountRequested || adminCommand is not null ? [] : args);
const long maximumRequestBodyBytes = 2 * 1024 * 1024;
builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = maximumRequestBodyBytes);
builder.Services.Configure<IISServerOptions>(server => server.MaxRequestBodySize = maximumRequestBodyBytes);
builder.Logging.AddFilter("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogLevel.None);
if (adminCommand is not null)
{
    try { await AdminOperatorCommand.RunAsync(adminCommand, builder.Configuration); }
    catch (Exception) { Console.Error.WriteLine("Operação administrativa não concluída. Verifica o procedimento e a configuração do operador."); Environment.ExitCode = 1; }
    return;
}
if (recountRequested)
{
    // Falhas de qualquer tipo saem só como estado fixo: nunca texto de exceção, servidor, caminho ou ligação.
    try
    {
        var recountConnection = builder.Configuration.GetConnectionString("PocketVaultAuthMigration");
        if (string.IsNullOrWhiteSpace(recountConnection))
            throw new InvalidOperationException("A ligação SQL Server de migração explicitamente configurada é obrigatória.");
        // Utilizador qualificado pelo domínio (ou pela máquina) para a auditoria não ser ambígua.
        var recount = await SqlServerCloudStorageRecountCommand.RunAsync(recountConnection, $"{Environment.UserDomainName}\\{Environment.UserName}", TimeProvider.System,
            builder.Environment.EnvironmentName, builder.Configuration[SqlServerSchemaMigrationCommand.BackupProofPathKey]);
        Console.WriteLine($"storage_recount=ok before={recount.CounterBefore?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null"} after={recount.CounterAfter} backup_proof={recount.BackupProof}");
    }
    catch (ProductionMigrationBackupGateException rejected)
    {
        Console.WriteLine("storage_recount=rejected reason=" + rejected.ReasonCode);
        Environment.ExitCode = 1;
    }
    catch (Exception)
    {
        Console.WriteLine("storage_recount=failed");
        Environment.ExitCode = 1;
    }
    return;
}
if (migrationCommand)
{
    var migrationAuthConn = builder.Configuration.GetConnectionString("PocketVaultAuthMigration");
    if (string.IsNullOrWhiteSpace(migrationAuthConn))
        throw new InvalidOperationException("A ligação SQL Server de migração explicitamente configurada é obrigatória.");
    try
    {
        var proofStatus = await SqlServerSchemaMigrationCommand.RunAsync(migrationAuthConn, builder.Environment.EnvironmentName,
            builder.Configuration[SqlServerSchemaMigrationCommand.BackupProofPathKey], TimeProvider.System);
        Console.WriteLine("backup_proof=" + proofStatus);
    }
    catch (ProductionMigrationBackupGateException rejected)
    {
        Console.WriteLine("backup_proof=rejected reason=" + rejected.ReasonCode);
        Environment.ExitCode = 1;
    }
    return;
}

var e2eDeployment = E2EDeploymentOptions.LoadForServer(builder.Configuration, builder.Environment.EnvironmentName,
    Environment.GetEnvironmentVariable(E2EExecutionPolicy.MarkerEnvironmentVariable));
if (e2eDeployment is not null)
{
    builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, E2EDeploymentOptions.KestrelPort));
}
builder.Services.AddRazorComponents();
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);
builder.Services.AddSingleton(provider => provider.GetRequiredService<IConfiguration>().GetSection(ExtensionAuthOptions.SectionName).Get<ExtensionAuthOptions>() ?? new ExtensionAuthOptions());
builder.Services.AddSingleton<ExtensionAuthorizationService>();
builder.Services.AddCors(options => options.AddPolicy("extension", policy => policy.SetIsOriginAllowed(origin =>
{
    var allowed = builder.Configuration.GetSection(ExtensionAuthOptions.SectionName).Get<ExtensionAuthOptions>() ?? new ExtensionAuthOptions();
    return allowed.IsValid() && allowed.CorsOrigins.Any(configured => configured.TrimEnd('/') == origin);
}).AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddRequestTimeouts(options => options.AddPolicy("extension-oauth", TimeSpan.FromSeconds(15)));
builder.Services.AddReplicaResponseCompression();
builder.Services.AddSingleton(provider => PocketVault.Web.EncryptedReplica.ReplicaReadGate.FromConfiguration(provider.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton(provider => PocketVault.Web.Auth.PasswordVerificationGate.FromConfiguration(provider.GetRequiredService<IConfiguration>()));
builder.Services.AddHsts(options => PocketVault.Web.Hosting.HstsConfiguration.Configure(options, builder.Configuration));
builder.Services.AddRateLimiter(options =>
{
    options.AddAdminRateLimits();
    // 429 identifica pedidos limitados; o 503 predefinido da biblioteca indicaria indisponibilidade.

    options.AddFeedbackRateLimits();
    options.AddExtensionOAuthRateLimits();
    // 429 é o código próprio de "excedeste um limite de pedidos"; o omisso da biblioteca é 503, que diz "o
    // servidor está indisponível" e nada tem a ver com a causa real. Vale para as duas políticas abaixo.
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Lido dentro do callback (executado após o Build) para incluir a configuração acrescentada pelo host de teste.
    options.AddAccountRateLimits(AccountRateLimitSettings.FromConfiguration(builder.Configuration));
});
builder.Services.AddSingleton(provider => AccountRateLimitSettings.FromConfiguration(provider.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<AccountRequestThrottle>();

var initialVaultId = WebAccountSetup.ResolveInitialVaultId(builder.Configuration, builder.Environment);
var passkeyRp = new PasskeyRpConfiguration(builder.Configuration["PocketVault:WebAuthn:RpId"], builder.Configuration["PocketVault:WebAuthn:AllowedOrigin"]);
var authConnectionString = builder.Configuration.GetConnectionString("PocketVaultAuth");
if (!string.IsNullOrWhiteSpace(authConnectionString))
    authConnectionString = PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionStrings.WithNeverBlockingPool(authConnectionString);
if (builder.Environment.IsProduction() && string.IsNullOrWhiteSpace(authConnectionString))
    throw new InvalidOperationException("PocketVault Web authentication configuration is incomplete.");
var resetLifetimeSetting = builder.Configuration["PocketVault:Auth:PasswordResetTokenLifetimeMinutes"];
var resetLifetimeMinutes = resetLifetimeSetting is null ? AccountEmailOptions.DefaultResetTokenLifetimeMinutes
    : int.TryParse(resetLifetimeSetting, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var configuredLifetime)
        ? configuredLifetime
        : throw new InvalidOperationException("The account password reset token lifetime must be an integer between 5 and 30 minutes.");
var accountEmailOptions = new AccountEmailOptions(resetLifetimeMinutes);
builder.Services.AddSingleton(accountEmailOptions);
// Teto próprio das contas por verificar (PocketVault:Accounts:MaxUnverifiedAccounts, por omissão 100); valor inválido impede o arranque.
var accountLimitsConfigured = (builder.Configuration.GetSection(PocketVault.Web.Application.Beta.AccountLimitsOptions.SectionName)
    .Get<PocketVault.Web.Application.Beta.AccountLimitsOptions>() ?? new()).Validate();
builder.Services.AddSingleton(accountLimitsConfigured);
// I2: contas por verificar criadas por origem (IP; /64 em IPv6) e alerta a 70% da pool.
builder.Services.AddSingleton(provider => new UnverifiedRegistrationOriginLimiter(accountLimitsConfigured.MaxUnverifiedPerOrigin,
    TimeSpan.FromHours(accountLimitsConfigured.UnverifiedOriginWindowHours), provider.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(provider => new UnverifiedPoolAlert(
    provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<UnverifiedPoolAlert>>(), provider.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton((builder.Configuration.GetSection(PocketVault.Web.Application.Beta.BetaAccessOptions.SectionName)
    .Get<PocketVault.Web.Application.Beta.BetaAccessOptions>() ?? new()).Validate());

// A identidade estável permite que cookies e tokens protegidos sobrevivam a reciclagens e deploys.
var webRootPath = builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
var keyRingPath = DataProtectionKeyRing.ResolvePath(
    builder.Configuration["PocketVault:DataProtection:KeysPath"], builder.Environment.IsProduction(),
    builder.Environment.ContentRootPath, webRootPath);
if (builder.Environment.IsProduction()) keyRingPath = DataProtectionKeyRing.EnsurePersistentDirectory(keyRingPath!, webRootPath);
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("PocketVault.Web");
if (keyRingPath is not null) dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyRingPath));
if (builder.Environment.IsEnvironment("Testing")) dataProtection.UseEphemeralDataProtectionProvider();

builder.Services.AddPocketVaultWebInfrastructure(authConnectionString, initialVaultId, builder.Configuration["VaultReplica:Path"],
    builder.Configuration[VaultWriteSwitch.DocumentsPathKey], VaultWriteSwitch.ReadsFromStore(builder.Configuration));
builder.Services.AddSingleton<TotpAccountService>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Identity.IPasswordHasher<AccountIdentity>, Microsoft.AspNetCore.Identity.PasswordHasher<AccountIdentity>>();
builder.Services.AddIdentityCore<AccountIdentity>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Identity.IUserStore<AccountIdentity>>(provider => new SqlServerAuthStore(
    provider.GetRequiredService<SqlServerConnectionProvider>().ConnectionString, null,
    provider.GetRequiredService<PocketVault.Web.Application.Beta.AccountLimitsOptions>()));
builder.Services.AddScoped<Microsoft.AspNetCore.Identity.IPasskeyHandler<AccountIdentity>, Microsoft.AspNetCore.Identity.PasskeyHandler<AccountIdentity>>();
builder.Services.AddSingleton(passkeyRp);
builder.Services.Configure<Microsoft.AspNetCore.Identity.IdentityPasskeyOptions>(options =>
{
    options.ServerDomain = passkeyRp.IsValid ? passkeyRp.RpId : null;
    options.UserVerificationRequirement = "required";
    options.ResidentKeyRequirement = "required";
    options.ValidateOrigin = validation => ValueTask.FromResult(passkeyRp.IsValid && !validation.CrossOrigin &&
        string.Equals(validation.Origin, passkeyRp.AllowedOrigin, StringComparison.Ordinal));
});
var academicRegistrationEnabled = PocketVault.Web.Billing.AcademicRegistrationSetting.IsEnabled(builder.Configuration, builder.Environment);
if (PocketVault.Web.Billing.AcademicRegistrationSetting.IsExplicitlyEnabled(builder.Configuration)
    && !PocketVault.Web.Billing.AcademicRegistrationSetting.PrerequisitesPresent(builder.Configuration, builder.Environment))
    throw new InvalidOperationException("O registo público exige SQL configurado.");
EmailStartupPolicy.EnsureConfigured(builder.Configuration, builder.Environment);
if (!string.IsNullOrWhiteSpace(authConnectionString))
{
    builder.Services.AddSingleton<PocketVault.Web.Application.Auth.Onboarding.IAcademicOnboardingStore>(provider =>
        new PocketVault.Web.Infrastructure.Auth.Onboarding.SqlServerAcademicOnboardingStore(authConnectionString,
            provider.GetRequiredService<PocketVault.Web.Infrastructure.Email.SqlServerEmailOutbox>()));
    builder.Services.AddSingleton<PocketVault.Web.Application.Auth.Onboarding.AcademicOnboardingService>();
    // Contas por verificar com mais de 7 dias (ADR-0091 adenda (iii)); desligável por configuração, ligada por omissão.
    builder.Services.AddSingleton<PocketVault.Web.Application.Auth.IUnverifiedAccountStore>(
        new PocketVault.Web.Infrastructure.SqlServer.SqlServerUnverifiedAccountStore(authConnectionString));
    builder.Services.AddSingleton(provider => new PocketVault.Web.Application.Auth.UnverifiedAccountCleanupService(
        provider.GetRequiredService<PocketVault.Web.Application.Auth.IUnverifiedAccountStore>(),
        provider.GetRequiredService<IAccountDeletionStore>(),
        provider.GetRequiredService<TimeProvider>(),
        provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PocketVault.Web.Application.Auth.UnverifiedAccountCleanupService>>()));
    if (!bool.TryParse(builder.Configuration["PocketVault:Accounts:UnverifiedCleanupEnabled"], out var unverifiedCleanup) || unverifiedCleanup)
        builder.Services.AddHostedService<UnverifiedAccountCleanupHostedService>();
    // Conclui eliminações de conta interrompidas a meio (ADR-0080, I7); sempre ligada: uma eliminação aceite tem de terminar.
    builder.Services.AddHostedService<AccountDeletionResumeHostedService>();
}
builder.Services.AddSingleton(provider => new AccountRegistrationService(
    provider.GetRequiredService<IAccountIdentityStore>(),
    provider.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<AccountIdentity>>(),
    provider.GetRequiredService<TotpAccountService>(), initialVaultId, builder.Configuration["PocketVault:Auth:OwnerBootstrapCode"],
    provider.GetRequiredService<TimeProvider>(), builder.Configuration["PocketVault:Auth:OwnerBootstrapCodeExpiresUtc"],
    provider.GetRequiredService<PocketVault.Web.Application.Beta.IBetaAccessGate>(), academicPublicRegistrationEnabled: academicRegistrationEnabled));
builder.Services.AddSingleton(provider => new PocketVault.Web.Application.Beta.BetaInviteService(
    provider.GetRequiredService<PocketVault.Web.Application.Beta.IBetaAccessStore>(),
    provider.GetRequiredService<PocketVault.Web.Application.Beta.IBetaAccessGate>(),
    builder.Configuration["PocketVault:Email:PublicOrigin"] ?? "https://pocketvault.pt"));
builder.Services.AddSingleton(provider => new AccountPasswordService(
    provider.GetRequiredService<IAccountIdentityStore>(),
    provider.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<AccountIdentity>>(),
    provider.GetRequiredService<TotpAccountService>(),
    provider.GetRequiredService<TimeProvider>(),
    provider.GetRequiredService<PasswordFailureDelay>(),
    provider.GetRequiredService<PocketVault.Web.Auth.PasswordVerificationGate>()));
builder.Services.AddSingleton(provider => new AccountEmailService(
    provider.GetRequiredService<IAccountIdentityStore>(),
    provider.GetRequiredService<IAccountEmailStore>(),
    provider.GetRequiredService<PocketVault.Web.Application.Email.IAccountPasswordResetRequestQueue>(),
    provider.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<AccountIdentity>>(),
    builder.Configuration["PocketVault:Email:PublicOrigin"] ?? "https://pocketvault.pt",
    provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<AccountEmailService>>(),
    provider.GetRequiredService<AccountEmailOptions>()));
builder.Services.Configure<MonsterAspSmtpOptions>(builder.Configuration.GetSection(MonsterAspSmtpOptions.SectionName));
builder.Services.AddSingleton<PocketVault.Web.Application.Email.IEmailSender, MailKitEmailSender>();
builder.Services.AddHostedService<TransactionalEmailWorker>();
builder.Services.AddSingleton(provider => new AccountRecoveryCodeService(provider.GetRequiredService<IAccountRecoveryCodeStore>()));
builder.Services.AddScoped(provider => new PasskeyService(
    provider.GetRequiredService<Microsoft.AspNetCore.Identity.IPasskeyHandler<AccountIdentity>>(),
    provider.GetRequiredService<IAccountIdentityStore>(), provider.GetRequiredService<IAccountPasskeyStore>(),
    provider.GetRequiredService<IPasskeyChallengeStore>(),
    provider.GetRequiredService<IAuthStore>(), provider.GetRequiredService<PasskeyRpConfiguration>(), provider.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<PocketVault.Web.Application.ExternalLogin.ExternalLoginOptions>(
    builder.Configuration.GetSection(PocketVault.Web.Application.ExternalLogin.ExternalLoginOptions.SectionName));
builder.Services.AddSingleton<PocketVault.Core.Security.IClock, TimeProviderClock>();
builder.Services.AddSingleton<PocketVault.Core.Licensing.EntitlementPolicy>();
// Cloud gratuita: o acesso deriva das quotas técnicas configuradas (PocketVault:Quotas), nunca de planos.
builder.Services.AddCloudEntitlementSource(builder.Configuration, builder.Environment);
// A mesma comporta que decide o mapeamento das rotas de escrita (ADR-0036); também fecha a criação do cabeçalho do cofre.
builder.Services.AddSingleton(new VaultWritesGate(VaultWriteSwitch.IsOn(builder.Environment, builder.Configuration)));
builder.Services.AddSingleton<CloudEntitlementService>();

builder.Services.AddPocketVaultFeedback(builder.Configuration);
builder.Services.AddPocketVaultKpis(builder.Configuration);
builder.Services.AddSingleton<IAdminIdentityStore>(provider => new PocketVault.Web.Infrastructure.Administration.SqlServerAdminIdentityStore(
    provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>(),
    provider.GetRequiredService<IAdminTotpSecretProtector>(), provider.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(provider => new AccountDeletionService(
    provider.GetRequiredService<IAccountIdentityStore>(),
    provider.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<AccountIdentity>>(),
    provider.GetRequiredService<TotpAccountService>(), provider.GetRequiredService<AccountRecoveryCodeService>(),
    provider.GetRequiredService<IAccountDeletionStore>(),
    provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<AccountDeletionService>>()));
if (!string.IsNullOrWhiteSpace(builder.Configuration[VaultWriteSwitch.DocumentsPathKey]))
    builder.Services.AddHostedService<PocketVault.Web.Infrastructure.Vault.DocumentContentPurgeService>();
builder.Services.AddSingleton<VaultAuthorizationService>();
// I1 (2026-11-18): falhas de segundo fator por origem+conta antes do contador da conta; atraso crescente (sem bloqueio duro) nas
// passwords erradas; o registo Desktop exige email + password + TOTP.
builder.Services.AddSingleton(provider => new TotpOriginGuard(provider.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(provider => new PasswordFailureDelay(provider.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<DesktopClientService>();
builder.Services.AddSingleton<DesktopAccountAuthService>();
builder.Services.AddSingleton<AccountProfilePhotoProcessor>();
builder.Services.AddSingleton<IAccountProfilePhotoProcessor>(provider => provider.GetRequiredService<AccountProfilePhotoProcessor>());
builder.Services.AddSingleton<IAccountProfilePhotoStore>(provider => new SqlServerAccountProfilePhotoStore(
    provider.GetRequiredService<SqlServerConnectionProvider>().ConnectionString));
builder.Services.AddSingleton<AccountProfilePhotoService>();
builder.Services.AddSingleton<PocketVault.Web.Application.Sharing.ISharingStore>(provider => new SqlServerSharingStore(
    provider.GetRequiredService<SqlServerConnectionProvider>().ConnectionString));
builder.Services.AddSingleton<PocketVault.Web.Application.Sharing.SharingService>();
if (builder.Configuration.GetValue<bool>("PocketVault:Sharing:Enabled")) builder.Services.AddHostedService<SharingPurgeHostedService>();
builder.Services.AddSingleton<IAccountProfileNameStore>(provider => new SqlServerAccountProfileNameStore(
    provider.GetRequiredService<SqlServerConnectionProvider>().ConnectionString));
builder.Services.AddSingleton<AccountProfileNameService>();
builder.Services.AddSingleton<ClientAssetManifest>();
builder.Services.AddSingleton<DocumentUploadCleanupService>();
if (VaultWriteSwitch.IsOn(builder.Environment, builder.Configuration)
    && !string.IsNullOrWhiteSpace(builder.Configuration[VaultWriteSwitch.DocumentsPathKey]))
    builder.Services.AddHostedService<DocumentUploadCleanupHostedService>();

var app = builder.Build();
PocketVault.Web.Infrastructure.SqlServer.CloudStorageDiagnostics.UseLogger(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("PocketVault.Web.CloudStorage"));
app.Use((context, next) =>
{
    var bodySize = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
    if (bodySize is { IsReadOnly: false })
    {
        var limit = maximumRequestBodyBytes;
        if (context.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize is long endpointLimit)
            limit = Math.Min(limit, endpointLimit);
        if (bodySize.MaxRequestBodySize is long serverLimit)
            limit = Math.Min(limit, serverLimit);
        bodySize.MaxRequestBodySize = limit;
    }
    return next();
});
// Falha o arranque, em vez do primeiro pedido, se os limites configurados forem inválidos.
_ = app.Services.GetRequiredService<AccountRateLimitSettings>();
if (app.Environment.IsProduction())
    DataProtectionKeyRing.VerifyProvider(app.Services.GetRequiredService<IDataProtectionProvider>());
var marketingFiles = MarketingPageEndpoints.CreateFileProvider(app.Environment);
app.Lifetime.ApplicationStopped.Register(marketingFiles.Dispose);

// O Server apenas valida o esquema e mantém um advisory lock partilhado durante a execução.
// O comando --migrate-schema é a única via para executar DDL.
var allowSchemaModificationPrivileges = app.Configuration.GetValue<bool>("PocketVault:SqlServer:AllowSchemaModificationPrivileges");
var requireLeastPrivilege = SqlServerRuntimePrivilegePolicy.RequiresLeastPrivilege(
    app.Environment.IsProduction(), allowSchemaModificationPrivileges);
if (app.Environment.IsProduction() && allowSchemaModificationPrivileges)
    app.Logger.LogWarning("A verificação de privilégios SQL de runtime foi explicitamente ignorada; a identidade SQL pode alterar o schema.");

await using var schemaServingLease = app.Environment.IsProduction() || !string.IsNullOrWhiteSpace(authConnectionString)
    ? await app.Services.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthSchemaReadinessChecker>()
        .AcquireServingLeaseAsync(requireLeastPrivilege)
    : null;
schemaServingLease?.RegisterLossCallback(app.Lifetime.StopApplication);
app.Use(async (context, next) =>
{
    if (schemaServingLease is { IsHealthy: false })
    {
        app.Lifetime.StopApplication();
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return;
    }

    await next();
});

// Cabeçalhos X-Forwarded-* só com proxies configurados (docs/email-rollout-runbook-2026-11-11.md); o E2E tem o seu próprio.
if (e2eDeployment is not null) app.UseE2EReverseProxy(e2eDeployment.PublicOrigin);
else app.UsePocketVaultForwardedHeaders(app.Configuration);
app.UsePocketVaultSecurityHeaders();
app.UseBuildMetadataBlock();
app.UseHashedAssetCaching();

if (app.Environment.IsEnvironment("Testing")) app.MapTestingProbes();

if (!app.Environment.IsDevelopment())
{
    // Registo sem a exceção (pode conter segredos): só o identificador do pedido.
    static bool LogUnhandledRequest(HttpContext httpContext)
    {
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("PocketVault.UnhandledRequest")
            .LogError(new EventId(4403, "UnhandledRequestFailure"),
                "Unhandled request failure. Trace {Trace}", httpContext.TraceIdentifier);
        return true;
    }
    // /api e /connect: JSON (ProblemDetails) com o método original. A reexecução em /Error (só GET) transformava a falha
    // de um PUT/POST em 405 com HTML. As páginas continuam a reexecutar /Error.
    app.UseWhen(ApiExceptionResponses.IsApiRequest, api => api.UseExceptionHandler(new ExceptionHandlerOptions
    {
        ExceptionHandler = ApiExceptionResponses.WriteAsync,
        SuppressDiagnosticsCallback = diagnostics => LogUnhandledRequest(diagnostics.HttpContext)
    }));
    app.UseWhen(context => !ApiExceptionResponses.IsApiRequest(context), pages => pages.UseExceptionHandler(new ExceptionHandlerOptions
    {
        ExceptionHandlingPath = "/Error",
        CreateScopeForErrors = true,
        SuppressDiagnosticsCallback = diagnostics => LogUnhandledRequest(diagnostics.HttpContext)
    }));
    app.UseHsts();
}

// A página «não encontrada» é reexecutada no pipeline principal. Dentro de um UseWhen o pedido reexecutado não voltava
// a passar pelo routing de pontos de extremidade e um caminho inexistente saía com 404 e corpo vazio. As rotas de API
// e de OAuth ficam de fora desligando a funcionalidade por pedido: continuam a responder 404 sem corpo HTML.
app.UseStatusCodePagesWithReExecute("/status/{0}", createScopeForStatusCodePages: true);
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/connect"))
    {
        var statusCodePages = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>();
        if (statusCodePages is not null) statusCodePages.Enabled = false;
    }
    await next();
});
app.UseAdminHttpsBoundary();
app.UseWhen(
    context => context.GetEndpoint()?.Metadata.GetMetadata<AdminEndpoint>() is not null,
    admin => admin.UseRateLimiter());
app.UseAdminHttpBoundary();
app.UseHttpsRedirection();

app.UseAntiforgery();
app.UseAccountAuthentication();
app.UseWhen(
    context => context.GetEndpoint()?.Metadata.GetMetadata<AdminEndpoint>() is null,
    nonAdmin => nonAdmin.UseRateLimiter());
app.UseRequestTimeouts();
app.UseCors();
app.UsePocketVaultFeedbackBoundary();
// Production stays a read-only copy until Vault:WritesEnabled says otherwise (ADR-0036). The record store and its
// routes are always built; they are mapped only where they are exercised, or once the owner has switched writes on
// after the backup gate (docs/web-backup.md) has been passed.
if (VaultWriteSwitch.IsOn(app.Environment, app.Configuration))
{
    app.MapEncryptedVaultRecords();
    app.MapVaultDocumentContents();
}
else
{
    // A 503 here, not the bare 404 an unmapped route would otherwise fall through to — see
    // VaultWritesDisabledEndpoints for why that distinction matters to the browser.
    app.MapVaultWritesDisabled();
}
app.UseReplicaResponseCompression();

app.MapReadOnlyReplica(initialVaultId);
app.MapVaultInitialization(initialVaultId, VaultWriteSwitch.ReadsFromStore(builder.Configuration));
app.MapAccountAuth();
app.MapDesktopAccountAuth();
app.MapAccountProfilePhotos();
// ADR-0100: a partilha entre contas fica DESLIGADA por omissão (rotas inexistentes -> 404) até as validações de segurança estarem concluídas.
var sharingEnabled = app.Configuration.GetValue<bool>("PocketVault:Sharing:Enabled");
// As rotas Desktop têm chave própria: versões anteriores da aplicação enviavam as notas sem avisar.
var desktopSharing = sharingEnabled && app.Configuration.GetValue<bool>("PocketVault:Sharing:DesktopEnabled");
if (sharingEnabled) app.MapAccountSharing(desktopSharing, initialVaultId);
if (!desktopSharing) app.MapAccountSharingDisabled();
app.MapPasskeyAuth();
// ADR-0111: entrar com Google fica DESLIGADO por omissão (rotas inexistentes -> 404) até haver credenciais do Google.
if (app.Configuration.GetValue<bool>("PocketVault:ExternalLogin:Enabled")) app.MapExternalLogin();
// ADR-0113: relé do prefixo (5 caracteres) para o Pwned Passwords; desligado por omissão (pedido de saída para terceiros).
if (app.Configuration.GetValue<bool>("PocketVault:Security:PwnedRelayEnabled")) app.MapPwnedRange();
app.MapExtensionAuthorization(app.Services.GetRequiredService<ExtensionAuthOptions>());
app.MapDesktopClientAuth();
app.MapAdminAuth();
app.MapAdminBeta();
app.MapAdminKpis();
app.MapAdminCustomers();
app.MapDesktopBetaDownload(builder.Configuration);

app.MapPocketVaultFeedback();
app.MapGet("/health/live", () => Results.NoContent()).AllowAnonymous();
app.MapGet("/health/ready", () => schemaServingLease is { IsHealthy: false }
    ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
    : Results.NoContent()).AllowAnonymous();

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = marketingFiles,
    // Só conteúdo público da landing; os recursos com hash são tratados por UseHashedAssetCaching.
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache"
});
app.MapStaticAssets();
app.MapPocketVaultMarketingPages(marketingFiles);
// /vault-demo é só a superfície de demonstração usada para gravar os tutoriais do Centro de Ajuda: fechada por omissão,
// só se abre num ambiente isolado com PocketVault:Web:DemoRouteEnabled=true (o produto real nunca a serve).
var demoRouteEnabled = builder.Configuration.GetValue<bool>("PocketVault:Web:DemoRouteEnabled");
app.Use(async (context, next) =>
{
    if (!demoRouteEnabled && context.Request.Path.StartsWithSegments("/vault-demo", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});
app.MapRazorComponents<App>();

await app.RunAsync();

public partial class Program { }
