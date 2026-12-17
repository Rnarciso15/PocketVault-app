// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using PocketVault.Core.Recovery;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>Achados da segunda análise por IA (não é auditoria independente) transformados em cenários de ataque executáveis.</summary>
public sealed class AttackScenarioTests
{
    private const string Password = "synthetic-main-password-301";
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly PocSession Owner = new(AccountId, StepUp: true);
    private static readonly PocSession StolenCookie = new(AccountId, StepUp: false); // a mesma conta, sem reautenticação recente

    private static (PocClient Client, Guid VaultId, Dictionary<Guid, string> Entries) Seed(IPocServer server)
    {
        var client = PocDb.Client(server, Owner);
        var vaultId = client.CreateVault(Password);
        var entries = new Dictionary<Guid, string>();
        using var v = client.Unlock(vaultId, Password);
        var id = Guid.NewGuid();
        entries[id] = "synthetic entry";
        v.PutEntry(id, entries[id]);
        return (client, vaultId, entries);
    }

    /// <summary>O atacante gera o seu próprio kit (não conhece a VEK: o descriptor é lixo bem formado) e tenta ativá-lo.</summary>
    private static (Outcome Stage, Outcome Activate, byte[] Key, KitMaterial Kit) AttackerInstallsOwnKey(IPocServer server, PocSession session, Guid vaultId)
    {
        var header = server.GetHeader(session, vaultId)!;
        var key = RandomNumberGenerator.GetBytes(32);
        var recoveryId = Guid.NewGuid();
        var generation = server.GetKits(session, vaultId).DefaultIfEmpty().Max(k => k?.KitGeneration ?? 0) + 1;
        var descriptor = RecoveryKitCodec.Serialize(new RecoveryKitRecord(1, vaultId, header.VaultKeyId, recoveryId, (ulong)generation, RandomNumberGenerator.GetBytes(RecoveryKitCodec.WrappedVaultKeySize)));
        var kit = new KitMaterial(generation, recoveryId, descriptor, KitProof.PublicKey(key, vaultId, recoveryId));
        var stage = server.StageKit(session, new StageKitRequest(vaultId, kit, null));
        if (stage != Outcome.Ok) return (stage, Outcome.NotFound, key, kit);
        var ch = server.IssueChallenge(session, vaultId)!;
        using var signing = KitProof.SigningKey(key, vaultId, recoveryId);
        var message = KitProof.Message(ProofAction.ActivateKit, ch.Nonce, vaultId, header.Generation, recoveryId, generation, new byte[32], new byte[32]);
        var activate = server.ActivateKit(session, vaultId, generation, new KitSignature(ch.Id, KitProof.Sign(signing, message)));
        return (stage, activate, key, kit);
    }

    private static Outcome AttackerRecoversWithGarbage(IPocServer server, PocSession session, Guid vaultId, byte[] key, KitMaterial kit)
    {
        var header = server.GetHeader(session, vaultId)!;
        var garbage = header with { Generation = header.Generation + 1, Salt = RandomNumberGenerator.GetBytes(16), WrappedVaultKey = RandomNumberGenerator.GetBytes(60) };
        var newKit = kit with { KitGeneration = kit.KitGeneration + 1, RecoveryId = Guid.NewGuid() };
        newKit = newKit with
        {
            Descriptor = RecoveryKitCodec.Serialize(new RecoveryKitRecord(1, vaultId, header.VaultKeyId, newKit.RecoveryId, (ulong)newKit.KitGeneration, RandomNumberGenerator.GetBytes(126))),
            ProofPublicKey = KitProof.PublicKey(key, vaultId, newKit.RecoveryId)
        };
        var ch = server.IssueChallenge(session, vaultId)!;
        using var signing = KitProof.SigningKey(key, vaultId, kit.RecoveryId);
        var message = KitProof.Message(ProofAction.RecoverHeader, ch.Nonce, vaultId, header.Generation, kit.RecoveryId, kit.KitGeneration, KitProof.HeaderHash(garbage), KitProof.KitHash(newKit));
        return server.RecoverHeader(session, new RecoverRequest(vaultId, header.Generation, garbage, new KitSignature(ch.Id, KitProof.Sign(signing, message)), newKit));
    }

    private static void Backdate(string connectionString, Guid vaultId)
    {
        using var c = new SqlConnection(connectionString);
        c.Open();
        using var cmd = new SqlCommand("UPDATE vault_recovery_kits SET maturity_start_utc = DATEADD(HOUR,-2,SYSDATETIMEOFFSET()) WHERE vault_id=@v AND state=2", c);
        cmd.Parameters.AddWithValue("@v", vaultId);
        Assert.Equal(1, cmd.ExecuteNonQuery());
    }

