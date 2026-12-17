# ADR-0111 — Entrar com Google (OIDC) na Web

**Estado:** aceite pelo proprietário (2026-12-16), implementado **desligado por omissão**. Sem credenciais de fornecedores, nada aparece nem responde (rotas inexistentes → 404). Não foi testado contra o Google nem a Apple reais.

## Contexto
O proprietário pediu login com Google e Apple e, depois, restringiu o âmbito **só ao Google** (a Apple fica fora, sem código). Princípios do projeto: Privacy First, Security First, Offline First; o cofre local nunca depende de conta; o cofre cifrado continua protegido pela password mestra no cliente. Um login social só pode substituir a **entrada na conta Cloud**, nunca a chave do cofre.

## Decisão
1. **OIDC, código de autorização + PKCE (S256), `state` e `nonce`**, com destinos fixos no código (nenhum URL vem do cliente nem da configuração). Pede-se o mínimo: `scope=openid`. Guarda-se apenas **fornecedor + `sub`** — nunca email, nome, tokens nem o código.
2. **Validação do `id_token`:** vem da troca direta com o endpoint de tokens por TLS, pelo que (OIDC Core 3.1.3.7) se verificam emissor, audiência, expiração, `nonce` e `sub` sem JWKS nem biblioteca JWT nova.
3. **O segundo fator continua obrigatório.** O callback só cria o **desafio de entrada** que o ecrã de entrada conclui com o código do Authenticator (ou código de recuperação). Um login social sozinho nunca abre sessão.
4. **Nunca ligar nem criar contas por email.** Entrar só funciona para identidades já ligadas; «não ligada» responde como falha genérica. Ligar exige estar autenticado **e** provar um fator existente (TOTP), como nas passkeys; desligar também. Uma identidade externa só pertence a uma conta e uma conta só tem uma por fornecedor.
5. **Estado da tentativa num cookie cifrado** (`__Host-PocketVault-External`, Data Protection, 10 minutos, SameSite=Lax, HttpOnly, Secure), não na base de dados. O cookie de sessão é SameSite=Strict e **não** chega num retorno iniciado por outro site; por isso o callback responde com `meta refresh` (navegação do nosso próprio site) e devolve o resultado no **fragmento** (`#external=…`), que não vai para servidores nem registos.
6. **Armazenamento:** tabela `account_external_identities (provider, subject PK; account_id; created_utc)`, `subject` com colação binária, migração aditiva `20261216000200_ExternalIdentities` (não aplicada a nenhuma base real). A eliminação de conta apaga estas linhas.
7. **Configuração** `PocketVault:ExternalLogin` (`Enabled`, `PublicOrigin` https, `Google:ClientId/ClientSecret`), por variáveis de ambiente ou cofre de segredos do alojamento, **nunca no repositório**.

## Alternativas consideradas
- Biblioteca `Microsoft.AspNetCore.Authentication.*`/JWT: mais código e dependências, e o middleware cria sessão por si; recusado por querer o desafio+TOTP e o mínimo de dados.
- Só passkeys (já existem): continuam a ser a via sem terceiros; o login social é uma comodidade opcional.
- Criar contas novas por login social: recusado (exigiria email verificado, TOTP e registo de cofre pelo fluxo existente).

## Riscos e limitações
- Quem controla a conta Google/Apple chega ao passo do TOTP, não além dele; perder o TOTP exige os códigos de recuperação como hoje.
- Os fornecedores veem que há um login no PocketVault (privacidade); por isso é opcional e desligado por omissão.
- Sem teste ponta a ponta contra fornecedores reais; sem teste HTTP do callback (só validador, PKCE, URL do Google, loja SQL e cliente).
- Passos do proprietário: criar as credenciais (Google Cloud OAuth «Web», redirect `https://<origem>/api/auth/external/google/callback`), configurar segredos, aplicar a migração com backup/restauro verificados e só depois ligar `Enabled`.
