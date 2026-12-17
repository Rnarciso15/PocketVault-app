// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera os artefactos por plataforma a partir de design-system/tokens/*.json.
//   node design-system/tools/build.mjs           escreve design-system/generated/*
//   node design-system/tools/build.mjs --check   falha se generated/ não corresponder aos tokens (usado nos testes)
// Reprodutível: sem datas, sem aleatoriedade, ordem fixa.
import { mkdirSync, readFileSync, writeFileSync, existsSync } from "node:fs";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { createHash } from "node:crypto";
import { ROOT, loadTokens, resolveTokens, loadAliases, cssName, cssValue, parseColor, flatten, toHex } from "./lib/tokens.mjs";

const OUT = join(ROOT, "generated");
const HEADER = "/* Gerado por design-system/tools/build.mjs a partir de design-system/tokens/*.json. NÃO EDITAR À MÃO. */";

export function build() {
    const { flat, problems: p1 } = loadTokens();
    const { values, problems: p2 } = resolveTokens(flat);
    const problems = [...p1, ...p2];
    if (problems.length) throw new Error("Tokens inválidos:\n" + problems.join("\n"));
    const aliases = loadAliases();
    const files = new Map();

    const tokenLines = (filter) => [...flat.values()]
        .filter(t => filter(t) && t.file !== "breakpoints")
        .map(t => `  ${cssName(t.id)}: ${cssValue(t, values.get(t.id))};`);

    // Substituições responsivas (ex.: margem lateral): max-width vindo dos breakpoints.
    const responsive = JSON.parse(readFileSync(join(ROOT, "tokens", "spacing.json"), "utf8")).$responsive ?? {};
    const deref = ref => { const m = /^\{([a-z0-9.-]+)\}$/.exec(ref); const id = m ? m[1] : ref; if (!values.has(id)) throw new Error(`referência responsiva desconhecida: ${ref}`); return values.get(id); };
    const responsiveCss = Object.entries(responsive).filter(([k]) => !k.startsWith("$")).flatMap(([id, steps]) =>
        steps.map(step => `@media (max-width: ${deref(step.max)}) {\n  :root { ${cssName(id)}: ${deref(step.value)}; }\n}`));
    files.set("tokens.css", [HEADER, ":root {", "  color-scheme: dark;", ...tokenLines(() => true), "}", ...responsiveCss, ""].join("\n"));

    const aliasCss = (map, title) => [HEADER, `/* ${title} */`, ":root {",
        ...Object.entries(map).map(([legacy, id]) => {
            if (!flat.has(id)) throw new Error(`alias ${legacy} aponta para token inexistente ${id}`);
            return `  ${legacy}: var(${cssName(id)});`;
        }), "}", ""].join("\n");
    files.set("aliases-help.css", aliasCss(aliases.help, "Nomes históricos do Help Center."));
    files.set("aliases-landing.css", aliasCss(aliases.landing, "Nomes históricos da landing (só para prova de equivalência e adoção futura)."));

    files.set("extension-tokens.css", [HEADER, "/* Extensão Chrome/Edge: só o que o popup precisa. Sem modo claro. */", ":root {", "  color-scheme: dark;",
        ...tokenLines(t => ["colors", "radius", "motion", "typography"].includes(t.file) && !t.id.startsWith("color.alpha.")), "}", ""].join("\n"));

    files.set("tokens.json", JSON.stringify({
        $generated: "design-system/tools/build.mjs",
        tokens: Object.fromEntries([...flat.values()].map(t => [t.id, { value: values.get(t.id), type: t.type }]))
    }, null, 2) + "\n");

    files.set("PocketVaultTokens.xaml", xaml(flat, values, aliases.wpf));
    files.set("email-tokens.json", JSON.stringify(email(flat, values), null, 2) + "\n");
    const catalog = JSON.parse(readFileSync(join(ROOT, "../branding/services/catalog.json"), "utf8"));
    if (!/^#[0-9a-f]{6}$/i.test(catalog.foreground) || !catalog.monogramPalette.length) throw new Error("Paleta de monograma inválida");
    const hosts = new Set();
    for (const brand of catalog.brands) {
        if (!/^[a-z0-9.-]+$/.test(brand.host) || hosts.has(brand.host)
            || !/^#[0-9a-f]{6}$/i.test(brand.colour)
            || (brand.foreground && !/^#[0-9a-f]{6}$/i.test(brand.foreground))
            || (brand.image !== null && !/^[a-z0-9][a-z0-9.-]*\.png$/.test(brand.image))
            || (brand.subdomains ?? []).some(h => !/^[a-z0-9.-]+$/.test(h) || !h.endsWith(`.${brand.host}`))) throw new Error("Marca inválida no catálogo local");
        hosts.add(brand.host);
    }
    const literal = value => value === null ? "null" : JSON.stringify(value);
    files.set("ServiceBrands.g.cs", [
        "// Gerado a partir de branding/services/catalog.json; não editar.",
        "#nullable enable",
        "namespace PocketVault.App.Presentation;",
        "public static partial class ServiceIcon {",
        `    private const string MonogramForeground = ${literal(catalog.foreground)};`,
        `    private static readonly string[] MonogramPalette = [${catalog.monogramPalette.map(literal).join(", ")}];`,
        "    private static readonly (string Host, string Colour, string? Image, string Foreground, string[] ImageHosts)[] Brands = [",
        ...catalog.brands.map(b => `        (${[b.host, b.colour, b.image, b.foreground ?? catalog.foreground].map(literal).join(", ")}, [${(b.subdomains ?? []).map(literal).join(", ")}]),`),
        "    ];", "}", ""
    ].join("\n"));
    const runtimeCatalog = {
        brands: catalog.brands.map(({ host, image, subdomains }) => ({ host, image, subdomains })),
        monogramPalette: catalog.monogramPalette
    };
    files.set("service-brands.js", `// Gerado a partir de branding/services/catalog.json; não editar.\nexport const catalog = ${JSON.stringify(runtimeCatalog)};\n`);
    const images = [...new Set(catalog.brands.map(b => b.image).filter(Boolean))];
    const sprite = images.map((file, index) => {
        const bytes = readFileSync(join(ROOT, "../branding/services", file));
        if (bytes.subarray(0, 8).toString("hex") !== "89504e470d0a1a0a" || bytes.readUInt32BE(16) !== 64 || bytes.readUInt32BE(20) !== 64
            || createHash("sha256").update(bytes).digest("hex") !== catalog.provenance[file]?.sha256) throw new Error(`Recurso de marca inválido: ${file}`);
        return `<view id="${file.slice(0, -4)}" viewBox="${index * 64} 0 64 64"/><image x="${index * 64}" y="0" width="64" height="64" href="data:image/png;base64,${bytes.toString("base64")}"/>`;
    }).join("");
    files.set("service-icons.svg", `<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">${sprite}</svg>\n`);
    files.set("service-icons.css", [
        HEADER,
        ".pv-avatar.pv-service-avatar { background: var(--service-background); color: var(--service-foreground); }",
        ".pv-service-avatar img { display: block; width: 100%; height: 100%; object-fit: contain; }",
        ...catalog.brands.map((b, i) => `.pv-service-${i} { --service-background: ${b.colour}; --service-foreground: ${b.foreground ?? catalog.foreground}; }`),
        ...catalog.monogramPalette.map((c, i) => {
            if (!/^#[0-9a-f]{6}$/i.test(c)) throw new Error("Cor de monograma inválida");
            return `.pv-service-fallback-${i} { --service-background: ${c}; --service-foreground: ${catalog.foreground}; }`;
        }), ""
    ].join("\n"));
    return files;
}

// ---- WPF ------------------------------------------------------------------------------------------------------------------
const pascal = id => id.split(".").map(s => s.split("-").map(w => w.charAt(0).toUpperCase() + w.slice(1)).join("")).join(".");
function argb(text) {
    const c = parseColor(text);
    if (!c) return null;
    const hex = v => Math.round(v).toString(16).padStart(2, "0").toUpperCase();
    return `#${hex(c.a * 255)}${hex(c.r)}${hex(c.g)}${hex(c.b)}`;
}
function xaml(flat, values, aliases = {}) {
    const lines = [
        "<!-- Gerado por design-system/tools/build.mjs a partir de design-system/tokens/*.json. NÃO EDITAR À MÃO. -->",
        "<!-- Recursos PvDs.* e aliases Pv.* consumidos por Themes/VaultPalette.xaml. -->",
        "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"",
        "                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"",
        "                    xmlns:sys=\"clr-namespace:System;assembly=mscorlib\">"
    ];
    for (const t of flat.values()) {
        const value = values.get(t.id);
        const key = pascal(t.id);
        if (t.type === "color") {
            const color = argb(value);
            if (!color) continue;
            const rest = key.replace(/^Color./, "");
            lines.push(`    <Color x:Key="PvDs.Color.${rest}">${color}</Color>`);
            lines.push(`    <SolidColorBrush x:Key="PvDs.Brush.${rest}" Color="{StaticResource PvDs.Color.${rest}}"/>`);
        } else if (t.type === "dimension" && /^-?\d+(\.\d+)?px$/.test(value) && t.file !== "breakpoints") {
            const n = parseFloat(value);
            lines.push(t.file === "radius" && t.id.startsWith("radius.")
                ? `    <CornerRadius x:Key="PvDs.${key}">${n}</CornerRadius>`
                : `    <sys:Double x:Key="PvDs.${key}">${n}</sys:Double>`);
        } else if (t.type === "number" && t.file === "motion" && typeof value === "number") {
            // Só o movimento: as alturas de linha (typography) continuam fora do WPF.
            lines.push(`    <sys:Double x:Key="PvDs.${key}">${value}</sys:Double>`);
        } else if (t.type === "duration") {
            lines.push(`    <Duration x:Key="PvDs.${key}">0:0:${(parseFloat(value) / 1000).toFixed(3)}</Duration>`);
        } else if (t.type === "fontFamily" && t.id === "font.family.sans") {
            lines.push(`    <FontFamily x:Key="PvDs.${key}">Segoe UI Variable, Segoe UI</FontFamily>`);
        } else if (t.type === "fontWeight") {
            lines.push(`    <FontWeight x:Key="PvDs.${key}">${value >= 700 ? "Bold" : value >= 600 ? "SemiBold" : value >= 500 ? "Medium" : "Normal"}</FontWeight>`);
        }
    }
    for (const [key, id] of Object.entries(aliases)) {
        const token = flat.get(id);
        if (!/^Pv\.[A-Za-z0-9.]+$/.test(key) || !token) throw new Error(`Alias WPF inválido: ${key}`);
        const value = values.get(id);
        if (token.type === "color") lines.push(`    <Color x:Key="${key}">${argb(value)}</Color>`);
        else if (token.type === "fontFamily") lines.push(`    <FontFamily x:Key="${key}">Segoe UI Variable, Segoe UI</FontFamily>`);
        else if (id.startsWith("radius.")) lines.push(`    <CornerRadius x:Key="${key}">${parseFloat(value)}</CornerRadius>`);
        else throw new Error(`Tipo de alias WPF não suportado: ${id}`);
    }
    lines.push("</ResourceDictionary>", "");
    return lines.join("\n");
}

// ---- Email ----------------------------------------------------------------------------------------------------------------
// Clientes de correio ignoram variáveis CSS e muitas vezes cores com alfa: só hex plano, estilos em linha, tabelas.
// Alguns clientes (modo escuro forçado, Outlook) podem inverter ou ignorar cores; o texto escuro sobre fundo claro
// nunca é imposto: o fallback é sempre «texto claro sobre grafite» com `bgcolor` explícito.
function email(flat, values) {
    const hex = id => {
        const surface = parseColor(values.get("color.surface.primary"));
        const c = parseColor(values.get(id));
        return toHex(flatten(c, surface));
    };
    const font = "'Segoe UI', Arial, sans-serif";
    const c = {
        page: hex("color.surface.page"), card: hex("color.surface.primary"), textPrimary: hex("color.text.primary"),
        textSecondary: hex("color.text.secondary"), border: hex("color.border.subtle"), link: hex("color.text.link"),
        button: hex("color.accent.fill"), onButton: hex("color.text.on-accent"), footerText: hex("color.text.footer")
    };
    return {
        $generated: "design-system/tools/build.mjs",
        font,
        colors: c,
        inline: {
            body: `margin:0;padding:0;background-color:${c.page};color:${c.textPrimary};font-family:${font};`,
            card: `background-color:${c.card};border:1px solid ${c.border};border-radius:12px;`,
            heading: `margin:0 0 12px;color:${c.textPrimary};font-family:${font};font-size:22px;line-height:1.2;font-weight:650;`,
            paragraph: `margin:0 0 16px;color:${c.textSecondary};font-family:${font};font-size:15px;line-height:1.6;`,
            link: `color:${c.link};text-decoration:underline;`,
            button: `display:inline-block;padding:12px 24px;background-color:${c.button};color:${c.onButton};border-radius:8px;font-family:${font};font-size:15px;font-weight:600;text-decoration:none;`,
            divider: `border:0;border-top:1px solid ${c.border};margin:24px 0;`,
            footer: `color:${c.footerText};font-family:${font};font-size:13px;line-height:1.5;`
        },
        notes: [
            "Usar tabelas e atributos bgcolor/color além do estilo em linha.",
            "Não depender de variáveis CSS, gradientes nem sombras.",
            "Se um cliente impuser outro esquema de cores, o contraste mínimo (4,5:1) vem do par texto/fundo, nunca só da cor do fundo."
        ]
    };
}

// ---- execução -------------------------------------------------------------------------------------------------------------
if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const check = process.argv.includes("--check");
    const files = build();
    if (check) {
        const stale = [...files].filter(([name, content]) => !existsSync(join(OUT, name)) || readFileSync(join(OUT, name), "utf8").replace(/\r\n/g, "\n") !== content);
        if (stale.length) { console.error("generated/ desatualizado: " + stale.map(([n]) => n).join(", ") + "\nCorre: node design-system/tools/build.mjs"); process.exit(1); }
        console.log(`generated/ em dia (${files.size} ficheiros).`);
    } else {
        mkdirSync(OUT, { recursive: true });
        for (const [name, content] of files) writeFileSync(join(OUT, name), content);
        console.log(`gerados ${files.size} ficheiros em design-system/generated/`);
    }
}
