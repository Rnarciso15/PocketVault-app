> **Emenda de produto, 2026-10-10:** [ADR-0046](../decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md) prevalece em alojamento e direção: Desktop local cifrado + Web sincronizada; Cloudflare/MonsterASP por escolher; G4/VPN não são requisitos. Preservam-se as invariantes técnicas e gates de segurança. Descrições anteriores de cloud-first ou host obrigatório são históricas.

# ADR-0037 — Clientes de primeira classe do PocketVault Server

**Estado:** aceite para a direção de produto e arquitetura; Browser Extension M3 em curso, Tasks 1–6 implementadas · **Data:** 2026-10-07
**Relacionadas:** ADR-0025, ADR-0027, ADR-0028, ADR-0029, ADR-0030, ADR-0031, ADR-0033, ADR-0035, ADR-0036
**Substitui parcialmente:** a classificação do Desktop como legado na decisão 1 do ADR-0036 e as decisões do ADR-0031 que assumem que o Desktop é um cofre local autónomo que sincroniza depois.
**Mantém:** o Server como fonte da verdade, a fronteira zero-knowledge, os contratos de armazenamento cifrado e os gates operacionais do ADR-0036.

## Contexto

O PocketVault começou como aplicação Windows com um cofre SQLite local e modo portátil. A direção
posterior (ADR-0036) tornou o armazém cifrado do Server a fonte da verdade e iniciou a escrita Web
contra essa store. A classificação do Desktop como legado foi tomada nesse contexto, mas não
corresponde à direção de produto agora aprovada.

O produto é **cloud-first e zero-knowledge**, usando inicialmente o Server self-hosted no G4. O
Server/API é a autoridade sobre o estado persistido; os clientes Web, Windows/Desktop e Browser
Extension são clientes oficiais de primeira classe. A possibilidade de uma oferta PocketVault Cloud
e de instalações PocketVault Self-Hosted fica aberta, mas não autoriza agora uma plataforma SaaS,
multi-tenancy adicional ou uma abstração genérica de providers.

## Decisão

   tombstones, idempotência e conteúdo cifrado dos documentos — é a fonte da verdade. A escrita em
   produção continua sujeita ao gate de backup completo do ADR-0036. CAS, idempotência, limites e
   tombstones continuam a ser aplicados conforme os ADRs 0029, 0030 e 0036.
2. **Clientes oficiais.** Web Client, Windows Client e Browser Extension são clientes do mesmo
   Server/API e do mesmo modelo de cofre. O Windows Client não é legado. Esta classificação não
   afirma que a integração Windows/Server já esteja implementada; o Desktop actual ainda contém o
   cliente SQLite autónomo da fase anterior.
3. **Browser Extension P0.** A extensão comunica directamente com o Server/API. Não depende de o
   Windows Client estar instalado, aberto ou desbloqueado. Autentica o cliente, obtém envelopes e
   metadata necessários e executa localmente o KDF, o unwrap da VEK e a desencriptação após o
   utilizador desbloquear o cofre. O preenchimento envia plaintext apenas para o site escolhido pelo
   utilizador, nunca para o Server.
4. **Zero-knowledge comum.** Nenhum cliente envia ao Server a Master Password, MK, VEK em claro,
   plaintext do cofre ou uma chave capaz de o desencriptar. O Server autoriza pedidos, valida limites,
   IDs, revisão e forma estrutural, e guarda/entrega envelopes opacos. A autenticação da conta
   autoriza acesso à API; o unlock do cofre deriva e usa as chaves no cliente. Uma não substitui a
   outra.
5. **Fronteira de confiança e código cliente.** A store/API comprometida não possui material para
   decifrar envelopes. Isto não protege um cliente comprometido. Em particular, o Web Client é
   actualmente entregue pelo mesmo deployment: um atacante que controle o G4 e possa substituir o
   JavaScript servido pode tentar capturar segredos na próxima sessão. A fronteira actual do ADR-0025
   já reconhece esse risco. CSP pode restringir origens de scripts e reduzir algumas vias de
   injeção, mas não autentica os bytes do cliente quando o mesmo deployment comprometido os pode
   substituir. Não se escolhe mitigação nesta ADR; o risco exige threat model e decisão arquitetural
   próprios antes de adotar qualquer solução.
6. **Autonomia entre clientes.** A extensão é cliente independente e fala com a API. O Windows
   Client também será cliente directo do Server. A extensão não usa o Desktop como broker. Não se
   adopta Native Messaging nem uma API local HTTP para o P0.
7. **G4 e self-hosting.** O G4 é o deployment inicial, self-hosted e de uso privado. Clientes não
   ficam presos a um hostname ou serviço exclusivo da PocketVault. Uma futura oferta oficial
   PocketVault Cloud ou uma experiência Self-Hosted requer decisões próprias de deployment,
   configuração, actualização, autenticação, backup e suporte; não se implementa SaaS nem
   multi-provider nesta ADR.
