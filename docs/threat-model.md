> **Estado ativo — atualizado em 2026-11-16:** este modelo substitui, para decisões atuais, as tabelas históricas arquivadas abaixo. Produto: Desktop Windows com cofre cifrado local, uso offline e dados persistentes em `%LOCALAPPDATA%\PocketVault`; Web alojada sincronizada por ação explícita; o host (Cloudflare ou MonsterASP) ainda não foi escolhido. ADR-0037 mantém Portable/USB não suportado. Não existe deployment público aprovado nem licença comercial ativável nesta build. A revisão e as correções locais desta data estão em [auditoria de segurança](security/audit-2026-11-16.md).

# Modelo de ameaças ativo

## Âmbito e pressupostos

Ativos principais: master password, VEK e material derivado, plaintext em sessão, credenciais/códigos TOTP, ciphertext e backups, token de instalação Desktop, sessão Web e dados de conta, outbox/cursor/conflitos, grants Lifetime Local, conteúdo entregue à extensão e integridade dos artefactos distribuídos. O modelo considera atacante remoto, utilizador local não privilegiado com acesso ao perfil, cópia/adulteração de ficheiros e indisponibilidade/falha operacional. Não assume que o host futuro, o sistema operativo desbloqueado, o browser ou o endpoint do utilizador são confiáveis após compromisso.

Os pontos de entrada são HTTP/Web/API e formulários públicos, autenticação/recuperação e administração, uploads JSON de ciphertext/documentos, transporte Sync, mensagens entre popup/service worker/offscreen e a página alvo do autofill, ficheiros de importação/restauro, diálogo de ficheiros/exportação/clipboard, URLs abertos pelo sistema, diagnóstico loopback experimental e artefactos/workflows de build. Os atores incluem visitante anónimo, conta autenticada maliciosa, site externo, ficheiro adulterado, processo local com o mesmo utilizador, administrador/malware no Windows, API/SQL comprometidos e ator capaz de alterar a entrega do cliente.

As fronteiras principais são: browser ↔ Web/API; extensão ↔ API e página visitada; Desktop ↔ Identity/Sync; UI ↔ Application/Core ↔ SQLite/DPAPI/AppData; API ↔ SQL/documentos fora do web root; e CI/assinatura/manifesto ↔ artefacto instalado. A password do cofre e o plaintext ficam no cliente em uso normal; comprometer o código servido ao browser pode capturá-los numa sessão desbloqueada. Malware sob a mesma conta Windows pode ler/alterar os ficheiros e operar sobre a sessão do utilizador; administrador local pode inspecionar processo, memória, UI e binários. O PocketVault não promete proteção absoluta contra estes atores.

O servidor Web guarda ciphertext e dados operacionais de conta; a chave e a abertura do cofre permanecem no cliente. O sync não substitui backup. As classificações são qualitativas e derivadas da inspeção local/testes listados em [final-audit-2026-10-14.md](final-audit-2026-10-14.md) e [licensing-phase3b-2026-10-15.md](licensing-phase3b-2026-10-15.md); não são certificação nem validação de deployment.

## Ameaças e controlos atuais

