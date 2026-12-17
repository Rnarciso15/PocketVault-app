// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

public enum CodeTokenKind { Plain, Keyword, String, Comment, Number, Tag }

public sealed record CodeToken(CodeTokenKind Kind, string Text);

/// <summary>The lexical shape of one language: enough to colour it, not to compile it.</summary>
public sealed record CodeLanguage(
    string Id,
    string DisplayName,
    IReadOnlySet<string> Keywords,
    string? LineComment,
    string? BlockCommentOpen,
    string? BlockCommentClose,
    IReadOnlyList<char> StringDelimiters,
    bool HasTags = false,
    char? VariablePrefix = null);

/// <summary>
/// A single-pass scanner that colours fenced code blocks.
/// </summary>
/// <remarks>
/// Hand-written to avoid a parsing dependency (AGENTS.md dependency rules). It is a lexer, not a
/// parser: strings, comments, numbers and keywords only, so languages needing real structure (XML)
/// get an approximation.
/// </remarks>
public static class CodeHighlighter
{
    private static readonly CodeLanguage CSharp = new("csharp", "C#",
        Set("abstract", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "get", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected", "public", "readonly", "record", "ref", "return", "sbyte", "sealed", "set", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "var", "virtual", "void", "volatile", "when", "where", "while", "yield"),
        "//", "/*", "*/", ['"', '\'']);

    private static readonly CodeLanguage Kql = new("kql", "KQL",
        Set("and", "as", "asc", "between", "by", "case", "consume", "contains", "count", "datatable", "desc", "distinct", "evaluate", "extend", "facet", "filter", "find", "fork", "getschema", "has", "in", "invoke", "join", "let", "limit", "lookup", "make-series", "materialize", "mv-apply", "mv-expand", "not", "on", "or", "order", "parse", "print", "project", "project-away", "project-rename", "range", "reduce", "render", "sample", "scan", "search", "serialize", "sort", "summarize", "take", "top", "union", "where", "ago", "bin", "now", "startofday", "todatetime", "tostring", "toint", "iff", "isnotempty", "isempty", "strcat", "split"),
        "//", null, null, ['\'', '"']);

    private static readonly CodeLanguage Sql = new("sql", "SQL",
        Set("add", "all", "alter", "and", "any", "as", "asc", "begin", "between", "by", "case", "cast", "check", "column", "commit", "constraint", "create", "cross", "database", "declare", "default", "delete", "desc", "distinct", "drop", "else", "end", "exec", "exists", "foreign", "from", "full", "group", "having", "if", "in", "index", "inner", "insert", "into", "is", "join", "key", "left", "like", "limit", "not", "null", "offset", "on", "or", "order", "outer", "primary", "procedure", "right", "rollback", "select", "set", "table", "then", "top", "transaction", "truncate", "union", "unique", "update", "values", "view", "when", "where", "with"),
        "--", "/*", "*/", ['\'']);

    private static readonly CodeLanguage Json = new("json", "JSON",
        Set("true", "false", "null"), null, null, null, ['"']);

    private static readonly CodeLanguage Xml = new("xml", "XML",
        Set(), null, "<!--", "-->", ['"', '\''], HasTags: true);

    private static readonly CodeLanguage JavaScript = new("javascript", "JavaScript",
        Set("async", "await", "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "export", "extends", "false", "finally", "for", "from", "function", "if", "import", "in", "instanceof", "let", "new", "null", "of", "return", "static", "super", "switch", "this", "throw", "true", "try", "typeof", "undefined", "var", "void", "while", "with", "yield"),
        "//", "/*", "*/", ['"', '\'', '`']);

    private static readonly CodeLanguage PowerShell = new("powershell", "PowerShell",
        Set("begin", "break", "catch", "class", "continue", "data", "do", "dynamicparam", "else", "elseif", "end", "enum", "exit", "filter", "finally", "for", "foreach", "from", "function", "hidden", "if", "in", "param", "process", "return", "switch", "throw", "trap", "try", "until", "using", "while", "workflow"),
        "#", "<#", "#>", ['"', '\''], VariablePrefix: '$');

    private static readonly CodeLanguage PlainText = new("text", "Texto simples", Set(), null, null, null, []);

    /// <summary>The languages offered in the editor, in the order they are shown.</summary>
    public static IReadOnlyList<CodeLanguage> Languages { get; } =
        [PlainText, CSharp, Kql, Sql, Json, Xml, JavaScript, PowerShell];

    /// <summary>Resolves a fence label. Unknown labels fall back to plain text, never to an error.</summary>
    public static CodeLanguage Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return PlainText;
        var key = id.Trim().ToLowerInvariant();
        foreach (var language in Languages)
            if (language.Id == key) return language;
        return key switch
        {
            "cs" or "c#" or "dotnet" => CSharp,
            "kusto" => Kql,
            "tsql" or "t-sql" or "mssql" or "mysql" => Sql,
            "js" or "ts" or "typescript" => JavaScript,
            "ps" or "ps1" or "pwsh" => PowerShell,
            "html" or "xaml" or "csproj" or "svg" => Xml,
            _ => PlainText
        };
    }

    public static IReadOnlyList<CodeToken> Tokenize(string? code, string? languageId) =>
        Tokenize(code, Resolve(languageId));

    public static IReadOnlyList<CodeToken> Tokenize(string? code, CodeLanguage language)
    {
        var tokens = new List<CodeToken>();
        if (string.IsNullOrEmpty(code)) return tokens;

        var plain = new System.Text.StringBuilder();
        var index = 0;

        void FlushPlain()
        {
            if (plain.Length == 0) return;
            tokens.Add(new CodeToken(CodeTokenKind.Plain, plain.ToString()));
            plain.Clear();
        }

        while (index < code.Length)
        {
            if (language.BlockCommentOpen is { } open && Matches(code, index, open))
            {
                FlushPlain();
                var close = language.BlockCommentClose!;
                var end = code.IndexOf(close, index + open.Length, StringComparison.Ordinal);
                var stop = end < 0 ? code.Length : end + close.Length;
                tokens.Add(new CodeToken(CodeTokenKind.Comment, code[index..stop]));
                index = stop;
                continue;
            }

            if (language.LineComment is { } line && Matches(code, index, line))
            {
                FlushPlain();
                var end = code.IndexOf('\n', index);
                var stop = end < 0 ? code.Length : end;
                tokens.Add(new CodeToken(CodeTokenKind.Comment, code[index..stop]));
                index = stop;
                continue;
            }

            if (language.StringDelimiters.Contains(code[index]))
            {
                FlushPlain();
                tokens.Add(new CodeToken(CodeTokenKind.String, ReadString(code, ref index)));
                continue;
            }

            if (language.HasTags && code[index] == '<')
            {
                FlushPlain();
                var end = code.IndexOf('>', index);
                var stop = end < 0 ? code.Length : end + 1;
                tokens.Add(new CodeToken(CodeTokenKind.Tag, code[index..stop]));
                index = stop;
                continue;
            }

            if (language.VariablePrefix is { } prefix && code[index] == prefix)
            {
                FlushPlain();
                var start = index++;
                while (index < code.Length && (char.IsLetterOrDigit(code[index]) || code[index] is '_' or ':')) index++;
                tokens.Add(new CodeToken(CodeTokenKind.Keyword, code[start..index]));
                continue;
            }

            if (char.IsAsciiDigit(code[index]) && (index == 0 || !IsWordCharacter(code[index - 1])))
            {
                FlushPlain();
                var start = index;
                while (index < code.Length && (char.IsAsciiLetterOrDigit(code[index]) || code[index] is '.' or '_')) index++;
                tokens.Add(new CodeToken(CodeTokenKind.Number, code[start..index]));
                continue;
            }

            if (IsWordStart(code[index]))
            {
                var start = index;
                while (index < code.Length && IsWordCharacter(code[index])) index++;
                var word = code[start..index];
                if (language.Keywords.Contains(word.ToLowerInvariant()) && IsKeywordMatch(language, word))
                {
                    FlushPlain();
                    tokens.Add(new CodeToken(CodeTokenKind.Keyword, word));
                }
                else plain.Append(word);
                continue;
            }

            plain.Append(code[index++]);
        }

        FlushPlain();
        return tokens;
    }

    /// <summary>
    /// C# and JavaScript are case-sensitive, so `Public` is an identifier and must not be
    /// coloured as `public`. SQL and KQL are not, and are written both ways in practice.
    /// </summary>
    private static bool IsKeywordMatch(CodeLanguage language, string word) =>
        language.Id is "sql" or "kql" or "powershell" || language.Keywords.Contains(word);

    private static string ReadString(string code, ref int index)
    {
        var quote = code[index];
        var start = index++;
        while (index < code.Length)
        {
            if (code[index] == '\\' && index + 1 < code.Length) { index += 2; continue; }
            if (code[index] == quote) { index++; break; }
            // An unterminated string stops at the line end instead of swallowing the block.
            if (code[index] == '\n') break;
            index++;
        }
        return code[start..index];
    }

    private static bool Matches(string code, int index, string token) =>
        index + token.Length <= code.Length && string.CompareOrdinal(code, index, token, 0, token.Length) == 0;

    private static bool IsWordStart(char c) => char.IsLetter(c) || c is '_' or '-';
    private static bool IsWordCharacter(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';

    private static IReadOnlySet<string> Set(params string[] words) => new HashSet<string>(words, StringComparer.Ordinal);
}
