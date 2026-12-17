// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>
/// Contrato de sincronização com gerações do cabeçalho. O «Desktop» é um segundo PocClient com cache própria sobre o mesmo
/// servidor (a conta é a mesma; o cofre é o mesmo; a VEK é a mesma). O sync só transporta registos cifrados e lê o cabeçalho ativo.
/// </summary>
public sealed class SyncContractTests
{
    private const string Password = "synthetic-main-password-201";
    private const string NewPassword = "synthetic-new-password-202";
    private static readonly PocSession Alice = new(Guid.NewGuid(), StepUp: true);

    private sealed class DowngradingServer(IPocServer inner, string connectionString) : IPocServer
    {
        public bool Downgrade { get; set; }
        public Outcome InitializeHeader(PocSession s, HeaderDto h) => inner.InitializeHeader(s, h);
        public HeaderDto? GetHeader(PocSession s, Guid v) => Downgrade ? PocSqlServer.ReadLegacyHeader(connectionString, v) : inner.GetHeader(s, v);
        public Outcome PutRecord(PocSession s, Guid v, RecordDto r, long e) => inner.PutRecord(s, v, r, e);
        public IReadOnlyList<RecordDto> GetRecords(PocSession s, Guid v) => inner.GetRecords(s, v);
        public Challenge? IssueChallenge(PocSession s, Guid v) => inner.IssueChallenge(s, v);
        public Outcome StageKit(PocSession s, StageKitRequest r) => inner.StageKit(s, r);
        public Outcome ActivateKit(PocSession s, Guid v, long g, KitSignature p) => inner.ActivateKit(s, v, g, p);
        public Outcome RevokeImmatureKit(PocSession s, Guid v) => inner.RevokeImmatureKit(s, v);
        public Outcome WithdrawPendingKit(PocSession s, Guid v) => inner.WithdrawPendingKit(s, v);
        public IReadOnlyList<KitPublic> GetKits(PocSession s, Guid v) => inner.GetKits(s, v);
        public Outcome RecoverHeader(PocSession s, RecoverRequest r) => inner.RecoverHeader(s, r);
    }

    private static (PocClient Web, PocClient Desktop, Guid VaultId, string Code, Dictionary<Guid, string> Entries) Setup(PocSqlServer server)
    {
        var web = PocDb.Client(server, Alice);
        var desktop = PocDb.Client(server, Alice);
        var vaultId = web.CreateVault(Password);
        var entries = new Dictionary<Guid, string>();
        string code;
        using (var v = web.Unlock(vaultId, Password))
        {
            var id = Guid.NewGuid();
            entries[id] = "synthetic entry created on the Web";
            v.PutEntry(id, entries[id]);
            using var prep = web.PrepareKit(v);
            code = prep.Code;
            web.ConfirmKit(v, prep, code);
        }
        return (web, desktop, vaultId, code, entries);
    }

    [Fact]
    public void RecoveryStartedOnTheWebWhileTheDesktopIsOnlineAndUnlocked()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (web, desktop, vaultId, code, entries) = Setup(server);
        using var desktopVault = desktop.Unlock(vaultId, Password); // sessão Desktop aberta com a VEK em memória

