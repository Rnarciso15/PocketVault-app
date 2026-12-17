# ADR-0065 — Entrada com passkey, SSO e Google e registo público

- **Estado:** **aceite pelo proprietário como direção, em 2026-11-05.** Nada foi implementado, migrado ou publicado. A aceitação não dispensa a «Validação exigida» abaixo: as validações 1 a 3 são condição para implementar a Fase 3 (Google) e as validações 4 e 5 para ligar o interruptor do registo público.
- **Âmbito:** autenticação da conta Web, registo, estrutura das páginas de entrada. Não altera o formato do cofre, envelopes, criptografia do cofre, TOTP, passkeys existentes, Desktop Sync nem faturação.
- **Relacionadas:** ADR-0027, ADR-0033, ADR-0046, ADR-0053, ADR-0055, ADR-0056, ADR-0061 e a ADR «Recuperação da conta e isolamento criptográfico do cofre». Atenção à numeração: existem em worktrees diferentes duas ADR-0062 e duas ADR-0064 diferentes; este número (0065) tem de ser reconfirmado na integração.
- **Protótipo navegável:** `docs/auth-entrada-e-registo-plano-2026-11-05.md` (secção «Protótipo»).

## Contexto

Hoje o registo exige o código de configuração do Owner e a entrada vive num único ecrã de `/vault` com seis formulários (entrada, TOTP, recuperação, atualização de conta antiga, registo em três passos, desbloqueio). A conta usa email e password (ASP.NET Core Identity), TOTP obrigatório e passkey opcional (ADR-0053). A password principal do cofre é outra, fica no browser e abre o cofre (ADR-0056). A recuperação de conta nunca recupera o cofre (ADR de isolamento criptográfico).

O proprietário decidiu em 2026-11-05, em conversa e por escrito:

1. O design system a aplicar é o da landing `pocketvault.pt`.
2. O registo passa a ser **público**.
3. A atualização de conta antiga sai da interface pública («já não faz sentido existir»).
4. A entrada apresenta, por esta ordem, **passkey, SSO, Google** e só depois email e password.
5. **O Authenticator mantém-se** com Google e SSO. Só a passkey entra sem ele.

## Decisão

### 1. Identidade da conta vs. abertura do cofre

Todos os métodos provam apenas a identidade da conta. Nenhum abre, deriva ou recupera o cofre; depois de qualquer entrada o browser pede a password principal (ADR-0055/0056). O fornecedor externo nunca vê nem recebe a password principal.

### 2. Google e SSO por OpenID Connect

- Fluxo **authorization code com PKCE**, `response_mode=query`, `state` e `nonce` ligados a um cookie de correlação. Âmbitos mínimos: `openid email`. Não se pede `profile`, nome nem fotografia.
- O servidor valida assinatura, `iss`, `aud`, `exp` e `nonce` do `id_token`. Não guarda `access_token`, `refresh_token` nem o `id_token`.
- A identidade externa é o par **`iss` + `sub`**. O `email` é um atributo, nunca a chave.
- `redirect_uri` exatos e fixos em configuração por ambiente, nunca derivados do `Host` do pedido. `returnUrl` aceita apenas caminhos relativos de uma lista permitida.
- Não se usa SDK JavaScript da Google nem qualquer script externo: a entrada é uma **navegação de topo por ligação** (`GET /api/auth/external/{fornecedor}/start`), seguida de um `GET` de callback.

### 3. O Authenticator mantém-se (decisão do proprietário)

O callback externo **não cria sessão**. Cria um desafio opaco, curto e de uso único, do mesmo tipo do desafio do login por password (ADR-0053 §3). A sessão só é emitida depois de TOTP válido ou de um código de recuperação. Num registo novo por Google, a inscrição fica pendente e a conta só é persistida depois de confirmar o TOTP, com a mesma atomicidade do ADR-0053 §2.

### 4. Modelo de dados

- Nova tabela de identidades externas: `account_id`, `provider`, `issuer`, `subject`, `email_at_link`, `email_verified_at_link`, `linked_at_utc`, `last_login_at_utc`, com índice único em (`issuer`, `subject`).
- O estado «sem password» deixa de significar «conta antiga» (ADR-0053 §6): passa a haver um estado explícito do tipo de credencial. Uma conta criada por Google pode não ter password de conta; pode acrescentar password e passkey depois. Mantém sempre TOTP.
- Migração explícita e versionada, sem execução no arranque, com cópia de segurança antes de aplicar (regras do repositório).

### 5. Ligação a contas existentes: nunca por email

