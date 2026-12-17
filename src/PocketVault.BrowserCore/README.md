# PocketVault BrowserCore

Pacote ESM local `@pocketvault/browser-core`, sem dependências npm. É a implementação canónica
do protocolo criptográfico dos clientes browser; o Web e a foundation Manifest V3 em
`src/PocketVault.BrowserExtension` consomem-no. Os fluxos autenticados da extensão e a instalação
em Chrome/Edge Stable continuam por validar; Autofill, deteção de formulários e save/update não
estão implementados nem devem ser anunciados. Os vetores Desktop/Web continuam em
`experiments/PocketVault.WebCryptoProof`.

Os módulos estão em `kdf`, `headers`, `keys`, `envelopes`, `records`, `sessions` e
`password-generator`. Incluem Argon2id e os seus limites, PVHC/PVLT, unwrap, payloads/AAD/cifra
de entradas, notas, metadados e conteúdo de documentos, geração de passwords e sessão de chaves.
Não dependem de DOM, Chrome, UI, conta, origem, cookies ou transporte HTTP.

`createMasterKeyDeriver(loadWasmBytes)` recebe uma função assíncrona que devolve os bytes do
WASM escolhido pelo booleano SIMD. O core mantém validação, memória reutilizável, limites e
limpeza; a instância criada uma vez pelo Web preserva o runtime partilhado existente.
Os binários WASM e a sua licença continuam nos caminhos públicos originais do Web; a biblioteca
JS vendored e o notice vivem neste pacote. Nenhuma origem de recurso ou dependência foi acrescentada.

`unlockVaultInBrowser(password, header, deriveMasterKey)` recebe o derivador na fronteira de
composição. `createBrowserVaultSession({ unlock, ...options })` recebe esse fluxo composto e mantém
o contrato de operações sem expor chaves. `lock`, gerações, deadlines, timers e limpeza owned
pertencem ao core. O adaptador Web conserva os listeners de visibilidade, atividade, `pagehide`
e a sua remoção em `dispose`; os outros clientes têm de definir o respetivo ciclo de vida.

O projeto Web inclui os inputs deste pacote no build incremental. O Vite incorpora os módulos no
bundle local com hash, preservando a CSP e a publicação actual; nada neste diretório é servido
diretamente. O teste `browser-core-boundary-test.mjs` faz parte de `npm test` da prova WebCrypto.