| Ameaça | Impacto | Controlos observados | Risco residual / evidência em falta |
|---|---:|---|---|
| Cópia offline ou tentativa de adivinhar a master password | Crítico | Argon2id com limites validados, salt, chave de cofre aleatória, envelopes AES-256-GCM autenticados; parâmetros/formatos rejeitam entradas fora dos limites. Testes incluem vetor RFC 9106, envelope e compatibilidade. | Password fraca permite ataque offline; cópia integral/rollback do ciphertext e backups não é prevenido por throttling local. |
| Malware ou utilizador com controlo da sessão Windows desbloqueada | Crítico | Lock/revogação de sessão, cancelamento e limpeza de buffers nos limites controláveis; clipboard Desktop usa flags de exclusão de historial; plaintext externo recebe ACL de utilizador e limpeza best effort. | Keylogger/captura de ecrã/processo, pagefile/dump, cópias geridas e app externa podem obter plaintext; não há garantia de apagamento físico ou de memória absoluta. Narrator/NVDA e ensaio de host comprometido não executados. |
| Corrupção, adulteração ou falha durante persistência/restauro local | Crítico | AEAD/contexto autenticado, transações, staging/validação antes da promoção, backup pré-restauro e promoção da base por último; a ativação Documents agora preserva e valida profundamente `.pvbak` antes da migração; testes sintéticos cobrem cancelamento/falha/revogação. | Apagamento/rollback coerente ainda podem causar indisponibilidade/perda; faltam ensaios físicos, validação em escala e gates de instalação/restore isolados. |
| Redirecionamento da persistência local por reparse point ou hard link | Médio | [`AppDataVaultPaths`](../src/PocketVault.Core/Persistence/AppDataVaultPaths.cs) usa `Path.GetFullPath` e comparação lexical de prefixo; o resolver não inspeciona `FileAttributes.ReparsePoint`. A revisão traçou consumidores em SQLite, backups, documentos, settings, licença e segredo DPAPI. Um protótipo isolado abre diretórios por handles e recusa junctions; não está integrado. | A primitiva recusou junctions sintéticas, mas uma prova mostrou que `CreateHardLinkW` ainda cria um alias externo enquanto o handle está aberto, até com share mode zero; `NumberOfLinks` no open não fecha a corrida. Isso demonstra aliasing de ficheiro sintético, não um exploit em store ativo. O atacante local com acesso ao perfil faz parte do modelo; a mitigação completa e ACL da raiz persistente continuam sem prova. Gate TOCTOU aberto, nenhum store migrado. |
| Roubo de backup ou exportação plaintext | Alto | Backups full contêm ciphertext e parâmetros de unlock; exportação é explícita; import CSV não é copiado/deletado pelo produto; exportação Markdown da nota avisa que gera plaintext. | Backups continuam vulneráveis à força bruta offline; exportações/cópias abertas em apps externas permanecem responsabilidade do utilizador e não admitem secure erase garantido. |
| Tomada de conta ou roubo de sessão Web | Crítico | Cookies de sessão `Secure`, `HttpOnly`, `SameSite=Strict`, MFA/TOTP, antiforgery/Origin para mutações; suites HTTP cobrem auth, sessão e CSRF. | Phishing pode capturar TOTP; sessão já aberta pode devolver ciphertext; host comprometido pode alterar o código entregue. Deployment/proxy futuro não foi testado. |
| Acesso entre contas por falha de autorização | Crítico | Ownership e scope são verificados no Server; testes cobrem rotas de registo/ciphertext e extensão. | A leitura e os testes não provam todas as combinações de rotas, versões e deployment. O host futuro e backup/restauro continuam gates antes de dados reais. |
| Servidor/API malicioso, comprometido ou indisponível | Crítico | Sem master password/VEK no servidor; ciphertext é autenticado no cliente; sync tem CAS, idempotência, tombstones, snapshots, conflitos explícitos e cursor após aplicação durável. Suites locais/HTTP cobrem cenários sintéticos. | O servidor pode negar/omitir/reordenar/reproduzir ciphertext, fazer rollback/truncar a história ou servir JavaScript/WebAssembly malicioso; não existe âncora externa para provar a história completa. Sync E2E em host real e restore do host não realizados. |
| Exaustão de armazenamento/memória por uso da API | Médio | Rate limits; envelope e chunk limits; cada GET tem até 100 registos; corpo HTTP limitado a 2 MiB nas opções Kestrel/IIS e no `web.config`, com limites menores nas rotas de autenticação/passkey. Um Kestrel local em `Testing` devolveu 413 a um POST sintético superior a 2 MiB; o teste de opções mantém-se em `TestServer`. | Snapshots copiam o cofre inteiro, expiram em 5 min e só são removidos na criação seguinte; não há quota agregada por cofre/bytes ou limite de concorrência. O reader da réplica agrega páginas e a API/cliente podem materializar payloads grandes. 2 MiB limita um pedido, mas não uma soma de pedidos concorrentes. IIS, proxy, WAF, quotas e comportamento do host futuro não foram verificados; a exposição pública continua bloqueada pelo gate operacional. |
| Interrupção de sync, conflito ou revogação de licença durante alterações Premium | Alto | Outbox/cursor persistentes, autorização na fronteira Application e revalidação antes de push/pull; páginas negadas não avançam cursor; conteúdo staged criado pela tentativa é compensado; testes cobrem retry e preservação. | Host não escolhido; ainda não houve ciclo manual com browser/host externo. Sem keyring de release, não é possível exercitar ativação comercial neste build. |
| Extensão ou browser comprometido / permissões excessivas | Crítico | Manifest MV3 usa `storage`, `identity`, `offscreen`, `activeTab` e `scripting`; `clipboardWrite` é opcional e `host_permissions` são vazias. Autofill só corre após ação explícita, no frame principal HTTPS, com matching exact-host/porta por omissão (subdomínios são opção explícita), revalidação de tab/documento/formulário e sem submissão automática. | A página recebe plaintext quando se preenche e o próprio site pode lê-lo; formulário/overlay falsificado ou browser comprometido pode observar/alterar conteúdo. A validação automatizada existe; instalação/runtime em Chrome/Edge e leitor de ecrã não foram verificados nesta auditoria. Save/update automático não está implementado. |
| Transporte e configuração do site | Médio | Web instala HSTS apenas fora de Development, redirecionamento HTTPS, forwarded headers só para proxies declarados, CSP por resposta, `frame-ancestors 'none'`, `no-store` para API/admin/recuperação; marketing IIS acrescenta HSTS de um ano sem `includeSubDomains`. Testes locais cobrem cabeçalhos/respostas configuradas. | TLS, certificado, primeiro acesso antes de HSTS, proxy/CDN, regras reais IIS e respostas do host não escolhido não foram verificados. CORS da extensão usa origem exata e não substitui autenticação/autorização. |
| Falsificação, cópia ou rollback de licença Lifetime offline | Alto | PVLL/v1 assinado ECDSA P-256/SHA-256/P1363 e verificado contra keyring confiável da composição; ficheiro não pode acrescentar confiança; direitos são revalidados em cada mutação. | Cópia/rollback e revogação imediata não são evitáveis offline. Keyring de produção vazio impede ativação neste build; emissor/custódia/compra não estão operacionais. |
| MSI/atualização adulterada ou instalação que afete dados do utilizador | Crítico | Build local reproduzível e separação do cofre em AppData documentadas; release deve usar assinatura e manifesto verificável. | MSI ainda não está assinado nem passou ciclo instalado/atualizado/desinstalado num ambiente descartável; não distribuir nem afirmar que atualizações preservam dados até esse ensaio. |
| Erro operacional, logging ou dependência vulnerável | Alto | Exceções tratadas pelo handler não escrevem conteúdo/stack em `ILogger` nem na resposta; regressão sintética cobre a resposta 500. Advisories atuais: NuGet e os lockfiles ativos de Web, extensão, marketing e Help sem findings; a ferramenta Remotion tinha 8 findings e foi atualizada para versões corrigidas. Gitleaks da árvore redigido: zero achados. `PocketVault.WebBackup` agora tem exportação local cifrada/assinada de `admin_auth_audit`, sem caminho de alteração/purge. | Os workflows/GitHub reais e a triagem SARIF no GitHub não foram verificados. `admin_auth_audit` continua append-only, sem retenção/limite global; recusas anteriores a `RequireAdmin` não entram nesse evento. Testes SQL compilam, mas não foram executados nesta fase; WORM/readback externos também não foram validados. A política legal, capacidade/alertas e controlo agregado de volume continuam pendentes. |