Entrar com Google com o email de uma conta existente que **não** tem essa identidade ligada é recusado com instruções para entrar pelo método existente. A ligação faz-se em Definições, com sessão autenticada e TOTP recente. Isto impede a tomada de uma conta por quem controla um email num fornecedor, ou num tenant SSO, sem controlar a conta.

### 6. Prova do email e registo público

- **Google:** `email_verified=true` no `id_token` regista uma prova do tipo «afirmada pelo fornecedor», com data. Serve para criar a conta e salta o passo «Email» do assistente. Para a recuperação da conta aplica-se a regra da ADR de isolamento: é preciso prova duradoura atual; a flag histórica nunca basta sozinha.
- **Email e password:** confirmação por código de 6 dígitos enviado ao endereço (curto, uso único, guardado como hash, resposta sem distinguir endereços existentes). Depende do email transacional.
- O código do Owner sai do ecrã público. O caminho de bootstrap do Owner mantém-se só para implantações novas, atrás de configuração explícita.
- O registo público fica atrás de um interruptor de configuração desligado por omissão (`PocketVault:Registration:Public`), com limites por IP e por email, respostas uniformes, aceitação de Termos e Privacidade, e controlo de abuso de armazenamento da conta Free. Anti-bot (CAPTCHA) só se houver evidência de abuso, porque implica dependência e revisão da CSP.
- Registo não concede Web, sync nem direitos pagos (ADR-0061 e especificação das contas de cliente).

### 7. SSO por organização (fase posterior ao Google)

OIDC genérico por organização: `issuer`, `client_id`, segredo protegido, domínios associados. Descoberta pelo domínio do email. Um domínio só fica ativo depois de **prova de posse** (registo TXT em DNS), para que uma organização não reivindique domínios alheios. Sem SAML nem SCIM nesta fase. Os direitos comerciais continuam associados à conta, nunca à organização (ADR-0061).

### 8. Navegador, cookies e CSP

- A sessão mantém `SameSite=Strict`. O cookie de correlação do OIDC é **separado**: `SameSite=Lax` (o regresso do fornecedor é uma navegação de topo entre sites), `HttpOnly`, `Secure`, `Path` restrito a `/api/auth/external/`, duração até 10 minutos e uso único.
- A CSP atual (`form-action 'self'`, `connect-src 'self'`, `script-src 'self' 'wasm-unsafe-eval'`) **não é alargada**. O início do fluxo é uma ligação, não um `fetch` nem um formulário POST cujo resultado seja um redirecionamento para o fornecedor.
- A afirmação de que uma navegação por ligação não é restringida por essas diretivas tem de ser confirmada em Chrome, Edge, Firefox e Safari antes de aceitar esta ADR.

### 9. Dependência

`Microsoft.AspNetCore.Authentication.OpenIdConnect` (Microsoft, licença MIT, assemblies geridos e dependências `Microsoft.IdentityModel.*`, sem ativos nativos) para Google e SSO. A versão exata, a manutenção, as vulnerabilidades conhecidas e o impacto na pasta publicada são verificados e registados em `docs/dependencies.md` no pedido de alteração. Não se escreve o protocolo à mão.

### 10. Conta antiga

A interface pública deixa de oferecer a atualização de conta antiga. Os endpoints `/api/auth/legacy/*` e o código associado só são removidos depois de uma consulta de contagem, em modo de leitura e com cópia de segurança confirmada, provar que nenhuma conta tem credenciais nulas no ambiente alvo.

### 11. Privacidade e registo de eventos

Guarda-se o mínimo (`iss`, `sub`, email e flags). Os registos não incluem claims, tokens nem emails em claro; só fornecedor, resultado e um identificador curto derivado. Eliminar a conta elimina as identidades externas. A Google passa a ser terceiro no tratamento: a política de privacidade e os termos são atualizados antes de abrir o registo.

### 12. Recuperação

- Conta só com Google que perde o Authenticator: códigos de recuperação (8) com a entrada externa; sem códigos, o processo da ADR de isolamento (prova duradoura do email e reinscrição do TOTP). O cofre continua protegido pela password principal.
- Perda do acesso à conta Google: entrar por passkey ou email e password, se configurados. O onboarding recomenda adicionar uma passkey.

### 13. Estrutura das páginas

Rotas próprias `/entrar` e `/criar-conta`, com ecrãs separados dentro do mesmo documento (ver a emenda técnica no fim); `/vault` fica só com desbloqueio e cofre. Os atributos `data-vault-*` e os contratos do JavaScript preservam-se durante a migração. Aplicam-se os tokens da landing (`marketing/styles.css`); faltam dois tokens que a landing ainda não define (limite de campo com contraste ≥ 3:1 e cor de erro), propostos no protótipo.

