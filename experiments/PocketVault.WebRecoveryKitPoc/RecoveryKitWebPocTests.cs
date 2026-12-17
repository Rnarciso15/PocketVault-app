// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>Todos os dados são sintéticos. Cada teste usa uma base LocalDB descartável.</summary>
public sealed class RecoveryKitWebPocTests
{
    private const string Password = "synthetic-main-password-001";
    private const string NewPassword = "synthetic-new-password-002";
    private static readonly PocSession Alice = new(Guid.NewGuid(), StepUp: true);

    private static (PocClient Client, Guid VaultId, Dictionary<Guid, string> Entries) Seed(IPocServer server)
    {
        var client = PocDb.Client(server, Alice);
        var vaultId = client.CreateVault(Password);
        var entries = new Dictionary<Guid, string>();
        using var vault = client.Unlock(vaultId, Password);
        for (var i = 0; i < 3; i++)
        {
            var id = Guid.NewGuid();
            entries[id] = $"synthetic entry #{i} for user{i}@example.invalid";
            vault.PutEntry(id, entries[id]);
        }
        return (client, vaultId, entries);
    }

    /// <summary>Prepara e confirma o kit; devolve o código (que no produto só o utilizador vê).</summary>
    private static string ActivateKit(PocClient client, Guid vaultId, string password, string? currentCode = null)
    {
        using var vault = client.Unlock(vaultId, password);
        using var prep = client.PrepareKit(vault, currentCode is null ? null : Encoding.ASCII.GetBytes(currentCode));
        var code = prep.Code;
        client.ConfirmKit(vault, prep, code);
        return code;
    }