### Arquivo externo WORM — risco residual, 2026-11-16

Um writer comprometido com acesso apenas a objetos não deve conseguir alterar a configuração do Bucket Lock; ainda assim, um titular com permissão de gestão R2 pode remover regras. O pacote cifrado protege o conteúdo contra leitura casual, e `verify --bundle` após GET prova integridade/assinatura do pacote transferido, mas não prova que o snapshot não foi adulterado na SQL antes da captura nem que todos os registos de origem estão completos. Nenhuma regra, identidade ou leitura foi testada num serviço real. A recomendação R2 aguarda decisão do proprietário e requer teste de separação de permissões e custódia.

## Decisões e exclusões atuais

- O diretório persistente Desktop deriva de `AppDataVaultPaths`; nunca do executável nem de uma drive fixa. Não realizar teste de vault em USB: modo Portable foi retirado pelo ADR-0037 e confirmado pelo proprietário.
- Cloudflare/MonsterASP é escolha operacional pendente. G4/Tailscale não são requisitos do produto. Não ligar escrita Production nem executar migração sem os gates de backup/restauro.
- A extensão tem leitura/autofill manual; não tem escrita, submissão de formulários, gravação automática ou `content_scripts` declarados no manifesto. Não conceder permissões mais amplas para facilitar teste.
- As decisões de Fase 3B não mudam formato do cofre, criptografia nem acesso de leitura/exportação. Direito inválido/ausente bloqueia mutações Premium sem apagar vault, outbox, cursor, conflitos ou drafts.

## Arquivo histórico — threat model anterior às ADRs 0037/0046

As secções seguintes preservam material original para rastreabilidade. Referências a execução USB, servidor como única cópia, G4/Tailscale obrigatórios, sincronização ainda não implementada, conflitos de documento pendentes ou futura árvore de documentos são históricas e não representam o estado atual. Para estado e risco atual, usar as secções acima e a evidência datada.