## Alternativas consideradas

| Alternativa | Porque não |
|---|---|
| Google/SSO dispensarem o Authenticator | Rejeitada pelo proprietário; contraria a ADR-0053 §3. |
| Ligar contas por email automaticamente | Permite tomada de conta por email de fornecedor ou de tenant. |
| SDK Google Identity Services | Scripts externos e CSP mais larga. |
| Auth0, Clerk ou semelhante | Mais um terceiro com acesso à identidade; custo e dados fora do controlo. |
| Implementar OIDC à mão | Criptografia e protocolo de segurança inventados; vedado pelas regras do projeto. |

## Consequências

- Passa a existir um terceiro (Google) no caminho de entrada; indisponibilidade deles não deve bloquear quem tem passkey ou email e password.
- O registo público aumenta a superfície de abuso e as obrigações legais.
- A entrada em páginas separadas reduz a complexidade de `/vault`, mas obriga a reconciliar o trabalho concorrente em `vault-page.js` e `Vault.razor`.

## Validação exigida antes de aceitar

1. Revisão de segurança do desenho: `state`, `nonce`, PKCE, cookie de correlação, `redirect_uri`, `returnUrl`, ligação de contas, enumeração por tempo de resposta.
2. Testes com um fornecedor OIDC falso em processo (identidades sintéticas); nenhum teste chama a Google.
3. Prova nos quatro browsers de que a CSP atual basta.
4. Parecer jurídico mínimo sobre termos, privacidade e tratamento por terceiros antes de ligar o interruptor do registo público.
5. Verificação de que contas de cliente (sessão sem membership de Owner) estão integradas: sem elas o registo público não tem onde assentar.

## Fora de âmbito

Outros fornecedores (Apple, Microsoft, GitHub), SAML, SCIM, MFA do fornecedor como substituto do TOTP, passkey com PRF para abrir o cofre, qualquer alteração do formato do cofre ou da criptografia.

## Emenda técnica (2026-11-05) — confirmada pelo proprietário em 2026-11-05

Ao preparar a Fase 1, a leitura de `vault-page.js` mostrou que a password principal do registo atravessa os passos em memória e é consumida no mesmo documento (`finishPasskeyStep`), sem recarregar. Por isso o §13 passa a ler-se: **rotas próprias (`/entrar`, `/criar-conta`) e ecrãs separados dentro do mesmo documento**, como `/login` já é, e não documentos distintos. `/vault` continua a ser o desbloqueio e o cofre. Detalhe e factos em [auth-fase1-entrada-spec-2026-11-05.md](../auth-fase1-entrada-spec-2026-11-05.md). Emenda confirmada pelo proprietário; o §13 vale com esta redação.

## Estado de implementação (2026-11-06)

A Fase 1 do [plano](../auth-entrada-e-registo-plano-2026-11-05.md) (rotas `/entrar` e `/criar-conta` no mesmo documento, entrada em três ecrãs, registo com a password principal depois do Authenticator, passkey primeiro, conta antiga fora da interface, Web alinhada com o design system) está implementada localmente no ramo `ramo-interno`, sem push. Não foram implementados Google, SSO, o registo público nem a confirmação de email (Fases 2 a 4), e as validações da secção «Validação exigida» continuam por cumprir. Evidência em [auth-fase1-roteiro-manual-2026-11-06.md](../auth-fase1-roteiro-manual-2026-11-06.md).

## Emenda de homologação — Fase 1.5 — 2026-11-06

Um registo interrompido entre o Authenticator e a password principal deixa conta, sessão e TOTP sem cabeçalho do cofre. A página retoma-o: quando o servidor confirma (`GET /api/vault/initialize`) que o cabeçalho falta, oferece criá-lo com uma password principal nova, com o mesmo formato e endpoint do registo; só `201` conta como criado e `204`/`409` voltam ao desbloqueio sem sobrescrever. A interface não afirma que a password principal «nunca» chega ao servidor (ADR-0064 §5). Ver [homologação](../auth-fase1-5-homologacao-2026-11-06.md).

## Nota de emenda — 2026-12-08 (ADR-0105, aceite)

O registo público de três passos (dados → Authenticator → password principal) passa a «pedido + ligação por e-mail (cria a conta, sem sessão) + entrada normal e criação da password principal»; o TOTP deixa de ser passo do registo. Regras de convite/académico/bootstrap inalteradas. Texto de emenda apenas; implementação condicionada (ADR-0105, Fases 2 a 4).