    private static byte[] HeaderFingerprint(string connectionString, Guid vaultId)
    {
        using var c = new SqlConnection(connectionString);
        c.Open();
        using var cmd = new SqlCommand("SELECT format_version, schema_version, kdf_algorithm, kdf_memory_kib, kdf_iterations, kdf_parallelism, salt, vault_key_id, wrapped_vault_key FROM vault_headers WHERE vault_id=@v", c);
        cmd.Parameters.AddWithValue("@v", vaultId);
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var i = 0; i < r.FieldCount; i++)
            h.AppendData(r.GetValue(i) switch { byte[] b => b, Guid g => g.ToByteArray(), var o => Encoding.UTF8.GetBytes(Convert.ToString(o)!) });
        return h.GetHashAndReset();
    }

    private static byte[] RecordsFingerprint(IPocServer server, Guid vaultId)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var r in server.GetRecords(Alice, vaultId).OrderBy(r => r.RecordId))
        {
            h.AppendData(r.RecordId.ToByteArray());
            h.AppendData(r.Envelope);
        }
        return h.GetHashAndReset();
    }

    // ---- 1. O servidor não recupera autonomamente ---------------------------------------------------------------

    [Fact]
    public void AServerWithTheWholeDatabaseAndAValidSessionCannotRecoverAnything()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);
        var code = ActivateKit(client, vaultId, Password);

        var active = server.GetKits(Alice, vaultId).Single(k => k.State == KitState.Active);
        var header = server.GetHeader(Alice, vaultId)!;
        // O atacante-servidor tem tudo o que está na base: descriptor, chave PÚBLICA de prova, cabeçalho, registos...
        var dump = PocSqlServer.DumpAllBinaryColumns(db.ConnectionString);
        var publicKey = dump.Single(b => b.Length == 65);

        // ...e uma sessão de conta válida, mas não tem o kit nem a password. Tenta forjar provas:
        var fakeKit = new KitMaterial(active.KitGeneration + 1, Guid.NewGuid(), active.Descriptor, publicKey);
        using var attackerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var newHeader = header with { Generation = 1, Salt = RandomNumberGenerator.GetBytes(16) };
        foreach (var forge in new Func<Challenge, byte[]>[]
        {
            ch => RandomNumberGenerator.GetBytes(64),
            ch => new byte[64],
            ch => KitProof.Sign(attackerKey, KitProof.Message(ProofAction.RecoverHeader, ch.Nonce, vaultId, 0, active.RecoveryId, active.KitGeneration, KitProof.HeaderHash(newHeader), KitProof.KitHash(fakeKit))),
        })
        {
            var ch = server.IssueChallenge(Alice, vaultId)!;
            var request = new RecoverRequest(vaultId, header.Generation, newHeader, new KitSignature(ch.Id, forge(ch)), fakeKit);
            Assert.Equal(Outcome.ProofRejected, server.RecoverHeader(Alice, request));
        }
        // A chave pública (que está na base) não assina nada por si: não há segredo reutilizável a roubar da base.

        // Nenhum valor guardado decifra os registos nem o descriptor.
        var recordEnvelope = CryptoEnvelopeCodec.Deserialize(server.GetRecords(Alice, vaultId)[0].Envelope, vaultId);
        var crypto = new AesGcmCryptoService();
        foreach (var candidate in dump.Where(b => b.Length == 32))
            Assert.ThrowsAny<Exception>(() => crypto.Decrypt(recordEnvelope, candidate));

        // Outra conta (mesmo com sessão válida) não pode tocar neste cofre.
        var mallory = new PocSession(Guid.NewGuid());
        Assert.Null(server.GetHeader(mallory, vaultId));
        Assert.Empty(server.GetKits(mallory, vaultId));
        Assert.Equal(Outcome.Forbidden, server.StageKit(mallory, new StageKitRequest(vaultId, fakeKit, null)));
        Assert.Null(server.IssueChallenge(mallory, vaultId));
        Assert.Equal(Outcome.Forbidden, server.RecoverHeader(mallory, new RecoverRequest(vaultId, 0, header, new KitSignature(Guid.NewGuid(), new byte[64]), fakeKit)));

        // O cofre continua intacto.
        using var still = client.Unlock(vaultId, Password);
        Assert.Equal(entries, still.ReadEntries());
    }

    [Fact]
    public void AnAccountSessionAloneCannotReplaceAnActiveKit()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, _) = Seed(server);
        var code = ActivateKit(client, vaultId, Password);

        using var vault = client.Unlock(vaultId, Password);
        // Rodar o kit sem prova do kit atual é recusado (a sessão da conta não decide sozinha).
        Assert.Throws<InvalidOperationException>(() => client.PrepareKit(vault));
        Assert.Single(server.GetKits(Alice, vaultId), k => k.State == KitState.Active);
        Assert.DoesNotContain(server.GetKits(Alice, vaultId), k => k.State == KitState.Pending);
        // Com a prova do kit atual, a rotação é aceite (e continua a exigir confirmação).
        using var prep = client.PrepareKit(vault, Encoding.ASCII.GetBytes(code));
        Assert.Contains(server.GetKits(Alice, vaultId), k => k.State == KitState.Pending);
    }

    // ---- 2. A recuperação funciona -------------------------------------------------------------------------------

    [Fact]
    public void ForgottenPasswordIsRecoveredWithTheKitAndNothingIsLost()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);
        var code = ActivateKit(client, vaultId, Password);
        var legacyBefore = HeaderFingerprint(db.ConnectionString, vaultId);
        var recordsBefore = RecordsFingerprint(server, vaultId);

        var (recovered, newKit) = client.Recover(vaultId, code, NewPassword);
        using (recovered)
        using (newKit)
        {
            Assert.Equal(entries, recovered.ReadEntries());
            Assert.Equal(1, server.GetHeader(Alice, vaultId)!.Generation);
            Assert.NotEqual(code, newKit.Code);
            // O novo kit está Pendente até ser confirmado; o antigo já não autoriza nada.
            Assert.Contains(server.GetKits(Alice, vaultId), k => k.State == KitState.Pending);
            Assert.DoesNotContain(server.GetKits(Alice, vaultId), k => k.State == KitState.Active);
            Assert.ThrowsAny<Exception>(() => client.Recover(vaultId, code, "another-synthetic-password-003"));
            client.ConfirmKit(recovered, newKit, newKit.Code);
        }
        // Password nova abre; password antiga já não abre o cabeçalho ativo.
        using (var again = client.Unlock(vaultId, NewPassword)) Assert.Equal(entries, again.ReadEntries());
        Assert.ThrowsAny<Exception>(() => client.Unlock(vaultId, Password));
        // A linha legada nunca mudou, nem os registos cifrados (a VEK é a mesma: os registos não são reescritos).
        Assert.Equal(legacyBefore, HeaderFingerprint(db.ConnectionString, vaultId));
        Assert.Equal(recordsBefore, RecordsFingerprint(server, vaultId));
    }

    [Fact]
    public void ARecoveredVaultCanBeRecoveredAgainWithTheNewKit()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);
        var code1 = ActivateKit(client, vaultId, Password);
        var (r1, k1) = client.Recover(vaultId, code1, NewPassword);
        string code2;
        using (r1) using (k1) { code2 = k1.Code; client.ConfirmKit(r1, k1, code2); }
        var (r2, k2) = client.Recover(vaultId, code2, "third-synthetic-password-004");
        using (r2) using (k2) Assert.Equal(entries, r2.ReadEntries());
        Assert.Equal(2, server.GetHeader(Alice, vaultId)!.Generation);
    }

    [Fact]
    public void AWrongKitCodeNeverChangesAnything()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);
        ActivateKit(client, vaultId, Password);
        var wrong = RecoveryKitKeyCodec.Format(RandomNumberGenerator.GetBytes(32));
        Assert.ThrowsAny<Exception>(() => client.Recover(vaultId, wrong, NewPassword));
        Assert.Equal(0, server.GetHeader(Alice, vaultId)!.Generation);
        using var still = client.Unlock(vaultId, Password);
        Assert.Equal(entries, still.ReadEntries());
    }

    // ---- 3. Cofres existentes continuam acessíveis -------------------------------------------------------------

    [Fact]
    public void ExistingVaultsStayAccessibleBeforeDuringAndAfterTheAdditiveMigration()
    {
        using var db = new PocDb(additive: false); // como a produção hoje: só o esquema legado
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);
        var legacy = HeaderFingerprint(db.ConnectionString, vaultId);
        var records = RecordsFingerprint(server, vaultId);
        Assert.Equal(Outcome.Disabled, server.StageKit(Alice, new StageKitRequest(vaultId, new KitMaterial(1, Guid.NewGuid(), new byte[191], new byte[32]), null)));

        PocSqlServer.ApplyAdditiveMigration(db.ConnectionString);

        Assert.Equal(legacy, HeaderFingerprint(db.ConnectionString, vaultId));
        Assert.Equal(records, RecordsFingerprint(server, vaultId));
        Assert.Equal(0, server.GetHeader(Alice, vaultId)!.Generation); // sem kit nem recuperação, o cabeçalho legado é o ativo
        using (var vault = client.Unlock(vaultId, Password)) Assert.Equal(entries, vault.ReadEntries());
        // Sem kit, a recuperação não existe e recusa-se sem afetar nada (comportamento atual preservado).
        Assert.ThrowsAny<Exception>(() => client.Recover(vaultId, RecoveryKitKeyCodec.Format(RandomNumberGenerator.GetBytes(32)), NewPassword));
        using (var vault = client.Unlock(vaultId, Password)) Assert.Equal(entries, vault.ReadEntries());
        // Um cofre existente pode aderir ao kit mais tarde, sem reescrever o cabeçalho legado.
        ActivateKit(client, vaultId, Password);
        Assert.Equal(legacy, HeaderFingerprint(db.ConnectionString, vaultId));
    }

    [Fact]
    public void TheLegacyHeaderStaysWriteOnceAndGenerationsAreAppendOnly()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, _) = Seed(server);
        // Segunda inicialização do mesmo cofre: recusada (comportamento atual).
        Assert.Equal(Outcome.Conflict, server.InitializeHeader(Alice, server.GetHeader(Alice, vaultId)!));
        using (var c = new SqlConnection(db.ConnectionString))
        {
            c.Open();
            Assert.Throws<SqlException>(() => new SqlCommand("UPDATE vault_headers SET kdf_iterations = 2", c).ExecuteNonQuery());
            Assert.Throws<SqlException>(() => new SqlCommand("DELETE FROM vault_headers", c).ExecuteNonQuery());
        }
        var code = ActivateKit(client, vaultId, Password);
        var (r, k) = client.Recover(vaultId, code, NewPassword);
        using (r) using (k)
        using (var c = new SqlConnection(db.ConnectionString))
        {
            c.Open();
            Assert.Throws<SqlException>(() => new SqlCommand("UPDATE vault_header_generations SET generation = 9", c).ExecuteNonQuery());
            Assert.Throws<SqlException>(() => new SqlCommand("DELETE FROM vault_header_generations", c).ExecuteNonQuery());
            Assert.Throws<SqlException>(() => new SqlCommand("DELETE FROM vault_recovery_kits", c).ExecuteNonQuery());
        }
    }

    // ---- 4/5. Migração interrompível e reversível -------------------------------------------------------------------

    [Fact]
    public void InterruptionAtEveryStepLeavesTheVaultOpenableAndTheMigrationResumable()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);

        // (a) o cliente morre antes de enviar seja o que for: nada no servidor.
        using (var vault = client.Unlock(vaultId, Password)) { }
        Assert.Empty(server.GetKits(Alice, vaultId));

        // (b) o servidor falha a meio da transação de preparação: rollback completo.
        server.Fault = p => { if (p == "stage:before-commit") throw new IOException("simulated crash"); };
        using (var vault = client.Unlock(vaultId, Password)) Assert.Throws<IOException>(() => client.PrepareKit(vault));
        Assert.Empty(server.GetKits(Alice, vaultId));
        server.Fault = null;

        // (c) o cliente morre depois de preparar (Pendente) e antes de confirmar: o cofre abre; o Pendente não autoriza recuperação.
        string lostCode;
        using (var vault = client.Unlock(vaultId, Password))
        {
            var prep = client.PrepareKit(vault);
            lostCode = prep.Code;
            prep.Dispose(); // «fecha o separador»: o código perdeu-se, nunca foi confirmado
        }
        Assert.Single(server.GetKits(Alice, vaultId), k => k.State == KitState.Pending);
        Assert.ThrowsAny<Exception>(() => client.Recover(vaultId, lostCode, NewPassword)); // Pendente ≠ Ativo
        using (var vault = client.Unlock(vaultId, Password)) Assert.Equal(entries, vault.ReadEntries());

        // (d) retoma: nova preparação retira a pendente abandonada (fica auditável) e conclui.
        var goodCode = ActivateKit(client, vaultId, Password);
        Assert.Single(server.GetKits(Alice, vaultId), k => k.State == KitState.Active);
        Assert.DoesNotContain(server.GetKits(Alice, vaultId), k => k.State == KitState.Pending);

        // (e) falha a meio da transação de recuperação: nada muda (cabeçalho, kit).
        server.Fault = p => { if (p == "recover:before-commit") throw new IOException("simulated crash"); };
        Assert.Throws<IOException>(() => client.Recover(vaultId, goodCode, NewPassword));
        server.Fault = null;
        Assert.Equal(0, server.GetHeader(Alice, vaultId)!.Generation);
        Assert.Single(server.GetKits(Alice, vaultId), k => k.State == KitState.Active);
        using (var vault = client.Unlock(vaultId, Password)) Assert.Equal(entries, vault.ReadEntries());

        // (f) recuperação concluída, cliente morre antes de confirmar o NOVO kit: nova password abre, kit novo Pendente → retoma.
        var (rec, newKit) = client.Recover(vaultId, goodCode, NewPassword);
        newKit.Dispose();
        rec.Dispose();
        using (var vault = client.Unlock(vaultId, NewPassword))
        {
            Assert.Equal(entries, vault.ReadEntries());
            Assert.DoesNotContain(server.GetKits(Alice, vaultId), k => k.State == KitState.Active);
            using var prep = client.PrepareKit(vault); // o passo obrigatório regressa e recria o kit
            client.ConfirmKit(vault, prep, prep.Code);
        }
        Assert.Single(server.GetKits(Alice, vaultId), k => k.State == KitState.Active);
    }

    [Fact]
    public void TheMigrationIsReversibleUntilTheFirstRecoveryAndTheKillSwitchKeepsReadingGenerations()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);
        ActivateKit(client, vaultId, Password);
        var legacy = HeaderFingerprint(db.ConnectionString, vaultId);

        // Antes de qualquer recuperação: remover as tabelas aditivas devolve exatamente o estado legado, sem perda de dados.
        PocSqlServer.RollbackAdditiveMigration(db.ConnectionString);
        Assert.Equal(legacy, HeaderFingerprint(db.ConnectionString, vaultId));
        using (var v = client.Unlock(vaultId, Password)) Assert.Equal(entries, v.ReadEntries());
        PocSqlServer.ApplyAdditiveMigration(db.ConnectionString); // e pode ser reaplicada

        var code = ActivateKit(client, vaultId, Password);
        var (r, k) = client.Recover(vaultId, code, NewPassword);
        using (r) using (k) { }

        // Depois de recuperar, remover as tabelas devolveria a password antiga: recusado. O rollback seguro é desligar ESCRITAS.
        Assert.Throws<InvalidOperationException>(() => PocSqlServer.RollbackAdditiveMigration(db.ConnectionString));
        server.KitWritesEnabled = false;
        Assert.Equal(1, server.GetHeader(Alice, vaultId)!.Generation); // a leitura de gerações mantém-se
        using (var v = client.Unlock(vaultId, NewPassword)) Assert.Equal(entries, v.ReadEntries());
        Assert.Throws<InvalidOperationException>(() => client.Recover(vaultId, code, "x-synthetic-password-005"));
    }

    // ---- 6. Fugas -----------------------------------------------------------------------------------------------------

    [Fact]
    public void NoSecretCrossesTheWireIsLoggedOrStoredAndTheProofTokenOnlyTravelsInTheRecoveryRequest()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var wire = new RecordingServer(server, db.Log);
        var client = PocDb.Client(wire, Alice);
        var vaultId = client.CreateVault(Password);
        byte[] vek, kitKey1, kitKey2;
        string code1, code2;
        Guid recoveryId1;
        using (var vault = client.Unlock(vaultId, Password))
        {
            vault.PutEntry(Guid.NewGuid(), "synthetic secret note payload");
            vek = vault.Vek.ToArray();
            using var prep = client.PrepareKit(vault);
            code1 = prep.Code;
            kitKey1 = prep.Key.ToArray();
            client.ConfirmKit(vault, prep, prep.Code);
            recoveryId1 = server.GetKits(Alice, vaultId).Single(k => k.State == KitState.Active).RecoveryId;
        }
        var (rec, newKit) = client.Recover(vaultId, code1, NewPassword);
        using (rec)
        using (newKit)
        {
            code2 = newKit.Code;
            kitKey2 = newKit.Key.ToArray();
            client.ConfirmKit(rec, newKit, newKit.Code);
            Assert.True(client.VerifyActiveKit(rec, newKit.Code));
            Assert.False(client.VerifyActiveKit(rec, code1));
        }

        var secrets = new (string Name, byte[] Bytes, string? Code)[]
        {
            ("vek", vek, null), ("kit-key-1", kitKey1, code1), ("kit-key-2", kitKey2, code2),
            ("password", Encoding.UTF8.GetBytes(Password), null), ("new-password", Encoding.UTF8.GetBytes(NewPassword), null)
        };

        var calls = wire.Requests;
        var replies = wire.Responses;
        var logText = string.Join("\n", db.Log.Lines);
        var dump = PocSqlServer.DumpAllBinaryColumns(db.ConnectionString);

        foreach (var (name, bytes, code) in secrets)
        {
            foreach (var (call, flat) in calls)
                Assert.False(LeakScanner.Contains(flat.Raw, flat.Text, bytes, code), $"{name} apareceu num pedido {call}");
            foreach (var flat in replies)
                Assert.False(LeakScanner.Contains(flat.Raw, flat.Text, bytes, code), $"{name} apareceu numa resposta");
            Assert.False(LeakScanner.Contains([], logText, bytes, code), $"{name} apareceu no registo do servidor");
            Assert.False(LeakScanner.Contains(dump, "", bytes, code), $"{name} está guardado na base de dados");
        }

        // A assinatura de recuperação só viaja no pedido de recuperação; o escalar de prova e a chave do kit nunca aparecem.
        var recoverCall = calls.Single(c => c.Call == "RecoverHeader");
        var sig = wire.RecoverySignatureSent!;
        Assert.Equal(64, sig.Length);
        Assert.True(LeakScanner.Contains(recoverCall.Flat.Raw, recoverCall.Flat.Text, sig));
        foreach (var (call, flat) in calls.Where(c => c.Call != "RecoverHeader"))
            Assert.False(LeakScanner.Contains(flat.Raw, flat.Text, sig), $"assinatura apareceu em {call}");
        var scalar1 = KitProof.DeriveScalar(kitKey1, vaultId, recoveryId1);
        Assert.False(LeakScanner.Contains(dump, logText, scalar1));
        foreach (var (call, flat) in calls) Assert.False(LeakScanner.Contains(flat.Raw, flat.Text, scalar1), $"escalar apareceu em {call}");
        Assert.NotEqual(scalar1, kitKey1);
        // O registo do servidor contém só eventos e identificadores públicos.
        Assert.All(db.Log.Lines, l => Assert.Matches(@"^(header\.|record\.|kit\.|wire )", l));
    }

    // ---- 7. Concorrência e troca de descriptor -------------------------------------------------------------------------

    [Fact]
    public async Task TwoConcurrentRecoveriesWithTheSameBaseGenerationHaveExactlyOneWinner()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);
        var code = ActivateKit(client, vaultId, Password);

        async Task<bool> Try(string pw) => await Task.Run(() =>
        {
            try
            {
                var (r, k) = client.Recover(vaultId, code, pw);
                r.Dispose();
                k.Dispose();
                return true;
            }
            catch (Exception) { return false; }
        });
        var results = await Task.WhenAll(Try("concurrent-password-A-006"), Try("concurrent-password-B-007"));
        Assert.Equal(1, results.Count(x => x));
        Assert.Equal(1, server.GetHeader(Alice, vaultId)!.Generation);
        var winner = results[0] ? "concurrent-password-A-006" : "concurrent-password-B-007";
        using var open = client.Unlock(vaultId, winner);
        Assert.Equal(entries, open.ReadEntries());
    }

    [Fact]
    public void ADescriptorFromAnotherVaultIsRejectedByTheServer()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultA, _) = Seed(server);
        var vaultB = client.CreateVault("synthetic-other-password-008");
        KitMaterial fromA;
        using (var v = client.Unlock(vaultA, Password))
        using (client.PrepareKit(v))
        {
            var pending = server.GetKits(Alice, vaultA).Single();
            fromA = new KitMaterial(1, pending.RecoveryId, pending.Descriptor, new byte[32]);
        }
        Assert.Equal(Outcome.Invalid, server.StageKit(Alice, new StageKitRequest(vaultB, fromA, null)));
        Assert.Empty(server.GetKits(Alice, vaultB));
    }
}