> **Arquivo — emenda de produto, 2026-10-10:** [ADR-0046](decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md) prevalece em alojamento e direção: Desktop local cifrado + Web sincronizada; Cloudflare/MonsterASP por escolher; G4/VPN não são requisitos. Preservam-se as invariantes técnicas e gates de segurança. Descrições anteriores de cloud-first ou host obrigatório são históricas.

> **Arquivo — âmbito ativo revisto em 2026-10-14:** ADR-0046 define Desktop Windows com cofre local cifrado e Web alojada sincronizada; o proprietário ainda escolherá o host. ADR-0037 mantém os dados persistentes em `%LOCALAPPDATA%\PocketVault` e retira Portable Mode. As referências abaixo a USB, servidor como única cópia, G4 obrigatório ou Tailscale como controlo do produto são registos históricos, não requisitos atuais. A tabela de ameaças local continua útil para classes de risco, mas não foi reavaliada integralmente nesta auditoria. As secções de deployment, TOTP e proteção de clipboard Web também contêm pressupostos anteriores e não devem fundamentar uma declaração de prontidão. Ver [relatório da auditoria final](final-audit-2026-10-14.md) para evidência e limitações atuais.

## Arquivo histórico — threat model anterior

Ratings are qualitative and assume an attacker can copy or modify the vault files on the computer, or a backup copy of them. The host is expected to be trusted. (This table was written when the Desktop ran from a USB drive; since ADR-0037 the vault lives in `%LOCALAPPDATA%\PocketVault`, and the drive scenarios apply only to someone who chooses to carry a backup or the executable on one.)
Ratings are qualitative and assume an attacker can copy or modify the USB drive. The host is expected to be trusted but may accidentally mishandle the drive. Opening a document externally creates a local plaintext copy with a current-user-only ACL; a trusted host and cleanup on its next run are still assumptions, not secure-erasure guarantees.

| Threat | Likelihood | Impact | Mitigation | Residual risk |
|---|---|---:|---|---|
| Lost/stolen or fully copied drive | High | Critical | Strong master password, Argon2id, encrypted entries/backups | Offline guessing remains possible |
| Offline brute force | High | Critical | Memory-hard bounded KDF, strength guidance, future parameter upgrades | Local throttling does not slow copied-vault attacks |
| Ciphertext modification | Medium | High | AEAD per envelope and authenticated context | Availability attacks remain |
| Database corruption/interrupted removal | Medium | High | Short transactions, FULL sync, rollback journal, snapshots, integrity checks | Physical failure can destroy latest writes |
| Executable replacement | Medium | Critical | Authenticode, external publisher verification, release manifest | Adjacent hash alone is replaceable |
| Compromised host/keylogger | Medium | Critical | Warning, minimize exposure and lifetime | Cannot be reliably prevented |
| Clipboard monitoring | Medium | High | Short timeout, sequence ownership, encourage direct reveal minimization; on the Desktop, the Win32 clipboard-history/cloud-clipboard exclusion flags in `WindowsClipboardBackend`; on the Web, the optional `PocketVault.ClipboardGuard` app (ADR-0037) if installed | Other processes can read immediately; on the Web, Windows Clipboard History (Win+V) still retains a copied value unless ClipboardGuard is installed and running |
| Memory dump/pagefile/crash dump | Low–Medium | Critical | Mutable buffers, zeroing, no app dumps, short sessions | Managed/runtime/OS copies cannot be guaranteed erased |
| Sensitive temporary/log files | Medium | High | Allow-listed paths under `%LOCALAPPDATA%\PocketVault`, encrypted/atomic temp files, logs off by default | OS and library behavior must be verified |
| Decrypted document handed to an external application | Medium | High | Local Windows temporary directory on an ACL-capable volume, current-user-only protected ACL, random subfolder, cleanup on lock/unlock/open/startup | The external application receives plaintext; a held handle or crash can leave a recoverable local copy; no secure-delete guarantee |
| Sensitive logs | Low | High | Logs off by default; allow-listed coarse events only | OS crash dumps and third-party process behavior remain outside application control |
| Old backups | Medium | High | Same encryption, rotation, authenticated versions | Old master password may unlock old pre-change backups |
| Crypto downgrade/parameter manipulation | Medium | Critical | Authenticated version/context, min/max KDF bounds, reject unknown/old versions | Full coherent rollback remains possible |
| Nonce reuse | Low | Critical | 96-bit CSPRNG nonce per encryption, tests and centralized service | RNG/platform failure |
| Whole-vault rollback | Medium | High | Authenticated generations and user-visible backup metadata | No complete defense without external trusted state |
| Access after auto-lock | Medium | Critical | Atomic session revocation, cancellation, buffer cleanup | Stale managed copies may remain |
| Volume removal race (retiring: ADR-0037 decided to remove this handling; Fase 2 part 2 not done yet) | Medium | High | Device events, probing, gate-free revocation that zeroes the VEK before any await, revocation barrier before every write, 2 s bounded drain, 5 s watchdog (ADR-0016) | Detection still lags up to 5 s without the device event, and the emergency code path itself lives on the volume that vanished |

