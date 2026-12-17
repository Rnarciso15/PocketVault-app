// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.IntegrationTests;
using WebProgram = global::Program;

namespace PocketVault.LoadTestHost;

/// <summary>
/// Arranca o PocketVault.Web para teste de carga: Kestrel só em 127.0.0.1, ambiente Testing, uma base criada dentro de uma
/// LocalDB privada e descartável (a mesma fixture dos testes de integração) e um endpoint de semente/verificação que
/// existe apenas neste processo (<see cref="LoadTestMiddleware"/>). Recusa arrancar fora destas condições.
/// </summary>
public static class LoadTestHostApplication
{
    public static async Task<int> Main(string[] args)
    {
        try { return await RunAsync(args); }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine("RECUSADO: " + error.Message);
            return 2;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        var options = HostOptions.Parse(args);
        RefuseUnsafeEnvironment();

        // Alvo SQL: LocalDB privada «PocketVaultEmailProof_<guid>» com manifesto de execução (Prepare-DisposableLocalDb.ps1) OU,
        // no modo contentor (LOADTEST_CONTAINER=1), o serviço «sqlserver» da rede Docker privada do compose de carga.
        var containerMode = ContainerSqlTarget.IsRequested();
        ISqlRunDatabase database;
        if (containerMode) database = await ContainerSqlTarget.CreateAsync();
        else
        {
            var target = SqlServerTestTarget.FromEnvironment();
            if (!target.IsLocalDb || !target.DataSource.StartsWith(@"(localdb)\PocketVaultEmailProof_", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("O alvo SQL tem de ser uma LocalDB descartável preparada por Prepare-DisposableLocalDb.ps1.");
            database = new LocalDbRunDatabase(new SqlServerDisposableFixture(target));
        }

        var documentsPath = options.DocumentsPath ?? Path.Combine(Path.GetTempPath(), "PocketVaultLoadTest", Guid.NewGuid().ToString("N"));
        WebApplicationFactory<WebProgram>? factory = null;
        var control = new LoadTestControl(options.QuotaBytes);
        try
        {
            await database.InitializeAsync();
            // A fixture usa Pooling=false (ligações de fixture). O host usa a mesma instância e base mas com pool, como em produção.
            var hostBuilder = new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = true, MaxPoolSize = database.MaxPoolSize };
            // Ensaio de falha da base: LOADTEST_POOL_BLOCKING=never testa PoolBlockingPeriod=NeverBlock (por omissão o SqlClient bloqueia o pool até 60 s depois de uma falha de ligação).
            if (Environment.GetEnvironmentVariable("LOADTEST_POOL_BLOCKING") == "never") hostBuilder.PoolBlockingPeriod = PoolBlockingPeriod.NeverBlock;
            var hostConnection = hostBuilder.ConnectionString;
            if (!containerMode) AssertLocalDbConnection(hostConnection);
            control.ConnectionString = hostConnection;
            await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(hostConnection)).MigrateAsync();

            Directory.CreateDirectory(documentsPath);
            control.DocumentsPath = documentsPath;
            ApplySafeEnvironment(hostConnection, documentsPath);

            var webRoot = FindWebProjectRoot();
            factory = new WebApplicationFactory<WebProgram>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseContentRoot(webRoot);
                builder.ConfigureLogging(logging =>
                {
                    logging.SetMinimumLevel(Enum.TryParse<LogLevel>(Environment.GetEnvironmentVariable("LOADTEST_LOG_LEVEL"), true, out var testLogLevel) ? testLogLevel : LogLevel.Warning);
                    logging.AddProvider(new ErrorCountingLoggerProvider(control));
                });
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:PocketVaultAuth"] = hostConnection,
                    ["Vault:WritesEnabled"] = "true",
                    ["Vault:DocumentsPath"] = documentsPath,
                    ["Vault:ReplicaSource"] = "Store"
                }));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<ICloudEntitlementSource>();
                    services.AddSingleton<ICloudEntitlementSource>(new LoadTestEntitlementSource(options.QuotaBytes));
                    services.AddSingleton(control); services.AddOpenApi();
                    services.AddSingleton<Microsoft.AspNetCore.Diagnostics.IExceptionHandler, ExceptionKindObserver>();
                    services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, LoadTestStartupFilter>();
                });
            });
            // Em contentor o host escuta em todas as interfaces do contentor (a rede é privada e nenhuma porta é publicada);
            // os endpoints /__loadtest continuam a responder só a loopback (o k6 partilha o espaço de rede do contentor Web).
            factory.UseKestrel(kestrel => kestrel.Listen(containerMode ? IPAddress.Any : IPAddress.Loopback, options.Port));
            factory.StartServer();

            var address = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses
                .Select(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null)
                .SingleOrDefault(uri => uri is not null && uri.Scheme == Uri.UriSchemeHttp);
            if (address is null || !IPAddress.TryParse(address.Host, out var host) || (!containerMode && !IPAddress.IsLoopback(host)))
                throw new InvalidOperationException("O host não expôs um único listener HTTP em loopback.");

            Console.WriteLine($"READY {address.GetLeftPart(UriPartial.Authority)}");
            Console.WriteLine($"DATABASE {database.DatabaseName}");
            Console.Out.Flush();

            using var cancel = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; control.RequestShutdown(); };
            await control.ShutdownRequested.WaitAsync(cancel.Token);
            return 0;
        }
        finally
        {
            if (factory is not null) await factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            try { await database.DisposeAsync(); }
            catch (Exception) { /* A instância LocalDB inteira é apagada por Run-LoadTest.ps1. */ }
            TryDeleteDocuments(documentsPath, options.DocumentsPath is null);
        }
    }

    private static void RefuseUnsafeEnvironment()
    {
        foreach (var name in new[] { "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(value) && !value.Equals("Testing", StringComparison.OrdinalIgnoreCase)
                && !value.Equals("Staging", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{name}={value} não é permitido; o host de carga usa sempre Testing (nunca Development nem Production).");
        }
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Testing");
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Testing");
    }

    private static void AssertLocalDbConnection(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        if (!builder.DataSource.StartsWith(@"(localdb)\PocketVaultEmailProof_", StringComparison.OrdinalIgnoreCase)
            || !builder.IntegratedSecurity || !builder.InitialCatalog.StartsWith("PocketVaultTest_", StringComparison.Ordinal))
            throw new InvalidOperationException("A connection string do host não é uma base de teste numa LocalDB descartável.");
    }

    /// <summary>
    /// O Program lê parte da configuração antes de o host de teste aplicar a sua; só variáveis de ambiente chegam a tempo.
    /// Fixa valores seguros: sem email, Stripe, licenças, bootstrap nem ligações herdadas do computador.
    /// </summary>
    private static void ApplySafeEnvironment(string connectionString, string documentsPath)
    {
        var values = new Dictionary<string, string>
        {
            ["ConnectionStrings__PocketVaultAuth"] = connectionString,
            ["ConnectionStrings__PocketVaultAuthMigration"] = "",
            ["ConnectionStrings__MonsterAspTesting"] = "",
            ["Vault__WritesEnabled"] = "true",
            ["Vault__DocumentsPath"] = documentsPath,
            ["Vault__ReplicaSource"] = "Store",
            ["PocketVault__Email__DeliveryEnabled"] = "false",
            ["PocketVault__Distribution__DesktopBetaDownloadEnabled"] = "false",
            ["PocketVault__SqlServer__AllowSchemaModificationPrivileges"] = "false",
            ["PocketVault__Auth__OwnerBootstrapCode"] = "",
            ["PocketVault__Auth__OwnerBootstrapCodeExpiresUtc"] = "",
            ["PocketVault__Billing__Stripe__SecretKey"] = "",
            ["PocketVault__Billing__Stripe__WebhookSecret"] = "",
            ["PocketVault__Billing__Stripe__Mode"] = "",
            ["PocketVault__Billing__Sandbox__Enabled"] = "false",
            ["PocketVault__Billing__Sandbox__SchemaTargetDatabase"] = "",
            ["PocketVault__Licensing__Sandbox__LifetimePrivateKeyPkcs8Base64"] = "",
            ["PocketVault__Licensing__Sandbox__LifetimeKeyId"] = "",
            ["PocketVault__Licensing__Sandbox__CloudPrivateKeyPkcs8Base64"] = "",
            ["PocketVault__Licensing__Sandbox__CloudKeyId"] = "",
            ["StripeCheckout__SecretKey"] = "",
            ["StripeCheckout__Enabled"] = "false"
        };
        foreach (var (name, value) in values) Environment.SetEnvironmentVariable(name, value);
    }

    private static string FindWebProjectRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "PocketVault.Web", "PocketVault.Web.csproj");
            if (File.Exists(candidate)) return Path.GetDirectoryName(candidate)!;
        }
        throw new InvalidOperationException("Não foi possível localizar src/PocketVault.Web a partir do host de carga.");
    }

    private static void TryDeleteDocuments(string path, bool createdHere)
    {
        // Só apaga a pasta que este processo criou, sob %TEMP%\PocketVaultLoadTest, e nunca através de um link.
        try
        {
            var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PocketVaultLoadTest"));
            var full = Path.GetFullPath(path);
            if (createdHere && Directory.Exists(full) && full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && new DirectoryInfo(full).LinkTarget is null)
                Directory.Delete(full, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed record HostOptions(int Port, string? DocumentsPath, long QuotaBytes)
    {
        public static HostOptions Parse(string[] args)
        {
            var port = 5290;
            string? documents = null;
            var quota = 5_000_000_000L;
            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--port" when i + 1 < args.Length && int.TryParse(args[++i], out var p) && p is > 1023 and < 65536: port = p; break;
                    case "--documents-path" when i + 1 < args.Length: documents = args[++i]; break;
                    case "--quota-bytes" when i + 1 < args.Length && long.TryParse(args[++i], out var q) && q > 0: quota = q; break;
                    default: throw new InvalidOperationException($"Argumento inválido ou em falta: {args[i]}");
                }
            }
            return new HostOptions(port, documents, quota);
        }
    }
}
