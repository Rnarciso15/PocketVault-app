// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography.X509Certificates;

if (args.Length != 3 || !int.TryParse(args[0], out var port) || port is < 1024 or > 65535)
{
    Console.Error.WriteLine("Uso: UpdateE2EServer <porta> <pasta-fixture> <certificado-pfx>");
    return 2;
}

var fixtureRoot = Path.GetFullPath(args[1]);
var certificatePath = Path.GetFullPath(args[2]);
var password = Environment.GetEnvironmentVariable("POCKETVAULT_E2E_TLS_PFX_PASSWORD");
if (string.IsNullOrEmpty(password) || !Directory.Exists(fixtureRoot) || !File.Exists(certificatePath))
{
    Console.Error.WriteLine("A configuração local do servidor E2E está incompleta.");
    return 2;
}

using var certificate = X509CertificateLoader.LoadPkcs12FromFile(certificatePath, password,
    X509KeyStorageFlags.EphemeralKeySet);
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(server => server.ListenLocalhost(port, listen => listen.UseHttps(certificate)));
var app = builder.Build();

app.MapGet("/PocketVaultUpdate.json", (HttpContext context) => SendFixtureAsync(context, fixtureRoot, "PocketVaultUpdate.json"));
app.MapGet("/PocketVaultUpdate.json.sig", (HttpContext context) => SendFixtureAsync(context, fixtureRoot, "PocketVaultUpdate.json.sig"));
app.MapGet("/PocketVaultSetup.exe", (HttpContext context) => SendFixtureAsync(context, fixtureRoot, "PocketVaultSetup.exe"));
app.MapFallback((HttpContext context) =>
{
    Console.WriteLine($"GET {SanitizedRoute(context.Request.Path)} 404 0");
    return Results.NotFound();
});

await app.RunAsync();
return 0;

static async Task SendFixtureAsync(HttpContext context, string fixtureRoot, string fileName)
{
    var path = Path.Combine(fixtureRoot, fileName);
    if (!File.Exists(path))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        Console.WriteLine($"GET /{fileName} 404 0");
        return;
    }

    var info = new FileInfo(path);
    context.Response.ContentLength = info.Length;
    context.Response.ContentType = "application/octet-stream";
    Console.WriteLine($"GET /{fileName} 200 {info.Length}");
    await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
        FileOptions.Asynchronous | FileOptions.SequentialScan);
    await stream.CopyToAsync(context.Response.Body, context.RequestAborted);
}

static string SanitizedRoute(PathString path) => path.Value is "/PocketVaultUpdate.json"
    or "/PocketVaultUpdate.json.sig" or "/PocketVaultSetup.exe" ? path.Value : "/unknown";