The application protects data at rest and detects authenticated-data tampering. It cannot guarantee confidentiality while unlocked on a compromised machine, secure deletion on flash storage, absolute memory erasure, or complete rollback prevention without an external trust anchor.

An imported CSV export remains the user's own plaintext file. PocketVault reads it once
and never copies, stages or deletes it, and it claims no secure erasure: the disclaimer
above applies, so the interface tells the user to delete the file themselves and says
plainly that deleting does not guarantee the contents leave a flash device.

## Arquivo histórico — TOTP is out of scope for drive theft

The TOTP second factor authorised by
[ADR-0011](decisions/ADR-0011-totp-as-an-application-control.md) is an **application
control** and appears in no row of the table above, because it changes none of them.

The secret lives in the vault and is read only after the master password has already opened
it. Someone who takes the drive holds both the ciphertext and that secret, and does not need
either: they decrypt the database directly and never run PocketVault, so the code is never
asked for. TOTP therefore does nothing against drive theft, drive copying, or any offline
attack.

What it does cover is real and sits outside this table because it is not a cryptographic
property: an unlocked or unattended computer, and someone who knows or guesses the master
password but must go through the interface to use it.

A factor that would change the table has to keep its secret somewhere the data is not — the
FIDO2 `hmac-secret` path plumbed under ADR-0010, or a key file kept off the drive. Neither is
authorised today, and neither is what TOTP is.

## Arquivo histórico — What the file itself still says without the password

Encryption protects contents, not the container. This section states what someone holding the
drive learns without the master password, so it is a documented property rather than something
discovered later. ADR-0014 closed what could be closed; the rest is here because it cannot be.

**Unavoidably readable.** `vault_header` carries the Argon2id algorithm and parameters, the
salt, the Vault ID, the format and schema versions, and the wrapped VEK. All of it is what must
be read *before* a key exists, so encrypting it would require the key to obtain the key. Folder
and file names likewise announce that a PocketVault vault is present; hiding that is
steganography, not encryption, and is out of scope.

**Still inferable.** The number of entries, from the row count, and therefore the approximate
size of the vault. When the vault was last written, from the filesystem timestamps, which the
application does not control. Quantising the entry count is possible but not additive; it is
recorded as needing its own decision and is not implemented.

**No longer readable, since ADR-0014.** Whether a second factor is enrolled and its shape; the
display names of any enrolled hardware factors; the auto-lock timeout; how many times each
individual entry has been edited, which the monotonic revision counter used to report; and the
length of any single entry's contents, which the envelope size used to track.

## Arquivo histórico — What a document vault will add to that list

Recorded before the code exists, because the decisions that cause it were taken deliberately.
Design in [documents-vault-design.md](documents-vault-design.md).

**Unavoidably readable.** How many documents there are, from the file count under
`data/documents/` and the row count in `documents`. Which metadata row belongs to which file,
since the document id is the file name — that pairing reveals nothing the two facts did not
already imply.

**The size of each document, to within one 1 MiB chunk.** This is a decision, not an oversight.
Padding every document out to a chunk boundary would hide it, and would also turn a 30 KB
attachment into a megabyte on a slow, finite drive. The cost was judged higher than the benefit,
so the leak is accepted and written down here instead.

It is worth being concrete about what that allows. A store holding one 40 MB file and twenty
200 KB files has a recognisable shape, and someone who suspects which documents a person keeps
can test that suspicion against the sizes without decrypting anything. Names, types, contents and
the links to password entries stay inside the envelopes and are not exposed.

**When each document was added**, from the filesystem timestamp — unless the timestamps are
normalised, which the design proposes doing precisely because it is cheap and removes a timeline.

**A full backup carries the same exposure, and travels.** A `.pvbak-full` contains the wrapped
VEK, the salt and the KDF parameters, so whoever holds one can attack the master password offline
at their own pace, exactly as if they held the vault file. It is meant to be written outside the
computer's own disk — that is the point of it — so it is the one artefact of this design that is
expected to sit somewhere else. It has to be looked after the way the vault is.

