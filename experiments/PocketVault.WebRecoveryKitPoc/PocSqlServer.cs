// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using PocketVault.Core.Recovery;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>Registo do servidor PoC: só eventos e identificadores públicos (nunca payloads).</summary>
public sealed class PocLog
{
    private readonly List<string> _lines = [];
    public IReadOnlyList<string> Lines { get { lock (_lines) return _lines.ToArray(); } }
    public void Write(string line) { lock (_lines) _lines.Add(line); }
}

/// <summary>
/// Servidor PoC sobre SQL Server (LocalDB descartável). Só vê texto cifrado, metadados públicos e o verificador do token.
/// Não importa nenhuma primitiva de cifra: só o parser público do descriptor PVKR e SHA-256 para o verificador.
/// </summary>
public sealed class PocSqlServer(string connectionString, PocLog log) : IPocServer
{
    private const string HeaderColumns =
        "format_version, schema_version, kdf_algorithm, kdf_memory_kib, kdf_iterations, kdf_parallelism, salt, vault_key_id, wrapped_vault_key";

    /// <summary>Injeção de falhas para ensaiar interrupções: lança no ponto indicado, antes do commit.</summary>
    public Action<string>? Fault { get; set; }

    /// <summary>Interruptor de funcionalidade: desliga só as ESCRITAS novas; a leitura de gerações mantém-se (rollback seguro).</summary>
    public bool KitWritesEnabled { get; set; } = true;

    /// <summary>Validade de um desafio (segundos). Os testes põem 0 para provar a expiração.</summary>
    public int ChallengeTtlSeconds { get; set; } = 120;

    /// <summary>Janela de maturação de um kit ativado SEM cadeia de confiança (primeira ativação). O ADR recomenda 86400 s.</summary>
    public int KitMaturitySeconds { get; set; }

    /// <summary>Máximo de desafios ativos por (conta, cofre).</summary>
    public int MaxActiveChallenges { get; set; } = 8;

    private static T Guard<T>(Func<T> run, T onDeadlock)
    {
        try { return run(); }
        catch (SqlException ex) when (ex.Number == 1205) { return onDeadlock; } // vítima de deadlock = conflito de concorrência, não erro
    }

    // ---------- Esquema -------------------------------------------------------------------------------------------

