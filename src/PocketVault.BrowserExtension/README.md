# PocketVault Browser Extension — validação manual

> **Direção local/Cloud confirmada, 2026-10-22:** [decisões de produto](../../docs/commercial-and-extension-decisions-2026-10-22.md) aprovam futura ligação local ao Desktop para Free/Lifetime sem Internet e mantêm modo Cloud reservado a Pro ativo. A implementação abaixo continua cliente da API alojada, sem ponte Desktop nem autofill. Bloqueio por expiração Pro refere-se ao modo Cloud; modo local terá sessão/revogação Desktop próprias. Transporte/IPC e instalação precisam de desenho/revisão; nenhuma exceção à regra Registry foi aprovada.

O popup usa a folha local `src/popup/popup.css`, o ícone oficial `PocketVault-48.png` e acompanha o tema do sistema; o CSS é incluído no build MV3 sem relaxar a CSP. O smoke Playwright de 2026-10-16 confirmou apresentação clara/escura, estados e navegação por teclado em Chromium isolado. Esse ensaio abriu a página da extensão diretamente; não valida a janela da toolbar nem os fluxos autenticados abaixo.

Este procedimento documenta a validação de `dist/` pela interface do browser. A decisão aprovada
gera o Manifest no build com `connect-src 'self' <origin-HTTPS-exato>` e uma host permission
opcional limitada ao mesmo host e porta. **A validação autenticada/de deployment continua pendente**:
não existe ainda Server de teste configurado com ExtensionId, redirect e CORS, nem conta/cofre
sintéticos para a sessão manual.
Com autorização do proprietário, tentou-se criar um perfil Chrome isolado, mas a ferramenta recusou
a opção de janela visível e só expôs o perfil pessoal; a extensão não foi instalada nesse perfil. A
política também recusou navegar para `chrome://extensions`; não houve contorno, pedido de permissão ou
autenticação. Em 2026-10-16, Playwright 1.64.1 carregou `dist/` no Chromium bundled 156.0.8078.4
num perfil temporário e no Edge Stable 155.0.4283.45. Em ambos, Manifest V3 e service worker
carregaram, `popup/index.html` abriu diretamente, a árvore ARIA apresentou os estados, Tab chegou a
“Iniciar sessão” e Shift+Tab regressou ao corpo; não foram concedidas origins nem observados erros de
página ou violações CSP. No Chrome Stable 156.0.8078.35 isolado, o worker não apareceu em 15 s e o
perfil temporário não registou a extensão. A documentação do Playwright confirma que Chrome e Edge
removeram as flags de linha de comandos para side-load; o binário Chromium bundled foi usado conforme
recomendado. Não houve acesso a `chrome://extensions`, login, pedido de host permission ou interação
com perfil pessoal. Isto não exercita a toolbar, login/TOTP ou fetch autorizado; M3 continua pendente.

**Reteste da build atual — 2026-10-16:** Playwright 1.64.1 carregou a build sintética atual
(`https://vault.example.test`, client ID sintético) no Chromium for Testing 156.0.8078.4, com perfil
temporário novo. O worker MV3 arrancou; `popup/index.html` mostrou “Sem sessão”; Tab focou “Iniciar
sessão” e Shift+Tab regressou ao `body`; `chrome.permissions.getAll()` devolveu zero origins; não
houve erros de consola nem violações CSP. O Manifest carregado manteve `connect-src` no origin
sintético, uma única host permission opcional exata e nenhuma host permission concedida. Contexto
fechado; perfil temporário sem credenciais. Este reteste não usou Chrome Stable/Edge, toolbar,
autenticação, TOTP ou servidor real.

## Idiomas e auditoria visual (2026-11-17)

A extensão tem português de Portugal (por omissão) e inglês britânico, escolhidos pelo idioma do browser com o i18n nativo (`_locales/pt_PT`, `_locales/en`, `default_locale`, `__MSG_*__` no Manifest, `chrome.i18n.getMessage` e `data-i18n*` no HTML). Não envia dados, não pede permissões e não altera a CSP. Detalhes, testes, auditoria do design system e validação em browser real: `docs/ux/extensao-i18n-e-auditoria-2026-11-17.md`. Para validar o inglês no harness: `node tests/browser-e2e.mjs --browser=chrome --ui-lang=en-GB` (opcionalmente `--evidence-dir=<pasta>`); sem `--ui-lang` o browser descartável usa pt-PT. O popup da toolbar abre estreito sob automação, por isso os prints do popup usam a mesma página num separador de 380x600 px.