8. **Portable Mode.** É uma capability futura do Windows Client, não a identidade do produto nem
   uma premissa de que a fonte da verdade vive junto do executável. Creator e distribuição portátil
   existentes mantêm o seu âmbito actual.
9. **Offline e réplica local.** A extensão P0 requer ligação ao Server. Cache cifrada/local replica,
   uso offline, escrita offline, sincronização posterior, conflitos, revogação de cópias, recuperação
   e localização do cache ficam adiados para P2 e exigem ADR/threat model próprios. Esta ADR não
   escolhe protocolo, política de conflitos, localização persistente ou mecanismo de resolução.
10. **Sem mudança criptográfica.** Esta decisão não muda PVLT, PVHC, AAD, KDF, envelopes, chaves,
    nem os vetores de interoperabilidade. Qualquer mudança futura continua sujeita aos requisitos
    de ADR, migração versionada, backup cifrado pré-migração e testes de compatibilidade.
11. **Decisões aprovadas para o Browser Extension P0.** A extensão usa um Offscreen Cryptographic
    Session Context como dono da sessão de chaves e um Web Worker empacotado para Argon2id; `WORKERS`
    só é um reason válido enquanto o worker for realmente usado. Esta escolha depende de um spike
    sintético bem-sucedido em Chrome e Edge antes de funcionalidades que dependam do offscreen. A
    autenticação de conta usa Authorization Code + PKCE e access token opaco, aleatório, hashed no
    Server, revogável e com duração inicial configurada centralmente de 30 minutos, sem refresh nem
    silent refresh no P0. O token fica apenas em `chrome.storage.session` com `TRUSTED_CONTEXTS`;
    expiração/401 causa lock e exige nova autenticação e unlock. Websites usam `activeTab` +
    `scripting`, sem content scripts permanentes nem acesso global permanente. O origin matching é
    exacto por scheme, hostname IDNA e port; sem subdomínios implícitos, frames cross-origin ou
    auto-submit. Um timeout de rede não bloqueia imediatamente a sessão em curso, mas não permite
    novas leituras/escritas, fila ou persistência. Mensagens transitórias podem conter valores de
    campos apenas durante a operação autorizada; o service worker não os persiste, regista ou
    mantém após a operação. Ver o desenho técnico P0
    para contratos, fases e gates ainda sujeitos a revisão escrita.

## Implicações de segurança

- Um servidor que só controla a store/API vê os metadados já documentados nos ADRs 0028–0030, e
  pode omitir, repetir ou reverter ciphertext. CAS/StoreVersion não são uma âncora anti-rollback.
- O browser, a extensão, o Windows Client e o respetivo sistema operativo são fronteiras de
  plaintext enquanto o cofre está desbloqueado. Malware, XSS, extensão maliciosa, actualização
  comprometida, site de destino falso ou processo local privilegiado podem observar dados que o
  utilizador decide usar.
- A extensão deve usar origin/domain matching e interacção explícita para preencher; não deve
  enviar campos, passwords, chaves ou conteúdo de formulário em logs, telemetria ou erros. Os
  limites aprovados de permissões, save/update, armazenamento de sessão e auto-lock estão no desenho
  técnico P0; implementação depende da revisão escrita do spec, do spike Chrome/Edge e do plano
  aprovado.
- A autenticação e a revogação de sessões controlam novos pedidos; não recolhem ciphertext já
  descarregado nem apagam plaintext/chaves de clientes desbloqueados. A recuperação e revogação de
  dispositivos mantêm as limitações dos ADRs 0027, 0030 e 0033.
- O gate de backup do ADR-0036 não é alterado. Aprovar a arquitetura não autoriza ligar
  `Vault:WritesEnabled` em Production nem substitui o ensaio de restauro exigido.

## Trilhos de produto aprovados

| Prioridade | Trilho | Estado desta ADR |
|---|---|---|
| P0 | Chrome/Edge, autenticação, unlock cliente, autofill, autosave/update, gerador e origin/domain matching | BrowserCore M1 e spike M2 concluídos; M3 Tasks 1–6 implementadas, validação manual integrada pendente. Autofill e escrita continuam por implementar. |
| P1 | Auditoria de passwords, TOTP por login, Windows Hello e Security Center | Futuro; cada funcionalidade requer desenho e gates próprios |
| P2 | Passkeys, Firefox, tipos adicionais e cache/offline | Futuro; cache/offline exige ADR própria |
| P3 | Mobile, outros SO, PocketVault Cloud e deployment Self-Hosted | Direção futura; sem infraestrutura SaaS/multi-provider agora |
| Capability | Portable Mode do Windows Client | Futuro; não define a fonte da verdade |

