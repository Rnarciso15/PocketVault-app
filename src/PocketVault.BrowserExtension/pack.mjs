// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Empacota `dist/` num ZIP determinístico (ordem alfabética, data fixa, DEFLATE) mais o SHA-256, em artifacts/release/.
// Recusa o placeholder de origem (`vault.example`): o ZIP oficial só se gera com a origem real do servidor.
import { createHash } from "node:crypto";
import { mkdir, readdir, readFile, stat, writeFile } from "node:fs/promises";
import path from "node:path";
import { deflateRawSync, crc32 } from "node:zlib";
import { fileURLToPath } from "node:url";

const root = path.dirname(fileURLToPath(import.meta.url));
const dist = path.join(root, "dist");
const outDir = path.resolve(root, "../../artifacts/release");

async function walk(dir, base = "") {
    const files = [];
    for (const entry of (await readdir(dir, { withFileTypes: true })).sort((a, b) => (a.name < b.name ? -1 : 1))) {
        const relative = base ? `${base}/${entry.name}` : entry.name;
        if (entry.isDirectory()) files.push(...await walk(path.join(dir, entry.name), relative));
        else files.push(relative);
    }
    return files;
}

export function buildZip(entries) {
    const local = [], central = [];
    let offset = 0;
    const dosTime = 0, dosDate = (46 << 9) | (1 << 5) | 1; // 2026-01-01 00:00:00, fixo para ser reprodutível
    for (const { name, data } of entries) {
        const nameBytes = Buffer.from(name, "utf8");
        const packed = deflateRawSync(data, { level: 9 });
        const crc = crc32(data) >>> 0;
        const header = Buffer.alloc(30);
        header.writeUInt32LE(0x04034b50, 0); header.writeUInt16LE(20, 4); header.writeUInt16LE(0x0800, 6); header.writeUInt16LE(8, 8);
        header.writeUInt16LE(dosTime, 10); header.writeUInt16LE(dosDate, 12); header.writeUInt32LE(crc, 14);
        header.writeUInt32LE(packed.length, 18); header.writeUInt32LE(data.length, 22); header.writeUInt16LE(nameBytes.length, 26);
        local.push(header, nameBytes, packed);
        const cd = Buffer.alloc(46);
        cd.writeUInt32LE(0x02014b50, 0); cd.writeUInt16LE(20, 4); cd.writeUInt16LE(20, 6); cd.writeUInt16LE(0x0800, 8); cd.writeUInt16LE(8, 10);
        cd.writeUInt16LE(dosTime, 12); cd.writeUInt16LE(dosDate, 14); cd.writeUInt32LE(crc, 16);
        cd.writeUInt32LE(packed.length, 20); cd.writeUInt32LE(data.length, 24); cd.writeUInt16LE(nameBytes.length, 28); cd.writeUInt32LE(offset, 42);
        central.push(cd, nameBytes);
        offset += header.length + nameBytes.length + packed.length;
    }
    const centralBuffer = Buffer.concat(central);
    const end = Buffer.alloc(22);
    end.writeUInt32LE(0x06054b50, 0); end.writeUInt16LE(entries.length, 8); end.writeUInt16LE(entries.length, 10);
    end.writeUInt32LE(centralBuffer.length, 12); end.writeUInt32LE(offset, 16);
    return Buffer.concat([...local, centralBuffer, end]);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
    await stat(dist).catch(() => { throw new Error("dist/ não existe: corre `npm run build` primeiro."); });
    const manifestText = await readFile(path.join(dist, "manifest.json"), "utf8");
    if (/vault\.example/.test(manifestText)) throw new Error("O manifesto ainda tem a origem de exemplo (vault.example); gera o build com a origem oficial.");
    // Um build `test` (loopback HTTP para o ensaio em browser) nunca pode seguir num pacote de distribuição.
    if (/http:\/\/(localhost|127\.0\.0\.1|\[::1\])/.test(manifestText)) throw new Error("O manifesto tem permissões de loopback (build de ensaio); gera o pacote com POCKETVAULT_SAVE_PROMPT=off ou on.");
    const manifest = JSON.parse(manifestText);
    const files = (await walk(dist)).filter(file => !file.endsWith(".map"));
    const entries = [];
    for (const name of files) entries.push({ name, data: await readFile(path.join(dist, name)) });
    const zip = buildZip(entries);
    await mkdir(outDir, { recursive: true });
    const file = `pocketvault-extension-${manifest.version}${manifest.key ? "" : "-store"}.zip`;
    await writeFile(path.join(outDir, file), zip);
    const sha = createHash("sha256").update(zip).digest("hex");
    await writeFile(path.join(outDir, `${file}.sha256`), `${sha}  ${file}\n`);
    console.log(`${file} ${zip.length} bytes sha256=${sha}`);
}