    [Fact]
    public void AStolenCookieWithoutStepUpCannotInstallItsOwnKeyOnAVaultWithoutAKitNorBrickIt()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, entries) = Seed(server);

        var (stage, activate, key, kit) = AttackerInstallsOwnKey(server, StolenCookie, vaultId);
        Assert.Equal(Outcome.Ok, stage);                  // preparar é inofensivo (Pendente não autoriza nada)
        Assert.Equal(Outcome.StepUpRequired, activate);   // ativar a primeira chave exige reautenticação recente
        Assert.DoesNotContain(server.GetKits(Owner, vaultId), k => k.State == KitState.Active);
        Assert.Equal(Outcome.ProofRejected, AttackerRecoversWithGarbage(server, StolenCookie, vaultId, key, kit)); // sem kit ativo
        Assert.Equal(0, server.GetHeader(Owner, vaultId)!.Generation);
        using var still = client.Unlock(vaultId, Password);
        Assert.Equal(entries, still.ReadEntries());
    }

    [Fact]
    public void EvenAnAttackerWithStepUpCannotBrickTheVaultInsideTheMaturityWindowAndTheOwnerCanRevoke()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        server.KitMaturitySeconds = 3600; // o ADR recomenda 86400
        var (client, vaultId, entries) = Seed(server);
        var attacker = new PocSession(AccountId, StepUp: true); // pior caso: credenciais + MFA comprometidas

        var (stage, activate, key, kit) = AttackerInstallsOwnKey(server, attacker, vaultId);
        Assert.Equal((Outcome.Ok, Outcome.Ok), (stage, activate));
        Assert.Equal(Outcome.TooEarly, AttackerRecoversWithGarbage(server, attacker, vaultId, key, kit)); // janela de maturação
        Assert.Equal(0, server.GetHeader(Owner, vaultId)!.Generation);

        // O dono (que continua a abrir o cofre com a password) revoga o kit imaturo e cria o seu.
        Assert.Equal(Outcome.StepUpRequired, server.RevokeImmatureKit(StolenCookie, vaultId));
        Assert.Equal(Outcome.Ok, server.RevokeImmatureKit(Owner, vaultId));
        Assert.DoesNotContain(server.GetKits(Owner, vaultId), k => k.State == KitState.Active);
        string code;
        using (var v = client.Unlock(vaultId, Password))
        using (var prep = client.PrepareKit(v)) { code = prep.Code; client.ConfirmKit(v, prep, code); }
        // A chave do atacante já não autoriza nada.
        Assert.Equal(Outcome.ProofRejected, AttackerRecoversWithGarbage(server, attacker, vaultId, key, kit));
        using var open = client.Unlock(vaultId, Password);
        Assert.Equal(entries, open.ReadEntries());
        // Um kit MADURO nunca pode ser revogado por este caminho.
        Backdate(db.ConnectionString, vaultId);
        Assert.Equal(Outcome.Conflict, server.RevokeImmatureKit(Owner, vaultId));
    }

    [Fact]
    public void AFirstKitMaturesBeforeItCanRecoverButARotationWithProofInheritsTheMaturity()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        server.KitMaturitySeconds = 3600;
        var (client, vaultId, _) = Seed(server);
        string code1;
        using (var v = client.Unlock(vaultId, Password))
        using (var p = client.PrepareKit(v)) { code1 = p.Code; client.ConfirmKit(v, p, code1); }
        // Imediatamente: ainda imaturo.
        var ex = Assert.Throws<InvalidOperationException>(() => client.Recover(vaultId, code1, "synthetic-new-password-302"));
        Assert.Contains("TooEarly", ex.Message);
        Backdate(db.ConnectionString, vaultId);
        // Rotação com a prova do kit atual herda a maturidade: o kit novo recupera de imediato.
        string code2;
        using (var v = client.Unlock(vaultId, Password))
        using (var p = client.PrepareKit(v, Encoding.ASCII.GetBytes(code1))) { code2 = p.Code; client.ConfirmKit(v, p, code2); }
        var (rec, kit) = client.Recover(vaultId, code2, "synthetic-new-password-302");
        rec.Dispose(); kit.Dispose();
        Assert.Equal(1, server.GetHeader(Owner, vaultId)!.Generation);
    }

    [Fact]
    public void ActivationRequiresProofOfTheNewKeyAndTheClientRejectsAMismatchedStoredPublicKey()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, _) = Seed(server);
        using var vault = client.Unlock(vaultId, Password);
        using var prep = client.PrepareKit(vault);
        // Assinatura de outra chave (ou lixo) não ativa.
        var ch = server.IssueChallenge(Owner, vaultId)!;
        Assert.Equal(Outcome.ProofRejected, server.ActivateKit(Owner, vaultId, prep.KitGeneration, new KitSignature(ch.Id, new byte[64])));
        // Um servidor/base que troque a chave pública do Pendente é detetado antes de ativar: o kit nunca ficaria utilizável.
        using (var c = new SqlConnection(db.ConnectionString))
        {
            c.Open();
            using var cmd = new SqlCommand("UPDATE vault_recovery_kits SET proof_public_key=@k WHERE vault_id=@v AND state=1", c);
            cmd.Parameters.AddWithValue("@k", KitProof.PublicKey(RandomNumberGenerator.GetBytes(32), vaultId, Guid.NewGuid()));
            cmd.Parameters.AddWithValue("@v", vaultId);
            cmd.ExecuteNonQuery();
        }
        var error = Assert.Throws<InvalidOperationException>(() => client.ConfirmKit(vault, prep, prep.Code));
        Assert.Contains("chave de prova", error.Message);
        Assert.DoesNotContain(server.GetKits(Owner, vaultId), k => k.State == KitState.Active);
    }

    [Fact]
    public void TheGenerationHighWaterMarkSurvivesAPageReloadWhenPersisted()
    {
        using var db = new PocDb(additive: true);
        var inner = db.Server();
        var (web, vaultId, _) = Seed(inner);
        string code;
        using (var v = web.Unlock(vaultId, Password))
        using (var p = web.PrepareKit(v)) { code = p.Code; web.ConfirmKit(v, p, code); }
        var storage = new Dictionary<Guid, int>(); // «localStorage» (não é segredo)
        var (rec, kit) = web.Recover(vaultId, code, "synthetic-new-password-303");
        rec.Dispose(); kit.Dispose();
        using (PocDb.Client(inner, Owner, highWater: storage).Unlock(vaultId, "synthetic-new-password-303")) { }
        Assert.Equal(1, storage[vaultId]);

        // «Recarrega a página»: instância nova, mesmo armazenamento; o servidor serve a geração 0 (password antiga).
        var reloaded = PocDb.Client(new DowngradeAdapter(inner, db.ConnectionString), Owner, highWater: storage);
        Assert.Throws<InvalidOperationException>(() => reloaded.Unlock(vaultId, Password));
        // Sem persistência (estado só em memória) a regressão passaria: é isto que a persistência corrige.
        var amnesiac = PocDb.Client(new DowngradeAdapter(inner, db.ConnectionString), Owner);
        using var regressed = amnesiac.Unlock(vaultId, Password);
        Assert.Equal(0, regressed.Header.Generation);
    }

    private sealed class DowngradeAdapter(PocSqlServer inner, string cs) : IPocServer
    {
        public Outcome InitializeHeader(PocSession s, HeaderDto h) => inner.InitializeHeader(s, h);
        public HeaderDto? GetHeader(PocSession s, Guid v) => PocSqlServer.ReadLegacyHeader(cs, v);
        public Outcome PutRecord(PocSession s, Guid v, RecordDto r, long e) => inner.PutRecord(s, v, r, e);
        public IReadOnlyList<RecordDto> GetRecords(PocSession s, Guid v) => inner.GetRecords(s, v);
        public Challenge? IssueChallenge(PocSession s, Guid v) => inner.IssueChallenge(s, v);
        public Outcome StageKit(PocSession s, StageKitRequest r) => inner.StageKit(s, r);
        public Outcome ActivateKit(PocSession s, Guid v, long g, KitSignature p) => inner.ActivateKit(s, v, g, p);
        public Outcome WithdrawPendingKit(PocSession s, Guid v) => inner.WithdrawPendingKit(s, v);
        public Outcome RevokeImmatureKit(PocSession s, Guid v) => inner.RevokeImmatureKit(s, v);
        public IReadOnlyList<KitPublic> GetKits(PocSession s, Guid v) => inner.GetKits(s, v);
        public Outcome RecoverHeader(PocSession s, RecoverRequest r) => inner.RecoverHeader(s, r);
    }

    [Fact]
    public void TheNumberOfActiveChallengesPerAccountAndVaultIsCapped()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (_, vaultId, _) = Seed(server);
        for (var i = 0; i < server.MaxActiveChallenges; i++) Assert.NotNull(server.IssueChallenge(Owner, vaultId));
        Assert.Null(server.IssueChallenge(Owner, vaultId));
    }
}
