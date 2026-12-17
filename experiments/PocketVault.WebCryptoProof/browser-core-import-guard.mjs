// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import path from "node:path";

const forbiddenModule = /(?:^|[/.-])(?:dom|chrome|extension|popup|content-script|ui|origin|http|cookies?|transport|account-page|vault-page)(?:$|[/.-])/i;

// Lexer exclusivo dos testes: não executa código e não depende do build Web.
function tokensOf(source) {
    const tokens = [];
    let offset = 0;
    const emit = (type, value) => tokens.push({ type, value });

    function quotedString() {
        const quote = source[offset++];
        let value = "";
        while (offset < source.length) {
            let character = source[offset++];
            if (character === quote) { emit("string", value); return; }
            if (character !== "\\") { value += character; continue; }
            character = source[offset++];
            if (["\n", "\u2028", "\u2029"].includes(character)) { continue; }
            if (character === "\r") { if (source[offset] === "\n") { offset++; } continue; }
            if (character === "x" || character === "u") {
                const braced = character === "u" && source[offset] === "{";
                if (braced) { offset++; }
                const end = braced ? source.indexOf("}", offset) : offset + (character === "x" ? 2 : 4);
                const digits = source.slice(offset, end);
                assert.match(digits, /^[0-9a-f]+$/i, "Invalid string escape");
                value += String.fromCodePoint(Number.parseInt(digits, 16));
                offset = end + (braced ? 1 : 0);
            } else {
                const escapes = { n: "\n", r: "\r", t: "\t", b: "\b", f: "\f", v: "\v", "0": "\0" };
                value += escapes[character] ?? character;
            }
        }
        assert.fail("Unterminated string literal");
    }

    function templateLiteral() {
        offset++;
        emit("template", "`");
        while (offset < source.length) {
            if (source[offset] === "\\") { offset += 2; }
            else if (source[offset] === "`") { offset++; emit("template", "`"); return; }
            else if (source[offset] === "$" && source[offset + 1] === "{") {
                offset += 2;
                emit("symbol", "${");
                scan(true);
            } else { offset++; }
        }
        assert.fail("Unterminated template literal");
    }

    function startsRegex() {
        const previous = tokens.at(-1);
        return !previous || previous.type === "control-end" || previous.value === "=>" ||
            (previous.type === "symbol" && "([{:;,=!?~+-*/%&|^".includes(previous.value)) ||
            (previous.type === "identifier" && ["return", "throw", "case", "delete", "void", "typeof", "yield", "await", "in", "of", "instanceof"].includes(previous.value));
    }

    function regexLiteral() {
        offset++;
        let inClass = false;
        while (offset < source.length) {
            const character = source[offset++];
            if (character === "\\") { offset++; }
            else if (character === "[") { inClass = true; }
            else if (character === "]") { inClass = false; }
            else if (character === "/" && !inClass) {
                while (/[a-z]/i.test(source[offset] ?? "")) { offset++; }
                emit("regex", "/");
                return;
            }
        }
        assert.fail("Unterminated regex literal");
    }

    function scan(templateExpression = false) {
        let braces = 0;
        const parens = [];
        while (offset < source.length) {
            const character = source[offset];
            if (/\s/.test(character)) { offset++; continue; }
            if (source.startsWith("//", offset)) {
                offset += 2;
                while (offset < source.length && !/[\n\r\u2028\u2029]/.test(source[offset])) { offset++; }
                continue;
            }
            if (source.startsWith("/*", offset)) {
                const end = source.indexOf("*/", offset + 2);
                assert.ok(end >= 0, "Unterminated comment");
                offset = end + 2;
                continue;
            }
            if (character === "\"" || character === "'") { quotedString(); continue; }
            if (character === "`") { templateLiteral(); continue; }
            if (character === "/" && startsRegex()) { regexLiteral(); continue; }
            if (/[a-z_$]/i.test(character)) {
                const start = offset++;
                while (/[a-z0-9_$]/i.test(source[offset] ?? "")) { offset++; }
                emit("identifier", source.slice(start, offset));
                continue;
            }
            if (character === "{") { braces++; }
            if (character === "}") {
                if (templateExpression && braces === 0) { offset++; emit("symbol", "}"); return; }
                braces--;
            }
            if (character === "(") { parens.push(["if", "while", "for", "with", "switch", "catch"].includes(tokens.at(-1)?.value)); }
            if (character === ")" && parens.pop()) { offset++; emit("control-end", ")"); continue; }
            const pair = source.slice(offset, offset + 2);
            if (["?.", "++", "--", "=>"].includes(pair)) { offset += 2; emit("symbol", pair); }
            else { offset++; emit("symbol", character); }
        }
        assert.ok(!templateExpression, "Unterminated template expression");
    }
    scan();
    return tokens;
}

export function validateImports(source, file, packageRoot) {
    const tokens = tokensOf(source);
    function validateSpecifier(specifier) {
        assert.ok(specifier.startsWith("."), `BrowserCore external import: ${specifier}`);
        const relative = path.relative(packageRoot, path.resolve(path.dirname(file), specifier));
        assert.ok(!relative.startsWith("..") && !path.isAbsolute(relative), `BrowserCore escaping import: ${specifier}`);
        assert.doesNotMatch(specifier, forbiddenModule, `BrowserCore platform import: ${specifier}`);
    }
    for (let index = 0; index < tokens.length; index++) {
        const token = tokens[index];
        if (token.type !== "identifier" || !["import", "export"].includes(token.value) ||
            [".", "?."].includes(tokens[index - 1]?.value)) { continue; }
        const next = tokens[index + 1];
        if (token.value === "import" && next?.value === "(") {
            assert.equal(tokens[index + 2]?.type, "string", "Computed imports bypass the package boundary");
            assert.equal(tokens[index + 3]?.value, ")", "Computed imports bypass the package boundary");
            validateSpecifier(tokens[index + 2].value);
        } else if (token.value === "import" && next?.type === "string") {
            validateSpecifier(next.value);
        } else if ((token.value === "import" && next?.value !== ".") ||
            (token.value === "export" && ["{", "*"].includes(next?.value))) {
            let braces = 0;
            for (let cursor = index + 1; cursor < tokens.length; cursor++) {
                const candidate = tokens[cursor];
                if (candidate.value === ";") { break; }
                if (candidate.value === "{") { braces++; }
                if (candidate.value === "}") { braces--; }
                if (braces === 0 && candidate.type === "identifier" && candidate.value === "from" && tokens[cursor + 1]?.type === "string") {
                    validateSpecifier(tokens[cursor + 1].value);
                    break;
                }
            }
        }
    }
}
