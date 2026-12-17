// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { createServer } from "node:http";
import { once } from "node:events";
import { randomUUID } from "node:crypto";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";

const repository = join(dirname(fileURLToPath(import.meta.url)), "../../..");
const smokeScript = join(repository, "scripts/loadtest/smoke-check.mjs");

test("smoke does not send chunks or records after document begin fails", async () => {
  const requests = [];
  const server = createServer(async (request, response) => {
    const chunks = [];
    for await (const chunk of request) chunks.push(chunk);
    const url = new URL(request.url, "http://127.0.0.1");
    requests.push({ method: request.method, path: url.pathname });
    const send = (status, body = {}) => {
      response.writeHead(status, { "Content-Type": "application/json" });
      response.end(JSON.stringify(body));
    };

    if (url.pathname === "/__loadtest/seed") {
      const count = Number(url.searchParams.get("n"));
      send(200, { quotaBytes: 1_000_000, accounts: Array.from({ length: count }, () => ({
        session: randomUUID(), vaultId: randomUUID(), recordIds: [randomUUID()]
      })) });
    } else if (url.pathname === "/api/auth/antiforgery") {
      response.writeHead(200, { "Content-Type": "application/json", "Set-Cookie": "synthetic-antiforgery=ok; Path=/; HttpOnly" });
      response.end(JSON.stringify({ requestToken: "synthetic-token" }));
    } else if (/\/documents\/[0-9a-f-]+$/i.test(url.pathname) && request.method === "POST") {
      send(500, { error: "synthetic begin failure" });
    } else if (url.pathname === "/__loadtest/verify") {
      send(200, { leasesActive: 0, reservationsStuck: 0, reservationsActive: 0, contentsUploading: 0, storageCounterMatches: true,
        serverErrorLogs: {}, contentsCommitted: 0, documentFilesOnDisk: 0 });
    } else if (url.pathname.endsWith("/replica")) send(200, { entries: [{}] });
    else if (url.pathname.endsWith("/records/entries") && request.method === "POST") send(201);
    else if (url.pathname.includes("/records/entries/") && request.method === "PUT") send(200);
    else if (url.pathname.includes("/records/entries/") && request.method === "DELETE") send(204);
    else send(200, {});
  });

  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const { port } = server.address();
  try {
    const child = spawn(process.execPath, [smokeScript, "--base", `http://127.0.0.1:${port}`,
      "--clients", "1", "--big-mb", "0", "--records", "0", "--cold", "0", "--contention", "1"],
    { cwd: repository, stdio: ["ignore", "pipe", "pipe"] });
    child.stdout.resume();
    child.stderr.resume();
    const [exitCode] = await once(child, "close");

    assert.equal(exitCode, 1, "the injected begin failure must fail the smoke");
    assert.equal(requests.filter(({ method, path }) => method === "POST" && /\/documents\/[0-9a-f-]+$/i.test(path)).length, 3);
    assert.equal(requests.filter(({ path }) => path.includes("/chunks/") || path.endsWith("/commit")
      || path.endsWith("/records/documents")).length, 0);
  } finally {
    server.closeAllConnections();
    server.close();
  }
});