Importação CSV do Google Password Manager e da Apple já existe no Desktop. O gerador existe no
Desktop e no Web; a integração no Browser Extension continua por fazer. Esta ADR não descreve
nenhuma dessas funcionalidades como implementada na extensão.

### Execução limitada ao Milestone 1 — 2026-10-07

**Registo histórico (estado em 2026-10-07):** o plano aprovado nesta fase limitava a execução ao BrowserCore e à compatibilidade. Task 1.1
congelou os vetores; Task 1.2 moveu a implementação browser existente para o pacote canónico,
consumido pelo Web, com bytes WASM e listeners DOM fornecidos por adaptadores Web. PVLT/PVHC,
AAD, KDF, nonces, limpeza e contratos de armazenamento permanecem iguais. A revisão independente
e Task 1.3 continuam pendentes; o spike Chrome/Edge e a implementação da extensão não começaram.

### Milestone 3 — autorização Server PKCE/Bearer — 2026-10-08

Task 3 implementa o public client configurado pelo deployment, a página same-origin de autorização
com TOTP e consentimento explícito, Authorization Code + PKCE S256, tokens opacos hashed e a
revogação de grants/sessões. A autorização exige novo TOTP em cada fluxo; consentimento só se
reutiliza para o mesmo cliente e scope exacto enquanto o grant estiver activo. A página de
aplicações autorizadas autentica com TOTP e revoga por transacção antiforgery de uso único. O scope
implementado é apenas `vault.read`, para listar vault IDs Owner e ler o header cifrado vivo. Não há
client secret, refresh token, sessão cookie Web neste fluxo, escrita Bearer ou material de unlock no
Server. A migration é aditiva e não altera PVLT/PVHC ou CSP. A extensão ainda aguarda o login/unlock
do service worker e a validação end-to-end real em Chrome e Edge.

Task 5 liga o login PKCE ao service worker e o access token fica apenas em `storage.session`
com acesso limitado a `TRUSTED_CONTEXTS`; não há refresh. O worker faz as leituras `vault.read`
e obtém o header cifrado antes do ack de preparação; a Master Password só é pedida depois desse
ack e é encaminhada directamente ao offscreen. Origin HTTPS e `client_id` são configuração pública
explícita ainda pendente para deployment.

Task 6 liga a preparação confirmada do header cifrado à sessão `createBrowserVaultSession` no
offscreen. A sessão usa o Worker ESM local e os WASM já empacotados para Argon2id; não duplica
crypto nem altera os formatos. O documento offscreen detém a CryptoKey não extraível, aplica o idle
deadline independente de cinco minutos e confirma o prazo antes das operações; a preparação expira
em até 60 segundos. Cancelamento, lock, logout, troca de vault, timeout e perda do contexto falham
fechado. Não foi acrescentada directiva CSP de rede remota: a necessidade e o destino mais restrito
têm de ser provados com fetch real antes de qualquer relaxamento. Os testes Node validam a cadeia
BrowserCore com vetor sintético. Login e fetch com configuração real, além da validação integrada da
extensão, continuam pendentes em Chrome e Edge; origin e `client_id` públicos ainda têm de ser
configurados no deployment.

## Alternativas consideradas

- **Browser Extension → Windows Client → Server:** rejeitada para P0 porque torna a extensão
  dependente da presença e estado do Desktop, duplica a sessão local e introduz uma ponte local.
  Native Messaging requer registo no Windows; uma ponte HTTP local exigiria protocolo de pairing e
  nova superfície de ataque.
- **Híbrida (API directa e broker Desktop/cache quando disponível):** adiada. Tem potencial para
  fases offline, mas cria dois caminhos de autorização, sessão e dados antes de existir uma política
  de cache, revogação e conflitos.
- **Web como único cliente de produto:** rejeitada. O Server é a fonte da verdade, mas isso não
  torna o Windows ou a extensão produtos de segunda classe.

## Consequências

- O ADR-0036 continua a governar a store, a autoridade do Server, o backup gate e os contratos já
  implementados; apenas a classificação Desktop como legado deixa de vigorar.
- O ADR-0031 continua útil como registo do desenho anterior de sync, mas não autoriza assumir que
  o Windows P0 escreve primeiro no SQLite local ou que offline/conflict semantics estão decididos.
- P0 é um cliente novo com transporte, autenticação e fronteira criptográfica próprios. Antes do
  código, deve existir um plano de implementação e a revisão de segurança da extensão. Nenhum
  artefacto desta ADR autoriza iniciar essa implementação.
- A frase “comprometer apenas o Server não revela plaintext” deve ser delimitada ao compromisso da
  store/API sem substituição de código cliente confiável. O risco de um G4 integralmente comprometido
  alterar o Web Client permanece explícito e por resolver; ver ADR-0025 e `docs/threat-model.md`.
