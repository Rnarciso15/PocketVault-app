// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Servidor estático local para validação visual.
//   node design-system/tools/serve.mjs <pasta> <porta> [prefixo=pasta]
// (o prefixo vai sem «/» inicial: o Git Bash converteria «/x» num caminho do Windows)
import { startStaticServer } from "./static-server.mjs";

const [folder, portText, mountSpec] = process.argv.slice(2);
const mount = mountSpec ? { prefix: mountSpec.split("=")[0], root: mountSpec.split("=")[1] } : null;
const { port } = await startStaticServer(folder, Number(portText), mount);
console.log(`a servir ${folder} em http://127.0.0.1:${port}/`);