## Build vinculado a um deployment

O build exige configuração pública específica do Server. Não edites `manifest.json`,
`src/auth/server-origin.js` nem `src/auth/deployment-config.js` para configurar um deployment; o
build gera `dist/manifest.json` e substitui os valores vazios de `dist/auth/deployment-config.js`.
No PowerShell:

```powershell
$env:POCKETVAULT_SERVER_ORIGIN = "https://<origin-de-teste>"
$env:POCKETVAULT_PUBLIC_CLIENT_ID = "<client-id-publico-de-teste>"
npm run build
```

O build falha se faltar qualquer valor ou se o origin for HTTP, wildcard, tiver userinfo, caminho,
query ou fragmento, ou não for um origin HTTPS canónico. A configuração é validada antes de alterar
`dist`: uma configuração inválida deixa a saída anterior intacta. Depois de uma configuração aceite,
o build remove `dist` antes de gerar o pacote, para não deixar um pacote antigo que pareça corresponder
à configuração pedida. O Manifest emitido
tem `connect-src 'self' <origin>` e, em `optional_host_permissions`, o mesmo host e porta do servidor
(para HTTPS sem porta explícita, a permissão inclui `:443` para não conceder todas as portas). Os padrões
do pedido «Guardar password?» (ADR-0088) só entram com `POCKETVAULT_SAVE_PROMPT`: `off` (omissão,
dormente) não declara `web_accessible_resources` nem hosts largos; `on` acrescenta `https://*/*` e a
barra como recurso acessível (recusado enquanto o worker tiver `upload: null`); `test` acrescenta o
loopback e serve só o ensaio em browser. Qualquer outro valor falha o build.
`script-src 'self' 'wasm-unsafe-eval'` e as restantes diretivas restritivas são preservadas. Não há
`unsafe-eval`, código remoto, `host_permissions` obrigatórias nem permissões para outro origin. Alterar
o origin exige um novo build; configuração de runtime não pode alargar CSP nem host permissions.

### Revisão da sintaxe e âmbito

O formato Chromium de match pattern inclui `<scheme>://<host>:<port>/<path>`; a porta é opcional e,
quando omitida, o padrão corresponde a todas as portas. Por isso o gerador escreve uma porta explícita
no padrão opcional (`:443` para HTTPS sem porta explícita, ou a porta configurada). A documentação
Chromium descreve este formato e a API `permissions.request` como concessão runtime de origins
declarados no Manifest. A CSP MV3 é um objeto `content_security_policy.extension_pages`; a política
gerada mantém `default-src 'self'`, `script-src 'self' 'wasm-unsafe-eval'`, `worker-src 'self'`,
`object-src 'none'`, `base-uri 'none'` e `form-action 'none'`, acrescentando apenas
`connect-src 'self' <origin-configurado>`. Não há `*` na origem nem no padrão de host gerado.

