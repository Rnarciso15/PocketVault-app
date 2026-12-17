// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Text;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

var mode = args[0]; var db = args[1]; var pwd = Encoding.UTF8.GetBytes("Sintetica-Pass-Probe-2026!");
var repo = new SqliteVaultRepository(db);
var svc = new VaultService(repo, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
LoginEntry E(int i) => new(Guid.Empty, $"Sintetico {i}", $"user{i}@exemplo.invalid", $"pw-sintetica-{i}-{new string('x', 200)}", "https://exemplo.invalid", "", null, [], false, 0);
var sw = Stopwatch.StartNew();
if (mode == "create")
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(db))!);
    await svc.CreateAsync(pwd); Console.WriteLine($"create {sw.ElapsedMilliseconds} ms"); sw.Restart();
    using var a = await svc.OpenAsync(pwd); Console.WriteLine($"unlock(Argon2id+open) {sw.ElapsedMilliseconds} ms");
    sw.Restart(); for (int i = 0; i < 20; i++) await svc.CreateEntryAsync(a, E(i));
    Console.WriteLine($"20 commits {sw.ElapsedMilliseconds} ms ({sw.ElapsedMilliseconds/20.0:F1} ms/commit)");
}
else if (mode == "writer")
{
    var ack = args[2]; using var a = await svc.OpenAsync(pwd);
    for (int i = 1000; ; i++) { await svc.CreateEntryAsync(a, E(i)); File.WriteAllText(ack, i.ToString()); }
}
else if (mode == "verify")
{
    using var a = await svc.OpenAsync(pwd);
    var all = await svc.ReadEntriesAsync(a);
    string ic;
    using (var c = new SqliteConnection($"Data Source={db};Mode=ReadWrite;Pooling=False")) { c.Open(); var cmd = c.CreateCommand(); cmd.CommandText = "PRAGMA integrity_check"; ic = (string)cmd.ExecuteScalar()!; }
    var journals = Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(db))!, "*-journal").Length;
    Console.WriteLine($"entries={all.Count} max={all.Where(e=>e.Name.StartsWith("Sintetico")).Select(e=>int.Parse(e.Name[10..])).DefaultIfEmpty(-1).Max()} integrity={ic} journalFilesLeft={journals} openMs={sw.ElapsedMilliseconds}");
}
