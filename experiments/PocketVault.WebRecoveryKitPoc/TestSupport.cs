// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>Base LocalDB descartável, uma por teste. Esquema legado criado como em produção; a migração aditiva é um passo à parte.</summary>
public sealed class PocDb : IDisposable
{
    private const string Master = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Initial Catalog=master;Encrypt=False;TrustServerCertificate=True;Connect Timeout=30";
    private readonly string _name = "PocketVaultKitPoc_" + Guid.NewGuid().ToString("N");

    public string ConnectionString => $@"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Initial Catalog={_name};Encrypt=False;TrustServerCertificate=True;Pooling=False;Connect Timeout=30";
    public PocLog Log { get; } = new();

    public PocDb(bool additive)
    {
        using (var c = new SqlConnection(Master))
        {
            c.Open();
            using var cmd = new SqlCommand($"CREATE DATABASE [{_name}]", c);
            cmd.ExecuteNonQuery();
        }
        PocSqlServer.Execute(ConnectionString, PocSqlServer.LegacyDdl);
        if (additive) PocSqlServer.ApplyAdditiveMigration(ConnectionString);
    }

    public PocSqlServer Server() => new(ConnectionString, Log);

    public static PocClient Client(IPocServer server, PocSession session, PocketVault.Core.Cryptography.KdfParameters? kdf = null, Dictionary<Guid, int>? highWater = null) =>
        new(server, session, new Argon2idKeyDerivationService(), new AesGcmCryptoService(), kdf, highWater);

    public void Dispose()
    {
        try
        {
            using var c = new SqlConnection(Master);
            c.Open();
            using var cmd = new SqlCommand($"ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_name}]", c);
            cmd.ExecuteNonQuery();
        }
        catch (SqlException) { /* limpeza best-effort de uma base descartável */ }
    }
}

/// <summary>Tudo o que atravessa a fronteira cliente→servidor (pedidos e respostas) e o que o servidor regista.</summary>
public sealed class RecordingServer(IPocServer inner, PocLog log) : IPocServer
{
    /// <summary>Instantâneo no momento da chamada (o cliente zera os seus buffers logo a seguir).</summary>
    public List<(string Call, (List<byte[]> Raw, string Text) Flat)> Requests { get; } = [];
    public List<(List<byte[]> Raw, string Text)> Responses { get; } = [];

    private T Seen<T>(string call, object request, Func<T> run)
    {
        Requests.Add((call, Snapshot(request)));
        var result = run();
        Responses.Add(Snapshot(result));
        log.Write($"wire {call} -> {(result is Outcome o ? o.ToString() : "data")}");
        return result;
    }

    public Outcome InitializeHeader(PocSession s, HeaderDto h) => Seen("InitializeHeader", h, () => inner.InitializeHeader(s, h));
    public HeaderDto? GetHeader(PocSession s, Guid v) => Seen("GetHeader", v, () => inner.GetHeader(s, v));
    public Outcome PutRecord(PocSession s, Guid v, RecordDto r, long e) => Seen("PutRecord", r, () => inner.PutRecord(s, v, r, e));
    public IReadOnlyList<RecordDto> GetRecords(PocSession s, Guid v) => Seen("GetRecords", v, () => inner.GetRecords(s, v));
    public Challenge? IssueChallenge(PocSession s, Guid v) => Seen("IssueChallenge", v, () => inner.IssueChallenge(s, v));
    public Outcome StageKit(PocSession s, StageKitRequest r) => Seen("StageKit", r, () => inner.StageKit(s, r));
    public Outcome ActivateKit(PocSession s, Guid v, long g, KitSignature p) => Seen("ActivateKit", (v, g, p), () => inner.ActivateKit(s, v, g, p));
    public Outcome RevokeImmatureKit(PocSession s, Guid v) => Seen("RevokeImmatureKit", v, () => inner.RevokeImmatureKit(s, v));
    public Outcome WithdrawPendingKit(PocSession s, Guid v) => Seen("WithdrawPendingKit", v, () => inner.WithdrawPendingKit(s, v));
    public IReadOnlyList<KitPublic> GetKits(PocSession s, Guid v) => Seen("GetKits", v, () => inner.GetKits(s, v));
    public byte[]? RecoverySignatureSent { get; private set; }
    public RecoverRequest? LastRecoverRequest { get; private set; }

    public Outcome RecoverHeader(PocSession s, RecoverRequest r)
    {
        RecoverySignatureSent = r.Proof.Signature.ToArray();
        LastRecoverRequest = r with { Proof = new KitSignature(r.Proof.ChallengeId, r.Proof.Signature.ToArray()) };
        return Seen("RecoverHeader", r, () => inner.RecoverHeader(s, r));
    }

    private static (List<byte[]> Raw, string Text) Snapshot(object? value)
    {
        var (raw, text) = Flatten(value);
        return ([.. raw.Select(b => b.ToArray())], text);
    }

    /// <summary>Todos os bytes e textos observáveis de uma chamada (campos binários e JSON), para pesquisa de segredos.</summary>
    public static (List<byte[]> Raw, string Text) Flatten(object? value)
    {
        var raw = new List<byte[]>();
        Walk(value, raw);
        return (raw, JsonSerializer.Serialize(value, value?.GetType() ?? typeof(object)));
    }

    private static void Walk(object? v, List<byte[]> raw)
    {
        switch (v)
        {
            case null: return;
            case byte[] b: raw.Add(b); return;
            case string s: raw.Add(Encoding.UTF8.GetBytes(s)); return;
            case Guid g: raw.Add(g.ToByteArray()); raw.Add(Encoding.UTF8.GetBytes(g.ToString())); return;
            case IEnumerable items:
                foreach (var item in items) Walk(item, raw);
                return;
        }
        var t = v.GetType();
        if (t.IsPrimitive || t.IsEnum) return;
        if (t.IsGenericType && t.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal))
        {
            foreach (var f in t.GetFields()) Walk(f.GetValue(v), raw);
            return;
        }
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetIndexParameters().Length == 0) Walk(p.GetValue(v), raw);
    }
}

/// <summary>Procura um segredo em várias codificações (bytes, hex, base64, base64url, base32 do kit).</summary>
public static class LeakScanner
{
    public static IEnumerable<byte[]> Needles(byte[] secret, string? kitCode = null)
    {
        yield return secret;
        yield return Encoding.ASCII.GetBytes(Convert.ToHexString(secret));
        yield return Encoding.ASCII.GetBytes(Convert.ToHexString(secret).ToLowerInvariant());
        yield return Encoding.ASCII.GetBytes(Convert.ToBase64String(secret));
        yield return Encoding.ASCII.GetBytes(Convert.ToBase64String(secret).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
        if (kitCode is not null)
        {
            var compact = kitCode.Replace("-", "")[5..];
            yield return Encoding.ASCII.GetBytes(kitCode);
            yield return Encoding.ASCII.GetBytes(kitCode.ToLowerInvariant());
            yield return Encoding.ASCII.GetBytes(compact);
            yield return Encoding.ASCII.GetBytes(compact.ToLowerInvariant());
        }
    }

    public static bool Contains(IEnumerable<byte[]> haystackItems, string haystackText, byte[] secret, string? kitCode = null)
    {
        var items = haystackItems.ToList();
        foreach (var needle in Needles(secret, kitCode))
        {
            if (needle.Length < 8) continue;
            foreach (var item in items)
                if (item.AsSpan().IndexOf(needle) >= 0) return true;
            if (haystackText.Contains(Encoding.ASCII.GetString(needle), StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