## Arquivo histórico — Server and client threats (ADR-0036/0037)

The table at the top describes the current standalone Windows vault and remains relevant to
local encrypted data and any future local replica. The product architecture is now server-first
(ADR-0036/0037): the G4 is the initial Server/API deployment and Web, Windows and Browser
Extension are intended as first-class clients. The account's TOTP code is covered in its own
section further down, not repeated here.
## Arquivo histórico — The Web is a network service, not a local file

The table at the top of this document assumes an attacker who can copy or modify the vault files on the computer.
The Web (ADR-0036) is a different shape of thing entirely: a server the owner runs, reached over a
network, that now holds the vault's only copy. The threats below are the ones that shape brings,
which a stolen-drive table has no row for. The account's TOTP code is covered in its own section
further down, not repeated here, because it is one control with several edge cases worth reading
together rather than one row.
## Arquivo histórico — O PocketVault Server é um serviço de rede

**Atualização de fronteira, 2026-11-05:** esta tabela conserva o cenário histórico. A ADR-0064 clarifica que Web Identity recebe a password da conta; se reutilizada como password principal, esse mesmo texto pode ser observado pelo servidor. MK/VEK utilizáveis e plaintext continuam fora do protocolo de armazenamento/sync. Não alegar não receção absoluta da password principal.

A tabela no início assume um atacante que copia ou altera a pen. O PocketVault Server (ADR-0037) é uma superfície de
rede e mantém o estado autoritativo partilhado, com backups independentes. O G4 é apenas o deployment atual. Os riscos
abaixo não existem no modelo puramente offline. O TOTP da conta é tratado na secção própria.

| Threat | Likelihood | Impact | Mitigation | Residual risk |
|---|---|---:|---|---|
| Session cookie theft or replay | Low–Medium | Critical | `__Host-` cookie, `Secure`, `HttpOnly`, `SameSite=Strict`; CSP with no `unsafe-inline`/`unsafe-eval` narrows what a script running on-origin could even do; absolute and inactivity session expiry | A successful XSS despite the CSP still rides the live session; revoking a session cannot un-fetch ciphertext a browser tab already holds, or force a lock on a vault that tab has already unlocked |
| Cross-site request forgery against a write route | Low | High | Antiforgery token required on every unsafe method, strict `Origin` validation, `SameSite=Strict` as a second, independent layer | None identified beyond a browser defect that breaks `SameSite` itself |
| Network attacker without an account | Low | Critical | HTTPS required for auth and mutations, HSTS; Tailscale narrows who can even reach the host, but is explicitly documented as defense-in-depth, never a substitute for authentication | A compromised certificate authority or the Tailscale coordination service itself sits outside what this project controls |
| A reverse proxy added later without deliberate configuration | N/A today — none is deployed | Critical if it happens | None yet. `web-auth-deployment.md` already states the precondition: forwarded headers (`X-Forwarded-For`/`-Proto`) must never be trusted until a specific proxy is named and configured to strip client-supplied copies of them | Adding a proxy casually, before that configuration exists, would let a client spoof the values IP-based or origin-based logic relies on |
| Compromised data/API plane without control of delivered client code | Low | High | API stores/returns encrypted records and has no field for MK/VEK; Identity receives the account password, which may equal the master password if reused | A compromised auth plane may observe the reused value; it can also deny service, omit, replace, replay or roll back ciphertext within documented limits |
| Compromised G4 or Web asset delivery | Low | Critical | No mitigation is selected. CSP can constrain sources and reduce injection paths, but it does not authenticate client bytes served by the same compromised deployment | Since G4 serves the Web client, a full host compromise can serve malicious JavaScript/WASM to a future unlocked session and capture plaintext or credentials. Zero knowledge does not prevent this. This needs its own threat model and architecture decision; do not claim that every G4 compromise is harmless |
| Compromised Browser Extension or browser | Low | Critical | Current M3 implementation has no content scripts/autofill or write operations; build-bound `connect-src` and optional host grant target the same validated HTTPS origin/port; runtime configuration cannot broaden them. Closed sender/schema checks, generic errors, volatile offscreen session, five-minute idle lock and allowlisted crypto operations are implemented and covered by automated tests | Manual installation and auth/fetch/CSP/unlock runtime remain unvalidated in Chrome Stable and Edge Stable. A compromised browser or malicious code in the offscreen context can observe data/operations there; a non-extractable `CryptoKey` does not protect against code executing in that same context. The extension cannot protect a compromised client/browser |

## Arquivo histórico — Win+V retains a copied password, unless ClipboardGuard is running (ADR-0037)

