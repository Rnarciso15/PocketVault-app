# Spike técnico Manifest V3 — PocketVault

Este harness isolado testa a viabilidade da composição browser em Chrome e Edge. **Não é a
extensão de produto**: usa apenas o header Desktop e a password sintéticos congelados, não tem
API de servidor, permissões de websites, captura de credenciais nem dados de utilizadores.

## Pergunta e probe

Compara Argon2id/WASM real directamente no service worker com Argon2id no Worker real criado por
um offscreen document. Em ambos os caminhos, `PocketVault.BrowserCore.unlockVaultInBrowser` valida
o header, deriva a MK através dos assets WASM da distribuição Web e desembrulha a VEK congelada.
O processo importa a VEK como `CryptoKey` não extraível, testa uma operação AES-GCM sintética e
mostra apenas resultados booleanos e tempos. O caminho offscreen mantém a CryptoKey no offscreen;
nenhuma chave regressa ao popup ou ao service worker.

O `package.mjs` copia a fonte actual do BrowserCore e os dois WASM para um diretório gerado e
ignorado pelo Git. Não existe cópia editável da lógica criptográfica no spike nem nova dependência.

## CSP

A política empacotada começa por:

```text
default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self';
connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'none'
```

`wasm-unsafe-eval` é o único relaxamento de execução: permite ao Chromium compilar/instanciar
WebAssembly empacotado nos contexts da extensão. Não habilita `eval`, `new Function`, handlers
inline nem código remoto. `connect-src 'self'` limita o fetch do WASM ao próprio pacote. O botão
**Probe WebAssembly CSP** chama `WebAssembly.compile` sobre o WASM real, sem password ou chave.
`npm run package:no-wasm-csp` cria uma variante negativa sem essa fonte para confirmar em runtime
se o Chromium bloqueia a compilação e se o KDF falha fechado. A CSP do Web Client não é alterada.

## Empacotar e testar automaticamente

Na pasta `experiments/PocketVault.ExtensionSpike`:

```powershell
npm test
npm run package
npm run test:chrome
npm run test:edge
```

`npm test` valida o Manifest e as restrições estáticas de segurança. `test:chrome` e `test:edge`
lançam os browsers configurados (não headless), isolados num perfil temporário, e comandam uma
página da extensão através do Chrome DevTools Protocol. No Windows, Chrome usa por omissão
`C:\Program Files\Google\Chrome\Application\chrome.exe`; para um Chrome for Testing, indicar o
executável em `POCKETVAULT_CHROME_BINARY`. O runner executa CSP probe,
KDF directo, KDF offscreen/Worker, espera 40 segundos sem DevTools ligado ao service worker para
observar suspend/restart, verifica a sessão offscreen e fecha-a com Lock. O relatório contém versão,
resultados booleanos e durações; não imprime fixture, password, MK, VEK ou plaintext.

Para testar a CSP sem `wasm-unsafe-eval`, empacotar a variante negativa e executá-la nos browsers:

```powershell
npm run package:no-wasm-csp
node run-browser.mjs chrome --without-wasm-unsafe-eval
node run-browser.mjs edge --without-wasm-unsafe-eval
npm run package
```

O runner cria e remove um perfil novo em `%TEMP%` por execução. Se falhar antes de imprimir um
relatório, não contar o browser como validado; guardar apenas erro categórico e recolher a consola
do browser manualmente, sem copiar dados sensíveis.

No ensaio desta milestone, Chrome Stable 154.0.8037.98 ignorou `--load-extension` no modo de
automação. Chrome for Testing oficial 154.0.8037.98 carregou e executou o pacote no mesmo runner;
esse resultado prova runtime do build Chrome for Testing, não a instalação manual em Chrome Stable.
Para reproduzir no Chrome for Testing já extraído:

```powershell
$env:POCKETVAULT_CHROME_BINARY = 'C:\caminho\chrome-win64\chrome.exe'
npm run test:chrome
```

## Validação manual alternativa

Se o runner CDP não funcionar numa máquina:

1. Executar `npm run package` e abrir `chrome://extensions` (Chrome) ou `edge://extensions` (Edge).
2. Activar **Developer mode**, carregar **Load unpacked** e escolher `dist`.
3. Abrir o popup da extensão e executar os quatro botões: CSP probe, KDF directo, offscreen +
   Worker, e lifecycle status. O resultado esperado com CSP normal é `PASS`, `wasmCompilationAllowed`
   verdadeiro, VEK igual ao vetor (exposto apenas como booleano), CryptoKey não extraível e utilizável.
4. Fechar popup e DevTools. Esperar pelo menos 40 segundos; abrir popup de novo e verificar se o
   identificador do service worker mudou e se o offscreen conserva uma CryptoKey utilizável.
5. Executar **Lock and close offscreen** e confirmar `offscreenClosed: true`.
6. Repetir com `dist-no-wasm-csp` carregado. Espera-se que o fetch local passe e a compilação/KDF
   WASM falhe por CSP, sem relaxar a política.
7. Repetir cada passo separadamente no outro browser e anotar versão exacta, tempos e erros
   categóricos. Nunca usar uma password ou vault real.

Resultado deste checkpoint: Edge 154.0.4258.62 passou nos dois caminhos de KDF e no ensaio
negativo sem `wasm-unsafe-eval`. Chrome for Testing 154.0.8037.98 passou nos mesmos ensaios. A
instalação manual em Chrome Stable permanece por confirmar; ver `docs/current-status.md`.

## Limites

O harness não prova UI de produto, APIs de autenticação, persistência segura de token, autofill,
permissões por website, comportamento de tabs/frames, publicação da extensão, nem segurança contra
compromisso do browser/OS. Não é evidência de CSP runtime até o ensaio ser efectivamente executado
em cada browser e a saída registada em `docs/current-status.md`.
