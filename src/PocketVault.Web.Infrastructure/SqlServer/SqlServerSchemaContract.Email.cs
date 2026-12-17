// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Infrastructure.SqlServer;

public static partial class SqlServerSchemaContract
{
    public static async Task EnsureEmailTokenContractAsync(SqlConnection connection, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        await EnsureEmailTableAsync(connection, transaction, cancellationToken, "account_email_tokens", "token_hash",
            ["token_hash:165:32:False", "account_id:36:16:False", "purpose:167:16:False", "email_at_issue:231:640:False", "target_email:231:640:True", "created_utc:43:10:False", "expires_utc:43:10:False", "consumed_utc:43:10:True"],
            ["DATALENGTH(token_hash)=32", "purpose IN('verify','reset','change-email')", "expires_utc>created_utc", "(purpose='change-email' AND target_email IS NOT NULL) OR (purpose<>'change-email' AND target_email IS NULL)"],
            ["ix_account_email_tokens_cooldown:account_id:False,purpose:False,created_utc:True", "ix_account_email_tokens_expiry:expires_utc:False"]);
    }

    public static Task EnsureEmailOutboxContractAsync(SqlConnection connection, CancellationToken cancellationToken, SqlTransaction? transaction = null) =>
        EnsureEmailTableAsync(connection, transaction, cancellationToken, "transactional_email_outbox", "message_id",
            ["message_id:36:16:False", "account_id:36:16:True", "payload:165:-1:True", "state:167:16:False", "attempts:56:4:False", "created_utc:43:10:False", "expires_utc:43:10:False", "next_attempt_utc:43:10:False", "lease_id:36:16:True", "lease_until_utc:43:10:True", "completed_utc:43:10:True", "failure_code:167:32:True"],
            ["state='pending' OR state='processing' OR state='sent' OR state='failed'", "attempts>=0 AND attempts<=4", "(state='pending' OR state='processing') AND payload IS NOT NULL AND DATALENGTH(payload)<=65536 OR (state='sent' OR state='failed') AND payload IS NULL", "expires_utc>created_utc"],
            ["ix_transactional_email_outbox_due:state:False,next_attempt_utc:False", "ix_transactional_email_outbox_retention:completed_utc:False"]);