The browser's Clipboard API has no equivalent to the Win32 flags the Desktop already uses to keep
a copied value out of Windows Clipboard History and the cloud clipboard. Left alone, a password
copied from the Web page stays in Win+V after the vault locks, after the tab closes, even after the
value has been overwritten on the live clipboard — a real gap the table above's "Clipboard
monitoring" row did not fully cover for the Web specifically.

`PocketVault.ClipboardGuard` ([ADR-0037](decisions/ADR-0037-clipboardguard-app-local.md)) is the
real mitigation for whoever installs it: a small local app, on the same Windows machine as the
browser, that the vault page asks — over a loopback-only HTTP call, carrying no secret — to remove
the newest Win+V entry right after a copy succeeds. It is optional and this project's first
persistently-running background component, so it is documented rather than assumed:

- **Same-machine only.** It never helps a phone, another PC, or a browser profile it is not running
  alongside. The residual risk in the row above is the same for anyone who has not installed it.
- **Trusts the local browser to ask honestly.** Any other page open in the same browser cannot reach
  it (Origin allowlist), but the page that does ask is trusted to ask at the right moment; it is a
  convenience against the platform's own clipboard history, not a security boundary against a
  compromised browser.
- **Never sees the copied value.** It identifies the entry to remove by timestamp only, so a
  compromise of ClipboardGuard itself has nothing to exfiltrate beyond "a password was copied just
  now" — not which one, not its content.

## Arquivo histórico — Sincronização e funcionamento offline Desktop

Esta superfície pertence ao ADR-0037. O ciclo Desktop explícito já envia a outbox e aplica pull/snapshot sob o portão
revogável da sessão; os controlos abaixo distinguem essa evidência daquilo que permanece incompleto.

| Ameaça | Impacto | Controlo exigido | Estado atual |
|---|---:|---|---|
| Pedido repetido depois de perder a resposta | Alto | Idempotência por operação e reconciliação antes de repetir após expiração | Implementado e exercitado por HTTP; escritas não têm retry automático oculto |
| Duas edições offline da mesma revisão | Crítico | CAS e preservação de ambas as versões até resolução explícita | Implementado para entradas/notas; conflito de documento pendente |
| Edição concorrente com eliminação | Crítico | Tombstone, conflito explícito e proibição de last-write-wins | Implementado para entradas/notas; documento pendente |
| Perda da outbox ou avanço prematuro do cursor | Crítico | Mutação local + intenção durável; cursor só avança depois de aplicação local | Implementado; pull de documento autentica/restaura conteúdo antes do cursor |
| Cliente antigo ressuscita dados apagados | Alto | Tombstones, ressincronização completa e política de expiração/acknowledgements | Decisão parcial; retenção em aberto |
| Servidor omite, reverte ou bifurca uma história válida | Alto | Limite honest-but-curious declarado; protocolo autenticado seria outro ADR/formato | Risco aceite, sem proteção criptográfica |
| Mudança da password principal com cliente offline | Crítico | Protocolo coordenado para cabeçalho e sessões antigas | ADR-0043: mudança atual é local; protocolo partilhado ainda não implementado |
| Credencial de Desktop roubada | Crítico | Bearer opaco por instalação/cofre, hash no Server, validade e revogação; armazenamento local sob a VEK | Implementado e testado; bearer só sai como lease efémero de sessão |

Sync não substitui backups. Um erro ou delete autorizado pode propagar-se para todos os clientes; a recuperação depende
de backups independentes provados por restauro.

## Arquivo histórico — The Web account's TOTP is an access control on the ciphertext, and nothing more

The Web host serves an encrypted copy of the vault, and a TOTP code from an authenticator app decides
who may download it ([ADR-0033](decisions/ADR-0033-web-account-totp.md)). The master password still
opens the vault, in the browser, and the server never sees it.

**Covered.** A stranger on the network who does not have the code cannot fetch the ciphertext.
Codes are single-use and five failures lock the account for fifteen minutes.

**Not covered, and written down rather than implied.** A look-alike site collects a code that is valid
for thirty seconds, which a passkey would have refused. A compromised server holds the TOTP secret and
can mint codes, though it already could serve the ciphertext and still has no master password. The
lock is per account and there is one account, so anyone on the tailnet can lock the owner out for
fifteen minutes. Someone who does obtain the ciphertext is left with the master password, Argon2id and
AES-256-GCM, and time.

## Arquivo histórico — The Desktop talks to the G4 (ADR-0039, decided, not implemented)