    /// <summary>Esquema que já existe em produção (espelho mínimo de vault_headers/records) + gatilho de escrita única do PoC.</summary>
    public static readonly string[] LegacyDdl =
    [
        "CREATE TABLE vaults(vault_id uniqueidentifier NOT NULL PRIMARY KEY)",
        "CREATE TABLE memberships(account_id uniqueidentifier NOT NULL, vault_id uniqueidentifier NOT NULL, PRIMARY KEY(account_id, vault_id))",
        @"CREATE TABLE vault_headers(vault_id uniqueidentifier NOT NULL PRIMARY KEY, format_version tinyint NOT NULL, schema_version bigint NOT NULL,
            kdf_algorithm smallint NOT NULL, kdf_memory_kib int NOT NULL, kdf_iterations int NOT NULL, kdf_parallelism int NOT NULL,
            salt varbinary(16) NOT NULL, vault_key_id uniqueidentifier NOT NULL, wrapped_vault_key varbinary(1024) NOT NULL, created_utc datetimeoffset NOT NULL)",
        "CREATE TABLE vault_records(vault_id uniqueidentifier NOT NULL, record_id uniqueidentifier NOT NULL, revision bigint NOT NULL, envelope varbinary(max) NOT NULL, PRIMARY KEY(vault_id, record_id))",
        @"CREATE TRIGGER trg_vault_headers_write_once ON vault_headers INSTEAD OF UPDATE, DELETE AS BEGIN THROW 50001, 'vault_headers is write-once', 1 END"
    ];

    /// <summary>Migração ADITIVA (expandir): duas tabelas novas; nenhuma coluna ou linha existente é tocada.</summary>
    public static readonly string[] AdditiveDdl =
    [
        @"CREATE TABLE vault_header_generations(vault_id uniqueidentifier NOT NULL, generation int NOT NULL, format_version tinyint NOT NULL, schema_version bigint NOT NULL,
            kdf_algorithm smallint NOT NULL, kdf_memory_kib int NOT NULL, kdf_iterations int NOT NULL, kdf_parallelism int NOT NULL,
            salt varbinary(16) NOT NULL, vault_key_id uniqueidentifier NOT NULL, wrapped_vault_key varbinary(1024) NOT NULL,
            reason nvarchar(16) NOT NULL, created_utc datetimeoffset NOT NULL, PRIMARY KEY(vault_id, generation), CHECK (generation >= 1))",
        @"CREATE TRIGGER trg_header_generations_append_only ON vault_header_generations INSTEAD OF UPDATE, DELETE AS BEGIN THROW 50002, 'vault_header_generations is append-only', 1 END",
        @"CREATE TABLE vault_recovery_kits(vault_id uniqueidentifier NOT NULL, kit_generation bigint NOT NULL, recovery_id uniqueidentifier NOT NULL,
            descriptor varbinary(191) NOT NULL, proof_public_key binary(65) NOT NULL, state tinyint NOT NULL, created_utc datetimeoffset NOT NULL,
            state_changed_utc datetimeoffset NOT NULL, chain_trusted bit NOT NULL DEFAULT 0, maturity_start_utc datetimeoffset NULL, PRIMARY KEY(vault_id, kit_generation), CHECK (kit_generation >= 1))",
        @"CREATE TRIGGER trg_recovery_kits_state_only ON vault_recovery_kits INSTEAD OF DELETE AS BEGIN THROW 50003, 'vault_recovery_kits rows are never deleted', 1 END",
        @"CREATE TABLE vault_kit_challenges(challenge_id uniqueidentifier NOT NULL PRIMARY KEY, vault_id uniqueidentifier NOT NULL, account_id uniqueidentifier NOT NULL,
            nonce binary(32) NOT NULL, expires_utc datetimeoffset NOT NULL, consumed bit NOT NULL)"
    ];

    public static void Execute(string connectionString, IEnumerable<string> statements)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        foreach (var sql in statements)
        {
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }
    }

    public static void ApplyAdditiveMigration(string connectionString) => Execute(connectionString, AdditiveDdl);

    /// <summary>Reversão da migração aditiva: recusa-se se já houve uma recuperação (a geração ≥ 1 é a única cópia do embrulho atual).</summary>
    public static void RollbackAdditiveMigration(string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using (var probe = new SqlCommand("SELECT COUNT(*) FROM vault_header_generations", connection))
            if ((int)probe.ExecuteScalar()! > 0)
                throw new InvalidOperationException("Rollback recusado: existem gerações de cabeçalho (houve recuperação). Desligar escritas em vez de remover tabelas.");
        Execute(connectionString, ["DROP TABLE vault_kit_challenges", "DROP TABLE vault_recovery_kits", "DROP TABLE vault_header_generations"]);
    }

    private bool AdditiveExists(SqlConnection c, SqlTransaction? t = null)
    {
        using var cmd = new SqlCommand("SELECT CASE WHEN OBJECT_ID('vault_header_generations','U') IS NOT NULL AND OBJECT_ID('vault_recovery_kits','U') IS NOT NULL THEN 1 ELSE 0 END", c, t);
        return (int)cmd.ExecuteScalar()! == 1;
    }

    // ---------- Leitura / contas -----------------------------------------------------------------------------------

    private SqlConnection Open()
    {
        var c = new SqlConnection(connectionString);
        c.Open();
        return c;
    }

    private static SqlCommand Cmd(SqlConnection c, SqlTransaction? t, string sql, params (string, object)[] ps)
    {
        var cmd = new SqlCommand(sql, c, t);
        foreach (var (name, value) in ps) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    private static bool IsMember(SqlConnection c, SqlTransaction? t, PocSession s, Guid vaultId)
    {
        using var cmd = Cmd(c, t, "SELECT COUNT(*) FROM memberships WITH (UPDLOCK, HOLDLOCK) WHERE account_id=@a AND vault_id=@v", ("@a", s.AccountId), ("@v", vaultId));
        return (int)cmd.ExecuteScalar()! == 1;
    }

    public static void AddMember(string connectionString, Guid accountId, Guid vaultId)
    {
        using var c = new SqlConnection(connectionString);
        c.Open();
        using var cmd = Cmd(c, null, "INSERT INTO memberships(account_id, vault_id) VALUES(@a,@v)", ("@a", accountId), ("@v", vaultId));
        cmd.ExecuteNonQuery();
    }

    private static HeaderDto ReadHeaderRow(SqlDataReader r, Guid vaultId, int generation) =>
        new(generation, r.GetByte(0), checked((uint)r.GetInt64(1)), vaultId, r.GetInt16(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5),
            (byte[])r["salt"], r.GetGuid(7), (byte[])r["wrapped_vault_key"]);

    private HeaderDto? ReadActiveHeader(SqlConnection c, SqlTransaction? t, Guid vaultId)
    {
        if (AdditiveExists(c, t))
        {
            using var gen = Cmd(c, t, $"SELECT TOP 1 {HeaderColumns}, generation FROM vault_header_generations WHERE vault_id=@v ORDER BY generation DESC", ("@v", vaultId));
            using var r = gen.ExecuteReader();
            if (r.Read()) return ReadHeaderRow(r, vaultId, r.GetInt32(9));
        }
        using var legacy = Cmd(c, t, $"SELECT {HeaderColumns} FROM vault_headers WHERE vault_id=@v", ("@v", vaultId));
        using var lr = legacy.ExecuteReader();
        return lr.Read() ? ReadHeaderRow(lr, vaultId, 0) : null;
    }

    public HeaderDto? GetHeader(PocSession session, Guid vaultId)
    {
        using var c = Open();
        if (!IsMember(c, null, session, vaultId)) return null;
        return ReadActiveHeader(c, null, vaultId);
    }

    // ---------- Caminho legado (inalterado: escrita única) -------------------------------------------------------

    public Outcome InitializeHeader(PocSession session, HeaderDto h)
    {
        using var c = Open();
        using var t = c.BeginTransaction(IsolationLevel.Serializable);
        if (h.Salt.Length != 16 || h.WrappedVaultKey.Length is 0 or > 1024 || h.VaultId == Guid.Empty) return Outcome.Invalid;
        using (var exists = Cmd(c, t, "SELECT COUNT(*) FROM vault_headers WITH (UPDLOCK, HOLDLOCK) WHERE vault_id=@v", ("@v", h.VaultId)))
            if ((int)exists.ExecuteScalar()! != 0) return Outcome.Conflict;
        using (var v = Cmd(c, t, "IF NOT EXISTS (SELECT 1 FROM vaults WHERE vault_id=@v) INSERT INTO vaults(vault_id) VALUES(@v)", ("@v", h.VaultId))) v.ExecuteNonQuery();
        using (var m = Cmd(c, t, "IF NOT EXISTS (SELECT 1 FROM memberships WHERE account_id=@a AND vault_id=@v) INSERT INTO memberships(account_id, vault_id) VALUES(@a,@v)", ("@a", session.AccountId), ("@v", h.VaultId))) m.ExecuteNonQuery();
        using var ins = Cmd(c, t, $"INSERT INTO vault_headers(vault_id, {HeaderColumns}, created_utc) VALUES(@v,@f,@s,@k,@m,@i,@p,@salt,@kid,@w,SYSDATETIMEOFFSET())",
            ("@v", h.VaultId), ("@f", h.FormatVersion), ("@s", (long)h.SchemaVersion), ("@k", h.KdfAlgorithm), ("@m", h.KdfMemoryKiB),
            ("@i", h.KdfIterations), ("@p", h.KdfParallelism), ("@salt", h.Salt), ("@kid", h.VaultKeyId), ("@w", h.WrappedVaultKey));
        ins.ExecuteNonQuery();
        t.Commit();
        log.Write($"header.initialized vault={h.VaultId}");
        return Outcome.Ok;
    }

    public Outcome PutRecord(PocSession session, Guid vaultId, RecordDto record, long expectedRevision)
    {
        using var c = Open();
        using var t = c.BeginTransaction(IsolationLevel.Serializable);
        if (!IsMember(c, t, session, vaultId)) return Outcome.Forbidden;
        using (var cur = Cmd(c, t, "SELECT revision FROM vault_records WITH (UPDLOCK, HOLDLOCK) WHERE vault_id=@v AND record_id=@r", ("@v", vaultId), ("@r", record.RecordId)))
        {
            var existing = cur.ExecuteScalar();
            if (existing is null && expectedRevision != 0) return Outcome.Conflict;
            if (existing is long rev && rev != expectedRevision) return Outcome.Conflict;
            if (existing is null)
            {
                using var ins = Cmd(c, t, "INSERT INTO vault_records(vault_id, record_id, revision, envelope) VALUES(@v,@r,1,@e)", ("@v", vaultId), ("@r", record.RecordId), ("@e", record.Envelope));
                ins.ExecuteNonQuery();
            }
            else
            {
                using var upd = Cmd(c, t, "UPDATE vault_records SET revision=revision+1, envelope=@e WHERE vault_id=@v AND record_id=@r", ("@v", vaultId), ("@r", record.RecordId), ("@e", record.Envelope));
                upd.ExecuteNonQuery();
            }
        }
        t.Commit();
        log.Write($"record.put vault={vaultId} record={record.RecordId}");
        return Outcome.Ok;
    }

    public IReadOnlyList<RecordDto> GetRecords(PocSession session, Guid vaultId)
    {
        using var c = Open();
        if (!IsMember(c, null, session, vaultId)) return [];
        using var cmd = Cmd(c, null, "SELECT record_id, revision, envelope FROM vault_records WHERE vault_id=@v ORDER BY record_id", ("@v", vaultId));
        using var r = cmd.ExecuteReader();
        var list = new List<RecordDto>();
        while (r.Read()) list.Add(new RecordDto(r.GetGuid(0), r.GetInt64(1), (byte[])r["envelope"]));
        return list;
    }

    // ---------- Kit ---------------------------------------------------------------------------------------------------

    /// <summary>Validações públicas do descriptor: o servidor não decifra nada, só confere o que o formato expõe em claro.</summary>
    private static bool DescriptorMatches(KitMaterial kit, Guid vaultId, Guid vaultKeyId)
    {
        if (kit.ProofPublicKey.Length != 65 || kit.ProofPublicKey[0] != 0x04 || kit.KitGeneration < 1 || kit.Descriptor.Length != RecoveryKitCodec.SerializedSize) return false;
        try
        {
            var record = RecoveryKitCodec.Deserialize(kit.Descriptor);
            return record.VaultId == vaultId && record.VaultKeyId == vaultKeyId && record.RecoveryId == kit.RecoveryId
                && record.Generation == (ulong)kit.KitGeneration;
        }
        catch (Exception) { return false; }
    }

    private static (long Generation, Guid RecoveryId, byte[] PublicKey, DateTimeOffset? MaturityStart)? ActiveKit(SqlConnection c, SqlTransaction t, Guid vaultId)
    {
        using var cmd = Cmd(c, t, "SELECT TOP 1 kit_generation, recovery_id, proof_public_key, maturity_start_utc FROM vault_recovery_kits WITH (UPDLOCK, HOLDLOCK) WHERE vault_id=@v AND state=2", ("@v", vaultId));
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.GetGuid(1), (byte[])r["proof_public_key"], r.IsDBNull(3) ? null : r.GetDateTimeOffset(3)) : null;
    }

    private static bool IsMature(SqlConnection c, SqlTransaction t, DateTimeOffset? start, int windowSeconds)
    {
        if (windowSeconds <= 0) return true;
        if (start is null) return false;
        using var cmd = Cmd(c, t, "SELECT CASE WHEN DATEADD(SECOND,@w,@s) <= SYSDATETIMEOFFSET() THEN 1 ELSE 0 END", ("@w", windowSeconds), ("@s", start.Value));
        return (int)cmd.ExecuteScalar()! == 1;
    }

    /// <summary>Consome o desafio (uso único, mesmo em falha) e verifica a assinatura sobre o pedido exato.</summary>
    private static bool ConsumeAndVerify(SqlConnection c, SqlTransaction t, PocSession s, Guid vaultId, KitSignature? proof, ProofAction action,
        int headerGeneration, (long Generation, Guid RecoveryId, byte[] PublicKey, DateTimeOffset? MaturityStart) active, byte[] newHeaderHash, byte[] newKitHash)
    {
        if (proof is null || proof.Signature is null) return false;
        using var cmd = Cmd(c, t, @"UPDATE vault_kit_challenges SET consumed=1 OUTPUT inserted.nonce
            WHERE challenge_id=@id AND vault_id=@v AND account_id=@a AND consumed=0 AND expires_utc > SYSDATETIMEOFFSET()",
            ("@id", proof.ChallengeId), ("@v", vaultId), ("@a", s.AccountId));
        if (cmd.ExecuteScalar() is not byte[] nonce) return false;
        var message = KitProof.Message(action, nonce, vaultId, headerGeneration, active.RecoveryId, active.Generation, newHeaderHash, newKitHash);
        return KitProof.Verify(active.PublicKey, message, proof.Signature);
    }

    public Challenge? IssueChallenge(PocSession session, Guid vaultId)
    {
        using var c = Open();
        if (!AdditiveExists(c)) return null;
        using var t = c.BeginTransaction(IsolationLevel.Serializable);
        if (!IsMember(c, t, session, vaultId)) return null;
        using (var cap = Cmd(c, t, "SELECT COUNT(*) FROM vault_kit_challenges WHERE vault_id=@v AND account_id=@a AND consumed=0 AND expires_utc > SYSDATETIMEOFFSET()", ("@v", vaultId), ("@a", session.AccountId)))
            if ((int)cap.ExecuteScalar()! >= MaxActiveChallenges) return null;
        var challenge = new Challenge(Guid.NewGuid(), RandomNumberGenerator.GetBytes(32));
        using (var purge = Cmd(c, t, "DELETE FROM vault_kit_challenges WHERE expires_utc < DATEADD(HOUR,-1,SYSDATETIMEOFFSET())")) purge.ExecuteNonQuery();
        using (var ins = Cmd(c, t, "INSERT INTO vault_kit_challenges(challenge_id, vault_id, account_id, nonce, expires_utc, consumed) VALUES(@id,@v,@a,@n,DATEADD(SECOND,@ttl,SYSDATETIMEOFFSET()),0)",
            ("@id", challenge.Id), ("@v", vaultId), ("@a", session.AccountId), ("@n", challenge.Nonce), ("@ttl", ChallengeTtlSeconds)))
            ins.ExecuteNonQuery();
        t.Commit();
        log.Write($"kit.challenge vault={vaultId}");
        return challenge;
    }

    private static long NextKitGeneration(SqlConnection c, SqlTransaction t, Guid vaultId)
    {
        using var cmd = Cmd(c, t, "SELECT ISNULL(MAX(kit_generation),0)+1 FROM vault_recovery_kits WITH (UPDLOCK, HOLDLOCK) WHERE vault_id=@v", ("@v", vaultId));
        return (long)cmd.ExecuteScalar()!;
    }

    private static void SetState(SqlConnection c, SqlTransaction t, Guid vaultId, string where, KitState to, params (string, object)[] ps)
    {
        using var cmd = Cmd(c, t, $"UPDATE vault_recovery_kits SET state=@to, state_changed_utc=SYSDATETIMEOFFSET() WHERE vault_id=@v AND {where}",
            [.. ps, ("@to", (byte)to), ("@v", vaultId)]);
        cmd.ExecuteNonQuery();
    }

    private static void InsertKit(SqlConnection c, SqlTransaction t, Guid vaultId, KitMaterial kit, KitState state, bool chainTrusted, DateTimeOffset? inheritedMaturity)
    {
        using var cmd = Cmd(c, t, @"INSERT INTO vault_recovery_kits(vault_id, kit_generation, recovery_id, descriptor, proof_public_key, state, created_utc, state_changed_utc, chain_trusted, maturity_start_utc)
            VALUES(@v,@g,@r,@d,@a,@s,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET(),@ct,@mat)",
            ("@v", vaultId), ("@g", kit.KitGeneration), ("@r", kit.RecoveryId), ("@d", kit.Descriptor), ("@a", kit.ProofPublicKey), ("@s", (byte)state),
            ("@ct", chainTrusted), ("@mat", inheritedMaturity.HasValue ? inheritedMaturity.Value : DBNull.Value));
        cmd.ExecuteNonQuery();
    }

    public Outcome StageKit(PocSession session, StageKitRequest request) => Guard(() => StageKitCore(session, request), Outcome.Conflict);

    private Outcome StageKitCore(PocSession session, StageKitRequest request)
    {
        if (!KitWritesEnabled) return Outcome.Disabled;
        using var c = Open();
        if (!AdditiveExists(c)) return Outcome.Disabled;
        using var t = c.BeginTransaction(IsolationLevel.Serializable);
        if (!IsMember(c, t, session, request.VaultId)) return Outcome.Forbidden;
        var header = ReadActiveHeader(c, t, request.VaultId);
        if (header is null) return Outcome.NotFound;
        if (!DescriptorMatches(request.Kit, request.VaultId, header.VaultKeyId)) return Outcome.Invalid;
        if (request.Kit.KitGeneration != NextKitGeneration(c, t, request.VaultId)) return Outcome.Conflict;

        var active = ActiveKit(c, t, request.VaultId);
        // Substituir um kit ativo exige a prova de posse do kit atual (uma sessão de conta sozinha não basta).
        if (active is not null && !ConsumeAndVerify(c, t, session, request.VaultId, request.CurrentKitProof, ProofAction.ReplaceKit,
                header.Generation, active.Value, new byte[32], KitProof.KitHash(request.Kit)))
        {
            t.Commit(); // persiste o consumo do desafio: uma tentativa falhada gasta-o
            return Outcome.ProofRejected;
        }

        // Uma migração anterior abandonada deixa de ser candidata (nunca apagada: fica auditável).
        SetState(c, t, request.VaultId, "state=1", KitState.Withdrawn);
        InsertKit(c, t, request.VaultId, request.Kit, KitState.Pending, active is not null, active?.MaturityStart);
        Fault?.Invoke("stage:before-commit");
        t.Commit();
        log.Write($"kit.staged vault={request.VaultId} generation={request.Kit.KitGeneration}");
        return Outcome.Ok;
    }

    public Outcome ActivateKit(PocSession session, Guid vaultId, long kitGeneration, KitSignature proofOfNewKey) =>
        Guard(() => ActivateKitCore(session, vaultId, kitGeneration, proofOfNewKey), Outcome.Conflict);

    /// <summary>
    /// Ativar exige (1) que o chamador prove que possui a chave NOVA (assinatura sobre um desafio), para o servidor não ativar uma
    /// chave pública que ninguém sabe usar; e (2) quando ainda não existe kit ativo, reautenticação recente (step-up): sem ela,
    /// um cookie roubado instalaria a chave pública do atacante (achado alto da segunda análise).
    /// </summary>
    private Outcome ActivateKitCore(PocSession session, Guid vaultId, long kitGeneration, KitSignature proofOfNewKey)
    {
        if (!KitWritesEnabled) return Outcome.Disabled;
        using var c = Open();
        if (!AdditiveExists(c)) return Outcome.Disabled;
        using var t = c.BeginTransaction(IsolationLevel.Serializable);
        if (!IsMember(c, t, session, vaultId)) return Outcome.Forbidden;
        var header = ReadActiveHeader(c, t, vaultId);
        if (header is null) return Outcome.NotFound;
        Guid pendingRecoveryId; byte[] pendingKey; bool chainTrusted; DateTimeOffset? inherited;
        using (var chk = Cmd(c, t, "SELECT recovery_id, proof_public_key, chain_trusted, maturity_start_utc FROM vault_recovery_kits WITH (UPDLOCK, HOLDLOCK) WHERE vault_id=@v AND kit_generation=@g AND state=1", ("@v", vaultId), ("@g", kitGeneration)))
        using (var r = chk.ExecuteReader())
        {
            if (!r.Read()) return Outcome.Conflict;
            pendingRecoveryId = r.GetGuid(0); pendingKey = (byte[])r["proof_public_key"]; chainTrusted = r.GetBoolean(2);
            inherited = r.IsDBNull(3) ? null : r.GetDateTimeOffset(3);
        }
        var active = ActiveKit(c, t, vaultId);
        if (active is null && !session.StepUp) return Outcome.StepUpRequired;
        if (!ConsumeAndVerify(c, t, session, vaultId, proofOfNewKey, ProofAction.ActivateKit, header.Generation,
                (kitGeneration, pendingRecoveryId, pendingKey, null), new byte[32], new byte[32]))
        {
            t.Commit();
            return Outcome.ProofRejected;
        }
        SetState(c, t, vaultId, "state=2", KitState.Superseded);
        using (var act = Cmd(c, t, "UPDATE vault_recovery_kits SET state=2, state_changed_utc=SYSDATETIMEOFFSET(), maturity_start_utc=@m WHERE vault_id=@v AND kit_generation=@g",
            ("@v", vaultId), ("@g", kitGeneration), ("@m", chainTrusted && inherited.HasValue ? inherited.Value : DateTimeOffset.UtcNow)))
            act.ExecuteNonQuery();
        Fault?.Invoke("activate:before-commit");
        t.Commit();
        log.Write($"kit.activated vault={vaultId} generation={kitGeneration}");
        return Outcome.Ok;
    }

    /// <summary>Retira um kit ainda imaturo (p. ex. instalado por um atacante com step-up). Exige step-up; kits maduros nunca.</summary>
    public Outcome RevokeImmatureKit(PocSession session, Guid vaultId)
    {
        using var c = Open();
        if (!AdditiveExists(c)) return Outcome.Disabled;
        using var t = c.BeginTransaction(IsolationLevel.Serializable);
        if (!IsMember(c, t, session, vaultId)) return Outcome.Forbidden;
        if (!session.StepUp) return Outcome.StepUpRequired;
        var active = ActiveKit(c, t, vaultId);
        if (active is null) return Outcome.NotFound;
        if (IsMature(c, t, active.Value.MaturityStart, KitMaturitySeconds)) return Outcome.Conflict;
        SetState(c, t, vaultId, "state=2", KitState.Withdrawn);
        t.Commit();
        log.Write($"kit.revoked-immature vault={vaultId}");
        return Outcome.Ok;
    }

    public Outcome WithdrawPendingKit(PocSession session, Guid vaultId)
    {
        using var c = Open();
        if (!AdditiveExists(c)) return Outcome.Disabled;
        using var t = c.BeginTransaction(IsolationLevel.Serializable);
        if (!IsMember(c, t, session, vaultId)) return Outcome.Forbidden;
        SetState(c, t, vaultId, "state=1", KitState.Withdrawn);
        t.Commit();
        log.Write($"kit.withdrawn vault={vaultId}");
        return Outcome.Ok;
    }

    public IReadOnlyList<KitPublic> GetKits(PocSession session, Guid vaultId)
    {
        using var c = Open();
        if (!IsMember(c, null, session, vaultId) || !AdditiveExists(c)) return [];
        using var cmd = Cmd(c, null, "SELECT kit_generation, recovery_id, CASE WHEN state IN (1,2) THEN descriptor ELSE 0x END AS descriptor, state, proof_public_key FROM vault_recovery_kits WHERE vault_id=@v ORDER BY kit_generation", ("@v", vaultId));
        using var r = cmd.ExecuteReader();
        var list = new List<KitPublic>();
        while (r.Read()) list.Add(new KitPublic(r.GetInt64(0), r.GetGuid(1), (byte[])r["descriptor"], (KitState)r.GetByte(3), (byte[])r["proof_public_key"]));
        return list;
    }

    /// <summary>
    /// Substitui o cabeçalho ativo por uma NOVA geração (a linha legada nunca muda). Exige: sessão membro, CAS da geração,
    /// prova de posse do kit ativo, mesma VEK (VaultKeyId igual), sal novo e um novo kit em Pendente — tudo numa transação.
    /// </summary>
    public Outcome RecoverHeader(PocSession session, RecoverRequest request) => Guard(() => RecoverHeaderCore(session, request), Outcome.Conflict);

    private Outcome RecoverHeaderCore(PocSession session, RecoverRequest request)
    {
        if (!KitWritesEnabled) return Outcome.Disabled;
        using var c = Open();
        if (!AdditiveExists(c)) return Outcome.Disabled;
        using var t = c.BeginTransaction(IsolationLevel.Serializable);
        if (!IsMember(c, t, session, request.VaultId)) return Outcome.Forbidden;
        var current = ReadActiveHeader(c, t, request.VaultId);
        if (current is null) return Outcome.NotFound;
        if (current.Generation != request.ExpectedHeaderGeneration) return Outcome.Conflict;

        var active = ActiveKit(c, t, request.VaultId);
        if (active is null) return Outcome.ProofRejected;
        if (!ConsumeAndVerify(c, t, session, request.VaultId, request.Proof, ProofAction.RecoverHeader, current.Generation, active.Value,
                KitProof.HeaderHash(request.NewHeader with { Generation = current.Generation + 1 }), KitProof.KitHash(request.NewKit)))
        {
            t.Commit();
            return Outcome.ProofRejected;
        }
        // Um kit ativado sem cadeia de confiança só autoriza a substituição do cabeçalho depois da janela de maturação.
        if (!IsMature(c, t, active.Value.MaturityStart, KitMaturitySeconds)) { t.Commit(); return Outcome.TooEarly; }

        var n = request.NewHeader;
        if (n.VaultId != request.VaultId || n.VaultKeyId != current.VaultKeyId || n.FormatVersion != current.FormatVersion
            || n.SchemaVersion != current.SchemaVersion || n.Salt.Length != 16 || n.Salt.AsSpan().SequenceEqual(current.Salt)
            || n.WrappedVaultKey.Length is 0 or > 1024 || n.KdfAlgorithm != current.KdfAlgorithm)
            return Outcome.Invalid;
        if (!DescriptorMatches(request.NewKit, request.VaultId, current.VaultKeyId)
            || request.NewKit.KitGeneration != NextKitGeneration(c, t, request.VaultId))
            return Outcome.Invalid;

        using (var ins = Cmd(c, t, $@"INSERT INTO vault_header_generations(vault_id, generation, {HeaderColumns}, reason, created_utc)
            VALUES(@v,@gen,@f,@s,@k,@m,@i,@p,@salt,@kid,@w,'recovery',SYSDATETIMEOFFSET())",
            ("@v", request.VaultId), ("@gen", current.Generation + 1), ("@f", n.FormatVersion), ("@s", (long)n.SchemaVersion), ("@k", n.KdfAlgorithm),
            ("@m", n.KdfMemoryKiB), ("@i", n.KdfIterations), ("@p", n.KdfParallelism), ("@salt", n.Salt), ("@kid", n.VaultKeyId), ("@w", n.WrappedVaultKey)))
            ins.ExecuteNonQuery();
        // O token foi revelado ao servidor: o kit usado fica «Substituído» e nunca mais autoriza nada.
        SetState(c, t, request.VaultId, "state=2", KitState.Superseded);
        SetState(c, t, request.VaultId, "state=1", KitState.Withdrawn);
        InsertKit(c, t, request.VaultId, request.NewKit, KitState.Pending, true, active.Value.MaturityStart);
        Fault?.Invoke("recover:before-commit");
        t.Commit();
        log.Write($"header.recovered vault={request.VaultId} generation={current.Generation + 1}");
        return Outcome.Ok;
    }

    /// <summary>Leitura que um cliente ANTERIOR à funcionalidade faria diretamente da linha legada (sem gerações).</summary>
    public static HeaderDto? ReadLegacyHeader(string connectionString, Guid vaultId)
    {
        using var c = new SqlConnection(connectionString);
        c.Open();
        using var cmd = new SqlCommand($"SELECT {HeaderColumns} FROM vault_headers WHERE vault_id=@v", c);
        cmd.Parameters.AddWithValue("@v", vaultId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadHeaderRow(r, vaultId, 0) : null;
    }

    // ---------- «Servidor malicioso»: cópia integral da base ---------------------------------------------------------

    /// <summary>Tudo o que um operador/atacante com acesso total à base de dados vê (para testes de não-recuperação e de fuga).</summary>
    public static IReadOnlyList<byte[]> DumpAllBinaryColumns(string connectionString)
    {
        var result = new List<byte[]>();
        using var c = new SqlConnection(connectionString);
        c.Open();
        foreach (var table in new[] { "vault_headers", "vault_records", "vault_header_generations", "vault_recovery_kits", "vault_kit_challenges" })
        {
            using var exists = new SqlCommand($"SELECT OBJECT_ID('{table}','U')", c);
            if (exists.ExecuteScalar() is DBNull or null) continue;
            using var cmd = new SqlCommand($"SELECT * FROM {table}", c);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                for (var i = 0; i < r.FieldCount; i++)
                {
                    if (r.IsDBNull(i)) continue;
                    var v = r.GetValue(i);
                    if (v is byte[] b) result.Add(b);
                    else if (v is Guid g) result.Add(g.ToByteArray());
                }
        }
        return result;
    }
}