    public static async Task EnsureEmailProofContractAsync(SqlConnection connection, CancellationToken cancellationToken,
        SqlTransaction? transaction = null)
    {
        await EnsureEmailTableAsync(connection, transaction, cancellationToken, "account_email_proofs", "account_id",
            ["account_id:36:16:False", "email_normalized:231:640:False", "verification_event_id:36:16:False", "method:167:16:False", "confirmed_utc:43:10:False"],
            ["DATALENGTH(email_normalized)>=6 AND DATALENGTH(email_normalized)<=640", "method IN('verify','change-email')"],
            []);

        await using var command = new SqlCommand("""
            SELECT i.name,COUNT(ic.column_id),MAX(c.name),i.is_unique,i.is_primary_key,i.is_disabled,i.is_hypothetical,i.has_filter
            FROM sys.indexes i LEFT JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0
            LEFT JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
            WHERE i.object_id=OBJECT_ID(N'dbo.account_email_proofs') AND i.name=N'UQ_account_email_proofs_event'
            GROUP BY i.name,i.is_unique,i.is_primary_key,i.is_disabled,i.is_hypothetical,i.has_filter;
            """, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            || reader.GetInt32(1) != 1 || reader.GetString(2) != "verification_event_id"
            || !reader.GetBoolean(3) || reader.GetBoolean(4) || reader.GetBoolean(5)
            || reader.GetBoolean(6) || reader.GetBoolean(7) || await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            throw EmailSchemaError();
    }

    private static async Task EnsureEmailTableAsync(SqlConnection connection, SqlTransaction? transaction, CancellationToken ct,
        string table, string primaryKey, string[] columns, string[] checks, string[] indexes)
    {
        await using var command = new SqlCommand("""
            SELECT name,system_type_id,max_length,is_nullable FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.'+@table);
            SELECT c.name FROM sys.key_constraints k JOIN sys.indexes i ON i.object_id=k.parent_object_id AND i.index_id=k.unique_index_id JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE k.parent_object_id=OBJECT_ID(N'dbo.'+@table) AND k.type='PK' AND i.is_disabled=0 AND i.is_hypothetical=0 AND ic.key_ordinal>0;
            SELECT p.name,OBJECT_SCHEMA_NAME(f.referenced_object_id),OBJECT_NAME(f.referenced_object_id),r.name,k.is_disabled,k.is_not_trusted,k.delete_referential_action,k.update_referential_action FROM sys.foreign_keys k JOIN sys.foreign_key_columns f ON f.constraint_object_id=k.object_id JOIN sys.columns p ON p.object_id=f.parent_object_id AND p.column_id=f.parent_column_id JOIN sys.columns r ON r.object_id=f.referenced_object_id AND r.column_id=f.referenced_column_id WHERE k.parent_object_id=OBJECT_ID(N'dbo.'+@table);
            SELECT definition,is_disabled,is_not_trusted FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.'+@table);
            SELECT i.name,c.name,ic.is_descending_key FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.object_id=OBJECT_ID(N'dbo.'+@table) AND i.is_primary_key=0 AND i.is_unique=0 AND i.is_disabled=0 AND i.is_hypothetical=0 AND i.has_filter=0 ORDER BY i.name,ic.key_ordinal;
            SELECT c.name,d.definition FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.'+@table);
            """, connection, transaction);
        command.Parameters.AddWithValue("@table", table);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var actualColumns = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) actualColumns.Add($"{reader.GetString(0)}:{reader.GetByte(1)}:{reader.GetInt16(2)}:{reader.GetBoolean(3)}");
        if (!actualColumns.SetEquals(columns)) throw EmailSchemaError();
        await reader.NextResultAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false) || reader.GetString(0) != primaryKey || await reader.ReadAsync(ct).ConfigureAwait(false)) throw EmailSchemaError();
        await reader.NextResultAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false) || reader.GetString(0) != "account_id" || reader.GetString(1) != "dbo" || reader.GetString(2) != "accounts" || reader.GetString(3) != "account_id" || reader.GetBoolean(4) || reader.GetBoolean(5) || reader.GetByte(6) != 0 || reader.GetByte(7) != 0 || await reader.ReadAsync(ct).ConfigureAwait(false)) throw EmailSchemaError();
        await reader.NextResultAsync(ct).ConfigureAwait(false);
        var actualChecks = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (reader.GetBoolean(1) || reader.GetBoolean(2)) throw EmailSchemaError();
            actualChecks.Add(NormalizeEmailCheck(reader.GetString(0)));
            count++;
        }
        if (count != checks.Length || !actualChecks.SetEquals(checks.Select(NormalizeEmailCheck))) throw EmailSchemaError();
        await reader.NextResultAsync(ct).ConfigureAwait(false);
        var actualIndexes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            if (!actualIndexes.TryGetValue(name, out var keys)) actualIndexes[name] = keys = [];
            keys.Add($"{reader.GetString(1)}:{reader.GetBoolean(2)}");
        }
        if (!actualIndexes.Select(i => i.Key + ":" + string.Join(",", i.Value)).ToHashSet(StringComparer.Ordinal).SetEquals(indexes)) throw EmailSchemaError();
        await reader.NextResultAsync(ct).ConfigureAwait(false);
        if (table == "transactional_email_outbox")
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false) || reader.GetString(0) != "attempts" || NormalizeEmailCheck(reader.GetString(1)) != "0" || await reader.ReadAsync(ct).ConfigureAwait(false)) throw EmailSchemaError();
        }
        else if (await reader.ReadAsync(ct).ConfigureAwait(false)) throw EmailSchemaError();
    }

    private static string NormalizeEmailCheck(string expression) => new EmailCheckParser(expression).Parse().Canonical();

    // Preserva precedência; só ignora parênteses redundantes, ordem AND/OR e expansão de IN.
    private sealed record EmailCheckNode(string Kind, string Value, params EmailCheckNode[] Children)
    {
        public string Canonical()
        {
            if (Kind == "value") return Value;
            var nodes = Kind is "and" or "or" ? Flatten(Kind) : Children;
            var values = nodes.Select(node => node.Canonical());
            if (Kind is "and" or "or") values = values.Order(StringComparer.Ordinal);
            return Kind + "(" + string.Join(",", values) + ")";
        }

        private IEnumerable<EmailCheckNode> Flatten(string kind) => Children.SelectMany(node => node.Kind == kind ? node.Flatten(kind) : [node]);
    }

    private sealed class EmailCheckParser
    {
        private readonly string[] _tokens;
        private int _position;

        public EmailCheckParser(string expression)
        {
            var matches = Regex.Matches(expression, @"\s+|N?'(?:''|[^'])*'|\[[^\]]+\]|<>|<=|>=|[=<>(),]|[A-Za-z_][A-Za-z0-9_]*|[0-9]+", RegexOptions.CultureInvariant);
            if (string.Concat(matches.Select(match => match.Value)) != expression) throw EmailSchemaError();
            _tokens = matches.Select(match => match.Value).Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.StartsWith("N'", StringComparison.Ordinal) ? value[1..] : value.StartsWith('\'') ? value : value.Trim('[', ']').ToLowerInvariant()).ToArray();
        }

        public EmailCheckNode Parse()
        {
            var node = ParseOr();
            if (_position != _tokens.Length) throw EmailSchemaError();
            return node;
        }

        private EmailCheckNode ParseOr()
        {
            var node = ParseAnd();
            while (Take("or")) node = new("or", "", node, ParseAnd());
            return node;
        }

        private EmailCheckNode ParseAnd()
        {
            var node = ParsePredicate();
            while (Take("and")) node = new("and", "", node, ParsePredicate());
            return node;
        }

        private EmailCheckNode ParsePredicate()
        {
            var left = ParsePrimary();
            if (Take("in"))
            {
                Require("(");
                var values = new List<EmailCheckNode> { new("=", "", left, ParsePrimary()) };
                while (Take(",")) values.Add(new("=", "", left, ParsePrimary()));
                Require(")");
                return new("or", "", values.ToArray());
            }
            if (Take("is"))
            {
                var kind = Take("not") ? "isnotnull" : "isnull";
                Require("null");
                return new(kind, "", left);
            }
            if (_position < _tokens.Length && _tokens[_position] is "=" or "<>" or "<=" or ">=" or "<" or ">")
                return new(_tokens[_position++], "", left, ParsePrimary());
            return left;
        }

        private EmailCheckNode ParsePrimary()
        {
            if (Take("("))
            {
                var expression = ParseOr();
                Require(")");
                return expression;
            }
            if (_position == _tokens.Length) throw EmailSchemaError();
            var value = _tokens[_position++];
            if (value is ")" or "," or "and" or "or") throw EmailSchemaError();
            if (!Take("(")) return new("value", value);
            if (value != "datalength") throw EmailSchemaError();
            var argument = ParsePrimary();
            Require(")");
            return new("datalength", "", argument);
        }

        private bool Take(string token)
        {
            if (_position == _tokens.Length || _tokens[_position] != token) return false;
            _position++;
            return true;
        }

        private void Require(string token) { if (!Take(token)) throw EmailSchemaError(); }
    }

    private static InvalidOperationException EmailSchemaError() => new("The SQL Server account email or outbox schema is incompatible with this Server version.");
}