Once the sync agent exists, a Desktop reaches the G4 over Tailscale, from any network the PC is on. The vault app still has no network code; the agent is the one process that does.

| Threat | Likelihood | Impact | Mitigation | Residual risk |
|---|---|---|---|---|
| Device credential stolen from a Desktop | Medium | High | Per-device, revocable, expiring credential scoped to sync and backup routes; kept with the user's DPAPI, never in a file, log or message; rate limits | Anyone who runs as that Windows user can use it until it is revoked; it opens ciphertext only, never the master password |
| Compromised or malicious server (omit, replay, roll back, invent tombstones) | Low | High | Honest-but-curious model (ADR-0030, ADR-0031); contiguous `StoreVersion`; AEAD validated by the unlocked Desktop; independent backups | Truncation of the tail and rollback are not detectable; sync is not a backup |
| A stale Desktop resurrects deleted records, or overwrites newer ones | Medium | Medium | Local tombstones; CAS by revision; conflicts keep both ciphertexts for the user to choose; no client clock | Retention of tombstones is still to be decided in the implementing phase |
| Pairing replaces a local vault | Medium | High | Verified encrypted `.pvbak` of the local vault first; explicit confirmation; local-only records move by an explicit import | The user can still choose to discard the backup |
| The `.pvbak` upload route is abused (fill the disk, probe the filesystem) | Low | Medium | Write-only, size cap, per-device retention, rate limit, opaque file stored outside the site, no read, list or delete route | A revoked-but-unnoticed device can still fill its own quota |
| Agent compromised on the PC | Low | Medium | No vault key, never opens `vault.db`, ciphertext only; the vault app still validates everything | It can delay or withhold sync and use the device credential |
| G4 reachable from the internet by mistake | Low | Critical | Tailnet-only binding (`TailnetOnly`); Tailscale is defence in depth, never a substitute for authentication | Depends on operator discipline |

## Arquivo histórico — A hosted service with several users (ADR-0040, decided as a direction, nothing built)

Everything above about the Web assumes the owner's own server, reached only over the tailnet, with one account. A service with open registration is public by necessity (outsiders are not on the owner's tailnet), so the earlier "tailnet-only" row no longer applies to it and the table below does. The tailnet stays for the owner's administration and desktops.

| Threat | Likelihood | Impact | Mitigation | Residual risk |
|---|---|---|---|---|
| One account reads or changes another's vault (broken isolation) | Medium | Critical | Server-side ownership check on every route; cross-account tests on every route; ciphertext only, so a leak is not plaintext | A bug here affects third parties and is a legal event, not only a technical one |
| Mass registration and abuse (bots, storage filling, enumeration) | High | Medium | Rate limits by origin and by account; contact verification; per-account quotas; the same answer for an existing and a missing account | Open registration keeps a standing abuse surface; invite-only would be much safer |
| One account locks out another through the shared failure counter | Medium | Medium | Lockout per account, never global | None once per-account lockout exists |
| Server breach exposes third parties' ciphertext and account data | Low | Critical | Zero-knowledge (no master password or key on the server); Argon2id and AES-256-GCM; minimal account data; encrypted off-server backups | Account contact, network addresses and volume of use are personal data; weak master passwords can be attacked offline |
| Public edge misconfigured (proxy, forwarded headers, TLS) | Medium | High | Deliberate reverse-proxy configuration with explicit trusted forwarding; TLS; hosting chosen for operation; monitoring | The household Windows PC is not a suitable public host (ADR-0040 recommendation) |
| Loss of data held for others (no tested restore) | Low | Critical | The ADR-0036 backup gate extended to every vault; encrypted copy off the server; restore drills | Third parties' data raises the cost of a failure |
| Legal and operator obligations unmet (privacy notice, deletion, breach notification) | Medium | High | Hard prerequisite before any outside user (ADR-0040, decision 7); confirm with a lawyer | Not a technical control |
| The household Windows PC hosts third parties' data (power, ISP, updates, physical access, other devices on the network) | High | High | Dedicated machine and Windows account, separate network segment, no inbound router ports, automatic updates, UPS and automatic restart, encrypted off-site backup with a proven restore, monitoring (ADR-0040, decision 6) | Availability and physical security are those of a home; the choice is to be reviewed before strangers are admitted or money is charged |
| The tunnel provider sees traffic (session cookies, TOTP codes, ciphertext) when it terminates TLS | Medium | High | Zero-knowledge keeps the master password and plaintext out of reach; choose the tunnel deliberately and declare the trust; keep rate limits and size limits in the service itself | A new third party of trust; it can observe and, if hostile, tamper with traffic metadata and block the service |