Referências oficiais: [match patterns MV3](https://developer.chrome.com/docs/extensions/develop/concepts/match-patterns),
[host permissions](https://developer.chrome.com/docs/extensions/develop/concepts/declare-permissions),
[CSP do Manifest](https://developer.chrome.com/docs/extensions/reference/manifest/content-security-policy)
e [pedidos cross-origin](https://developer.chrome.com/docs/extensions/develop/concepts/network-requests).
Microsoft Edge declara compatibilidade de API/Manifest Chromium, mas isso não substitui o ensaio real
em Edge Stable. A sintaxe `:443` está documentada como porta explícita; o matching efetivo da porta
default e o prompt apresentado devem ser confirmados no teste manual Chrome/Edge.

## Pré-requisitos de deployment de teste

Usar um Server isolado de teste com HTTPS e uma conta/vault exclusivamente sintéticos. Não usar a
conta, o vault, password ou dados reais do G4. Não ligar `Vault:WritesEnabled` em Production: a
comporta de backup completo e restauro de ADR-0036 permanece obrigatória e inalterada. Este fluxo da
extensão só precisa de `vault.read`.

Configurar `PocketVault:ExtensionAuth` no Server de teste. Os nomes e limites correspondem a
`ExtensionAuthOptions` em `PocketVault.Web.Application/Auth/ExtensionAuthContracts.cs`:

| Opção | Valor/requisito |
|---|---|
| `ClientId` | ID público não vazio, até 128 caracteres; tem de coincidir com `PUBLIC_CLIENT_ID` no pacote da extensão. |
| `ExtensionId` | ID Chromium exacto de 32 caracteres no intervalo `a`–`p`, correspondente à extensão instalada. |
| `RedirectUris` | Um URI exacto `https://{ExtensionId}.chromiumapp.org/`. |
| `Scopes` | Exactamente `vault.read`. |
| `CorsOrigins` | Origin exacto `chrome-extension://{ExtensionId}`; até 8 origins. |
| `CodeLifetime` | 30 segundos a 10 minutos; omissão = 5 minutos. |
| `AccessTokenLifetime` | 1 a 30 minutos; omissão = 30 minutos. |
| `TransactionLifetime` | 1 a 15 minutos; omissão = 10 minutos. |

A ordem é importante, porque o ID é atribuído/apresentado pelo browser quando a extensão unpacked
é carregada. Para cada browser, definir as variáveis de build acima e construir primeiro o pacote;
carregá-lo para descobrir o ID; depois configurar o Server com esse ID. A configuração está ligada
ao origin e `client_id` incluídos no build; não existe configuração de runtime capaz de alargar as
permissões. O origin tem de ser HTTPS exacto, sem caminho, query, fragmento, userinfo ou barra final.
Não existe origin/client ID de deployment nesta revisão; os placeholders não são configuração
executável. Os valores são públicos e específicos do ensaio; não introduzir segredos no repositório.
`ExtensionId` é singular e determina redirect e CORS. Executar Chrome e Edge separadamente e
comparar os IDs apresentados: se forem iguais, pode usar-se a mesma configuração; se forem
diferentes, configurar um ambiente/deployment de teste independente para cada ID (o Server não
aceita IDs diferentes na mesma configuração validada). Depois de configurar `ExtensionId`, redirect
e CORS no Server, recarregar o mesmo pacote. Se for necessário alterar origin ou `client_id`, definir
novamente as variáveis e reconstruir. Confirmar que o ID não mudou após o rebuild. Confirmar no Server
que só o cliente público e scope acima são aceites. Não inventar nem fixar IDs/chaves; não ativar
rotas de escrita para este ensaio.

## Instalação manual pela UI

Executar separadamente em Chrome Stable e Microsoft Edge Stable. Cada etapa/resultados fica
pendente até ser preenchida por quem executa o ensaio.

1. Definir as variáveis de build para o Server HTTPS de teste e correr `npm run build`; abrir
   manualmente a página de extensões: `chrome://extensions` ou `edge://extensions`.
2. Activar **Modo de programador**, escolher **Carregar sem compactação** e seleccionar
   `src/PocketVault.BrowserExtension/dist`. Anotar o ID apresentado pelo próprio browser, sem o
   inventar. Repetir em cada browser.
3. Configurar `ExtensionId`, `RedirectUris` e `CorsOrigins` no Server de teste para o ID descoberto.
   Se Chrome e Edge mostrarem IDs diferentes, usar deployments/ambientes de teste separados, pois a
   opção `ExtensionId` é singular e valida um redirect/origin derivado desse único ID.
4. Confirmar que não há erro de Manifest, que não há host permission concedida na instalação e que
   os detalhes mostram `storage`, `identity`, `offscreen` e uma host permission opcional limitada
   ao origin e porta configurados, sem `content_scripts`, `activeTab` ou `scripting`. Confirmar a CSP
   gerada: `connect-src` contém apenas `'self'` e o origin HTTPS configurado; `script-src` mantém
   `wasm-unsafe-eval`, sem `unsafe-eval`, código remoto ou `unsafe-inline`.
5. Pedir a permissão de host num gesto explícito do utilizador e confirmar que o prompt corresponde
   apenas ao Server configurado. Prosseguir para auth/fetch apenas contra o Server HTTPS sintético
   dessa configuração. Não abrir DevTools em contexto que possa imprimir mensagens contendo dados
   de conta ou sessão.

## Fluxo positivo, negativo e ciclo de vida

Antes de cada caso autorizado, registar browser/versão, data, build, origin de teste
e resultado sem copiar tokens, códigos OAuth, TOTP, passwords, cabeçalhos cifrados ou dados do vault
para o registo.

Este fluxo já não está bloqueado por uma decisão CSP: o Manifest é gerado com o origin HTTPS
configurado. A compatibilidade efetiva entre CSP, permissão runtime e pedidos HTTPS precisa de ser
demonstrada nos browsers; testes do Manifest não substituem essa validação.

### Preparação do ensaio end-to-end

1. Disponibilizar um PocketVault Server **isolado de teste**, com certificado HTTPS válido, origin
   fixo e acessível pelo browser. Não usar o G4 de produção nem dados de produção.
2. Criar uma conta de teste com TOTP ativado e um vault de teste contendo apenas credenciais
   sintéticas. Guardar a Master Password/TOTP fora do repositório e nunca incluí-los nas evidências.
3. Preparar o `ClientId` público e configurar o scope único `vault.read`. Não é necessário nem
   permitido introduzir client secret, Master Password ou chave do vault no Server.
4. Usar a configuração normal de Server (token 30 min) para os testes de idle-lock. Preparar um
   deployment de teste separado com `AccessTokenLifetime` de 1 min para expiração; assim a expiração
   do Bearer não mascara o timeout de cinco minutos da sessão cripto.
5. Para cada browser, carregar o pacote unpacked, anotar o ID produzido pelo próprio browser e
   configurar o `ExtensionId`, `RedirectUris` e `CorsOrigins` do Server de teste com esse ID. Como
   `ExtensionId` é singular, se os browsers produzirem IDs diferentes usar instâncias de teste
   separadas ou executar um browser de cada vez reconfigurando o deployment. Reconstruir apenas se
   mudar o origin HTTPS ou `client_id`; voltar a carregar o pacote e confirmar que o ID se manteve.
6. Para provar negação por destino, disponibilizar também um segundo endpoint HTTPS controlado pela
   equipa de teste, em host ou porta diferente, sem cookies nem credenciais. Não usar domínios de
   terceiros. Se esse endpoint não existir, deixar o teste negativo pendente.

Antes de carregar o pacote, guardar a saída de `dist/manifest.json` como evidência sanitizada e
confirmar manualmente:

- `optional_host_permissions` começa pela entrada de host **e porta** configurados, com `/*`, seguida
  dos três padrões do pedido «Guardar password?» (ADR-0088); sem `host_permissions` obrigatório nem
  `content_scripts` estáticos (o content script é registado em runtime só após a permissão);
- `web_accessible_resources` contém só `save-prompt/bar.html` (barra em iframe da extensão);
- `connect-src` contém exatamente `'self'` e o origin configurado (host/porta), sem segundo destino;
- `script-src` contém `'self' 'wasm-unsafe-eval'`, mas não `unsafe-eval`, `unsafe-inline` ou URL;
- configuração de runtime não oferece campo para escolher/alargar origins.

Em HTTPS por porta 443, o padrão gerado contém explicitamente `:443`. Na UI do browser a permissão
pode ser apresentada como hostname sem a porta; não inferir matching pela frase do prompt. Confirmar
o origin/permissão pela página de detalhes da extensão e registar o resultado. Não editar o Manifest
gerado para fazer um ensaio passar.

### Casos end-to-end e resultados esperados

Executar cada caso desde um perfil de teste limpo, separadamente em Chrome Stable e Edge Stable.
Registar PASSOU apenas depois de observar o resultado nesse browser. Um teste automatizado, uma
inspecção estática ou um resultado no outro browser não aprova o caso.

| ID | Ação manual | Resultado esperado | Evidência permitida |
|---|---|---|---|
| E2E-01 Instalação | Carregar `dist` sem compactação e abrir os detalhes da extensão. | MV3 carrega sem erro; não há host grant inicial; permissões declaradas são apenas as esperadas. | Browser/versão, ID, screenshot dos detalhes sem dados de conta. |
| E2E-02 Origin/porta | Comparar Manifest gerado com origin do Server; para HTTPS default, verificar `:443`. | Uma única host permission opcional para host+porta e `connect-src` sem outros destinos. | Cópia sanitizada do Manifest e screenshot/nota da UI. |
| E2E-03 Pedido de host | No popup, clicar «Iniciar sessão» (gesto explícito) e aceitar o pedido. | Prompt restringe-se ao Server configurado; após aceitar, a extensão consegue contactar esse origin. Cancelar numa segunda tentativa mantém estado sem sessão. | Resultado do prompt; estado autenticado ou cancelado; sem copiar URL OAuth. |
| E2E-04 OAuth/PKCE positivo | No Server de teste, autenticar com conta e TOTP sintéticos; aprovar `vault.read` no primeiro consentimento. | Browser regressa ao popup e mostra `AUTHENTICATED`; Server apresenta a autorização ativa para o cliente/scope. Code/state são de uso interno e não devem ser copiados. | Browser/versão, estado final, grant/scope visível no Server sem identificadores sensíveis. |
| E2E-05 Cancelamento/consentimento | Cancelar o fluxo do browser; repetir e rejeitar o consentimento no Server. | Não existe sessão autenticada na extensão; não há vault listado nem token persistido. | Estado `SIGNED_OUT` e ausência de grant novo. |
| E2E-06 Fetch autorizado | Após autorização, listar vaults e selecionar o vault sintético; preparar o unlock. | Requests da extensão ao origin autorizado terminam com resposta válida; IDs/header não aparecem no popup/logs. | Resultado da UI e logs do Server com método/rota/status apenas; logs sem Bearer, header ou body. |
| E2E-07 Destino não autorizado | No DevTools aberto manualmente para o service worker, consultar `chrome.permissions.getAll()` e tentar o probe abaixo contra o segundo endpoint controlado. Não alterar o Manifest nem enviar token. | O segundo origin não aparece nas permissões; pedido é bloqueado. Registar se a mensagem identifica CSP, host permission ou ambas; não atribuir a causa a uma só camada se ambas bloquearem. | Apenas lista de origins concedidos e resultado/código de bloqueio; sem HAR/body/headers. Sem endpoint controlado, PENDENTE. |
| E2E-08 Unlock duas fases | Selecionar vault; confirmar que o campo de Master Password só surge após preparar. Usar password sintética correta, depois incorreta. | Correta resulta em `UNLOCKED`; incorreta em erro genérico e `LOCKED`. A preparação tem prazo de 60 s; após expirar, password não desbloqueia operação antiga. | Estados e tempos aproximados; sem password, header ou payload de consola. |
| E2E-09 Lock | Com vault desbloqueado, usar «Bloquear»; depois repetir com «Terminar sessão». | Em ambos fica `LOCKED`; logout também fica `SIGNED_OUT`, limpa token local e fecha sessão offscreen. | Estados finais; sem registar dados do cofre. |
| E2E-10 Idle timeout | Num deployment com token válido por pelo menos 10 min, desbloquear e deixar sem atividade por mais de 5 min. | Sessão cripto passa a `LOCKED`; resposta atrasada não a desbloqueia. Timeout independente da expiração do token. | Hora aproximada de unlock/lock e estado final. |
| E2E-11 Revogação | Revogar a autorização no Server com TOTP/CSRF; na extensão iniciar uma operação API. | Próximo pedido protegido falha; token é removido e popup passa a `SIGNED_OUT`; sem refresh automático. | Grant revogado e estado final da extensão; sem token/código. |
| E2E-12 Expiração de token | Num deployment separado com lifetime de 1 min, autenticar, esperar expirar e listar vaults. | Pedido falha genericamente, token é limpo e extensão passa a `SIGNED_OUT`; nova autenticação necessária. Não confundir com idle lock. | Configuração do deployment, intervalo aproximado e estado final. |
| E2E-13 Falha de rede | Com vault bloqueado, parar o Server de teste ou bloquear apenas o origin de teste; tentar login/listar/preparar. Restaurar e repetir por ação explícita. | Erro genérico sem retry, fila ou cache; ao restaurar, nova ação funciona. Falha não desbloqueia vault. | Janela da falha e estados; logs genéricos sem credenciais. |
| E2E-14 PKCE negativo | Não editar URL/callback nem manipular code/state na barra de endereço. Cobrir state incorreto, redirect URI diferente, code expirado/replay com testes de integração do Server. | Testes automatizados OAuth rejeitam os casos sem emitir token. Browser cobre caminho positivo/cancelamento; negativos só serão E2E com harness aprovado. | Resultado dos testes automatizados identificados; nunca recolher code, state ou token. |

O E2E-07 verifica o bloqueio combinado da política de rede e da ausência de host permission. Para
isolar empiricamente cada mecanismo seria necessário um harness de teste dedicado; não enfraquecer
nem alterar o pacote de produção para o fazer. A inspeção do Manifest prova a configuração gerada,
não a efetividade runtime.

No DevTools do service worker, executar apenas estes probes não autenticados, substituindo o segundo
origin por um endpoint de teste controlado:

```js
chrome.permissions.getAll().then(({ origins }) => console.log(origins));
fetch("https://<segundo-origin-de-teste>/health", { credentials: "omit" })
  .then(() => "UNEXPECTED_ALLOWED")
  .catch(() => "BLOCKED");
```

O segundo pedido não deve conter `Authorization`, cookies ou qualquer dado. `BLOCKED` demonstra que
o acesso não ocorreu, mas não prova sozinho qual camada (CSP ou host permission) o recusou. A lista
de origins deve conter apenas o host/porta autorizados para o Server de teste.

1. **Consentimento:** clicar em Iniciar sessão. Confirmar o pedido
   de permissão runtime apenas para
   `https://<host-de-teste>:<porta-exacta>/*` (a porta 443 é explícita quando omitida no origin).
   Na página do Server, autenticar com TOTP sintético e autorizar
   explicitamente `vault.read`. Confirmar regressão ao popup e estado `AUTHENTICATED`. Repetir
   cancelando o consentimento e confirmando erro genérico/sem sessão autorizada.
2. **Leitura autorizada:** listar vaults sintéticos e seleccionar o esperado. Preparar unlock; a
   Master Password só deve aparecer depois do ack `VAULT_PREPARED`. Confirmar que listagem e obtenção
   do header usam Bearer e que nenhum token/header surge no popup ou logs.
3. **Fetch negativo:** tentar o fetch de
   um origin HTTPS distinto que não tenha sido concedido, por meio de probe/teste aprovado e sem
   alterar permissões. Registar se o browser/CSP o bloqueia. Um fetch a origin não concedido e uma
   resposta 401/403 do Server são casos distintos; não inferir a negação da CSP a partir de um deles.
   Host permission não deve ser presumida como override da CSP.
4. **Unlock:** usar apenas password sintética. Confirmar preparação em duas fases, estado
   `UNLOCKING` e resultado `UNLOCKED`; testar password sintética incorrecta e confirmar erro
   genérico/estado `LOCKED`. Cancelar antes da password e durante KDF; confirmar que nenhum resultado
   atrasado desbloqueia a sessão.
5. **Expiração de preparação:** após `VAULT_PREPARED`, aguardar mais de 60 segundos e tentar
   continuar; deve falhar fechado, sem aceitar a password para a preparação antiga.
6. **Idle lock:** deixar o cofre desbloqueado sem operações por pelo menos cinco minutos; confirmar
   `LOCKED`, fecho do documento offscreen e ausência de recuperação da chave por storage.
7. **Lock/logout:** bloquear manualmente e confirmar fecho offscreen; voltar a autenticar e
   desbloquear, terminar sessão e confirmar limpeza local, lock e fecho do offscreen. Revogar o grant
   na página de aplicações autorizadas do Server, com TOTP/CSRF conforme exigido, e confirmar que
   pedidos Bearer posteriores falham e exigem novo consentimento/autenticação.
8. **Indisponibilidade:** com o cofre bloqueado, terminar/reiniciar o contexto offscreen através da
   gestão normal da extensão; consultar estado. A indisponibilidade deve equivaler a `LOCKED`, sem
   reconstruir sessão persistida.
9. **Consola:** inspeccionar consola/erros de extensão sem expandir nem copiar bodies, URLs OAuth
   com code/state, tokens ou conteúdo sensível. Confirmar ausência de Master Password, TOTP, token,
   header, MK/VEK, plaintext e conteúdo de exceções em mensagens/logs. Registar apenas presença ou
   ausência e código genérico.
10. **Expiração de token:** no Server de teste, configurar `AccessTokenLifetime` para o mínimo
    permitido de um minuto. Aguardar a expiração e iniciar uma operação API; confirmar resposta
    genérica, limpeza do Bearer, estado `SIGNED_OUT` e que é necessário autenticar novamente. Não
    existe refresh token.
11. **Falha de rede:** com o Server indisponível, tentar login e, numa sessão autorizada sintética,
    listar vaults/preparar o header. Confirmar erro genérico, sem repetição automática, fila ou cache.
    Restaurar o Server e confirmar que só uma nova operação explícita volta a fazer pedido.

### Segurança do protocolo local

Os testes existentes em [`tests/protocol.test.mjs`](tests/protocol.test.mjs) cobrem mensagens
malformadas, tipo/versão errados, campos adicionais, tamanho excessivo, sender/tab/URL errados,
replay e geração obsoleta; [`tests/offscreen-lifecycle.test.mjs`](tests/offscreen-lifecycle.test.mjs)
cobre lifecycle e indisponibilidade/recriação do offscreen. A rejeição deve ocorrer antes de
efeitos de API/crypto e produzir resultado genérico. A validação manual acima não substitui esses
testes; esta revisão documental não os executou novamente.

A `CryptoKey` não extraível reduz a exposição da chave, mas **não protege contra código malicioso
executado no próprio documento offscreen**. Esse contexto continua dentro da fronteira de confiança.
Só operações criptográficas allowlist são expostas; não existe decrypt/execute genérico, operação
arbitrária, URL ou código fornecido por mensagem. O offscreen fecha em lock, timeout e logout; se
estiver indisponível, a sessão é considerada `LOCKED`.

## Pedido «Guardar password?» (dormente)

Barra isolada (iframe da extensão) que pergunta se a password usada ao submeter um formulário HTTPS deve ser guardada no cofre. Ativação explícita em Definições → «Guardar passwords», com permissão opcional de host pedida no gesto do utilizador. **Hoje está indisponível**: o servidor só concede `vault.read` à extensão e não existe porta de envio, pelo que a opção fica desativada. Permissões e decisão em [ADR-0088](../../docs/decisions/ADR-0088-permissao-opcional-para-pedido-de-guardar.md); desenho, ameaças e ponto de retoma em [extension-save-password-prompt-2026-11-11.md](../../docs/extension-save-password-prompt-2026-11-11.md). Ensaios: `npm test` e `npm run test:browser:save-prompt` (Chrome/Edge reais, página local sintética).
## Registo dos resultados

Manter um registo separado por browser com as linhas abaixo. Itens ainda não executados são
**PENDENTE** até existir evidência desse browser.

| Verificação | Automatizada | Chrome Stable | Edge Stable | Evidência não sensível / observação |
|---|---|---|---|---|
| Geração CSP/origin/host permission | PASSOU | PENDENTE | PENDENTE | Testes com origins sintéticos |
| Instalação manual de `dist/` e ID | — | PENDENTE | PENDENTE | |
| Manifest, permissões e CSP carregados | PASSOU* | PENDENTE | PASSOU* | *Playwright Chromium 156.0.8078.4 e Edge Stable 155.0.4283.45, perfil temporário; Chrome Stable 156 não aceitou side-load via flags Playwright e não foi aberto `chrome://extensions` |
| Navegação Tab/Shift+Tab no popup signed-out | PASSOU* | PENDENTE | PASSOU* | *Playwright em popup aberto diretamente; Chromium bundled 156 e Edge Stable 155; não testa fluxo autenticado |
| Login, TOTP, consentimento/cancelamento | — | PENDENTE | PENDENTE | Requer Server de teste e instalação manual |
| Fetch autorizado e rejeição sem permissão | — | PENDENTE | PENDENTE | Requer Server de teste e instalação manual |
| CSP/fetch HTTPS real | — | PENDENTE | PENDENTE | Requer Server de teste e instalação manual |
| Revogação de grant e 401 posterior | PASSOU* | PENDENTE | PENDENTE | *Suite Web automatizada; browser real pendente |
| Expiração access token e limpeza | PASSOU* | PENDENTE | PENDENTE | *Suite automatizada; browser real pendente |
| Falha de rede sem retry/fila | PASSOU* | PENDENTE | PENDENTE | *Testes automatizados; browser real pendente |
| Preparação → password → unlock/falha/cancelamento | PASSOU* | PENDENTE | PENDENTE | *Cobertura de protocolo/lifecycle sintética |
| Preparação expirada aos 60 s | PASSOU* | PENDENTE | PENDENTE | *Cobertura de protocolo/lifecycle sintética |
| Lock idle de 5 min, logout e fecho offscreen | PASSOU* | PENDENTE | PENDENTE | *Cobertura de protocolo/lifecycle sintética |
| Consola sem material secreto | PASSOU* | PENDENTE | PENDENTE | *Verificações automatizadas; inspeção real pendente |

M3 só pode ser declarada concluída depois de evidência manual em Chrome Stable e Edge Stable dos
fluxos de autenticação, fetch/host permissions/CSP e unlock. Até lá, instalação, auth/fetch/CSP em
runtime e fluxo end-to-end ficam por validar. Não há autofill, content scripts, escrita, autosave,
passkeys ou cache offline nesta milestone.