        var (rec, kit) = web.Recover(vaultId, code, NewPassword);
        using (rec) using (kit)
        {
            // A VEK não mudou: o Desktop continua a ler e a escrever sem recifrar nada.
            Assert.Equal(entries, desktopVault.ReadEntries());
            var id = Guid.NewGuid();
            desktopVault.PutEntry(id, "synthetic entry from the Desktop after the recovery");
            Assert.Equal("synthetic entry from the Desktop after the recovery", rec.ReadEntries()[id]);
        }
        // O próximo desbloqueio do Desktop usa a geração nova e a password nova; a antiga já não abre.
        using (var again = desktop.Unlock(vaultId, NewPassword)) Assert.Equal(1, again.Header.Generation);
        Assert.ThrowsAny<Exception>(() => desktop.Unlock(vaultId, Password));
    }

    [Fact]
    public void ADesktopThatWasOfflineDuringTheRecoveryMergesItsEditsWithoutLosingAnythingOrOverwritingTheGeneration()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (web, desktop, vaultId, code, entries) = Setup(server);
        var offlineId = Guid.NewGuid();
        PocClient.Unlocked desktopVault = desktop.Unlock(vaultId, Password);

        var (rec, kit) = web.Recover(vaultId, code, NewPassword); // enquanto o Desktop está offline
        rec.Dispose(); kit.Dispose();

        // Edição feita offline com a VEK (inalterada) é aceite ao reconectar; nenhuma operação do sync toca no cabeçalho.
        desktopVault.PutEntry(offlineId, "synthetic offline edit");
        Assert.Equal(1, server.GetHeader(Alice, vaultId)!.Generation);
        using (var web2 = web.Unlock(vaultId, NewPassword))
        {
            var all = web2.ReadEntries();
            Assert.Equal("synthetic offline edit", all[offlineId]);
            foreach (var (id, text) in entries) Assert.Equal(text, all[id]);
        }
        desktopVault.Dispose();

        // O Desktop tentar «repor» o cabeçalho que tinha em cache (geração 0) é recusado: escrita única do caminho legado.
        var stale = PocSqlServer.ReadLegacyHeader(db.ConnectionString, vaultId)!;
        Assert.Equal(Outcome.Conflict, server.InitializeHeader(Alice, stale));
        // E uma recuperação com geração-base antiga (dispositivo com a geração 0 em cache) é recusada antes de qualquer verificação.
        var current = server.GetHeader(Alice, vaultId)!;
        var fakeKit = new KitMaterial(99, Guid.NewGuid(), new byte[191], new byte[65]);
        Assert.Equal(Outcome.Conflict, server.RecoverHeader(Alice, new RecoverRequest(vaultId, 0, current with { Generation = 1 }, new KitSignature(Guid.NewGuid(), new byte[64]), fakeKit)));
        Assert.Equal(1, server.GetHeader(Alice, vaultId)!.Generation);
    }

    [Fact]
    public void AClientNeverAcceptsAnOlderGenerationThanItAlreadySaw()
    {
        using var db = new PocDb(additive: true);
        var inner = db.Server();
        var downgrading = new DowngradingServer(inner, db.ConnectionString);
        var (web, _, vaultId, code, _) = Setup(inner);
        var desktop = PocDb.Client(downgrading, Alice);
        var (rec, kit) = web.Recover(vaultId, code, NewPassword);
        rec.Dispose(); kit.Dispose();

        using (desktop.Unlock(vaultId, NewPassword)) { } // vê a geração 1
        downgrading.Downgrade = true; // um servidor/cache malicioso serve a geração 0 (password antiga)
        var ex = Assert.Throws<InvalidOperationException>(() => desktop.Unlock(vaultId, Password));
        Assert.Contains("Regressão de geração recusada", ex.Message);
    }

    [Fact]
    public void ClientsFromBeforeTheFeatureKeepWorkingAndTheResidualOldPasswordRiskIsExplicit()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (web, _, vaultId, code, entries) = Setup(server);
        var (rec, kit) = web.Recover(vaultId, code, NewPassword);
        rec.Dispose(); kit.Dispose();

        // Um cliente anterior lê diretamente a linha legada (geração 0): continua a abrir com a password ANTIGA e a ver os dados
        // (a VEK é a mesma). Compatibilidade preservada, mas é também o RISCO RESIDUAL R1: a recuperação não revoga a password antiga.
        var legacy = PocSqlServer.ReadLegacyHeader(db.ConnectionString, vaultId)!;
        Assert.Equal(0, legacy.Generation);
        var oldClient = PocDb.Client(new LegacyOnlyServer(server, db.ConnectionString), Alice);
        using var oldView = oldClient.Unlock(vaultId, Password);
        Assert.Equal(entries.Values.Order().ToList(), oldView.ReadEntries().Values.Order().ToList());
    }

    private sealed class LegacyOnlyServer(PocSqlServer inner, string cs) : IPocServer
    {
        public Outcome InitializeHeader(PocSession s, HeaderDto h) => inner.InitializeHeader(s, h);
        public HeaderDto? GetHeader(PocSession s, Guid v) => PocSqlServer.ReadLegacyHeader(cs, v);
        public Outcome PutRecord(PocSession s, Guid v, RecordDto r, long e) => inner.PutRecord(s, v, r, e);
        public IReadOnlyList<RecordDto> GetRecords(PocSession s, Guid v) => inner.GetRecords(s, v);
        public Challenge? IssueChallenge(PocSession s, Guid v) => null;
        public Outcome StageKit(PocSession s, StageKitRequest r) => Outcome.Disabled;
        public Outcome ActivateKit(PocSession s, Guid v, long g, KitSignature p) => Outcome.Disabled;
        public Outcome RevokeImmatureKit(PocSession s, Guid v) => Outcome.Disabled;
        public Outcome WithdrawPendingKit(PocSession s, Guid v) => Outcome.Disabled;
        public IReadOnlyList<KitPublic> GetKits(PocSession s, Guid v) => [];
        public Outcome RecoverHeader(PocSession s, RecoverRequest r) => Outcome.Disabled;
    }

    [Fact]
    public void ConcurrentEditsAndInterruptedSyncNeverOverwriteRecords()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (web, desktop, vaultId, _, _) = Setup(server);
        var id = Guid.NewGuid();
        using var a = web.Unlock(vaultId, Password);
        using var b = desktop.Unlock(vaultId, Password);
        a.PutEntry(id, "version A");
        // O segundo dispositivo, com revisão antiga em cache, não sobrescreve (CAS por revisão).
        Assert.Throws<InvalidOperationException>(() => b.PutEntry(id, "version B from a stale cache", expectedRevision: 0));
        Assert.Equal("version A", a.ReadEntries()[id]);
        b.PutEntry(id, "version B after refresh", expectedRevision: 1);
        Assert.Equal("version B after refresh", a.ReadEntries()[id]);
    }

    [Fact]
    public void ACompromisedAccountSessionCannotRevokeReplaceOrRecoverAndWithdrawingAPendingKitLosesNothing()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (web, _, vaultId, code, entries) = Setup(server);
        var attacker = PocDb.Client(server, Alice); // mesma sessão de conta, sem password nem kit

        // Não consegue retirar o kit ativo (só atua em Pendentes), nem substituí-lo, nem recuperar, nem forçar regressão.
        Assert.Equal(Outcome.Ok, server.WithdrawPendingKit(Alice, vaultId));
        Assert.Single(server.GetKits(Alice, vaultId), k => k.State == KitState.Active);
        Assert.ThrowsAny<Exception>(() => attacker.Recover(vaultId, "PVKR1-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA", "synthetic-attacker-password"));
        Assert.Equal(0, server.GetHeader(Alice, vaultId)!.Generation);

        // Pode, no máximo, retirar um Pendente em curso: o utilizador reinicia o passo, sem perder dados nem acesso.
        string rotated;
        using (var v = web.Unlock(vaultId, Password))
        {
            using var prep = web.PrepareKit(v, Encoding.ASCII.GetBytes(code));
            Assert.Equal(Outcome.Ok, server.WithdrawPendingKit(Alice, vaultId)); // atacante interfere
            Assert.ThrowsAny<Exception>(() => web.ConfirmKit(v, prep, prep.Code));
            using var prep2 = web.PrepareKit(v, Encoding.ASCII.GetBytes(code));
            rotated = prep2.Code;
            web.ConfirmKit(v, prep2, rotated);
        }
        using (var v = web.Unlock(vaultId, Password)) Assert.Equal(entries, v.ReadEntries());
        Assert.True(web.VerifyActiveKit(web.Unlock(vaultId, Password), rotated));
    }
}
