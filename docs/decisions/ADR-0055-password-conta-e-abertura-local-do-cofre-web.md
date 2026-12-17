# ADR-0055 — Password da conta e abertura local do cofre Web

> **Correção vigente — 2026-10-21 (ADR-0056):** a password da conta e a password mestra são valores diferentes. A decisão anterior de reutilizar a password da conta no browser foi revogada. O browser só envia a password de conta ao endpoint Identity; a password mestra fica no cliente e serve para abrir localmente o cofre. Não anunciar OPAQUE nem autenticação Zero-Knowledge.

- **Estado:** aceite pelo proprietário, 2026-10-20
- **Substitui:** a decisão operacional da ADR-0054 apenas quanto ao uso de OPAQUE e à abertura automática do cofre Web.
- **Âmbito:** primeiro Owner e autenticação do cofre Web; não altera Desktop, sincronização, Family ou faturação.

## Contexto

O fluxo anterior autenticava a conta Web com email, password e TOTP, mas pedia novamente a password principal para abrir o cofre. O proprietário escolheu reutilizar a password de conta no desbloqueio local do browser e rejeitou OPAQUE, PAKE e serviços auxiliares.

## Decisão

- ASP.NET Core Identity continua a validar a password da conta e TOTP continua a confirmar a sessão.
- O browser mantém temporariamente a mesma password apenas em memória e usa o formato, Argon2id e envelope já aceites para abrir localmente o cabeçalho cifrado.
- Depois do primeiro registo e confirmação MFA, o browser cria um cabeçalho cifrado se o Store estiver configurado como origem da réplica e ainda não existir cabeçalho. O servidor grava apenas ciphertext e metadados existentes.
- O bootstrap SQL fica desativado quando `Vault:ReplicaSource` está ausente ou aponta para ficheiro; a escolha explícita de Store é feita pela configuração do deployment, não por deteção automática da presença de uma connection string.
- A inicialização autenticada exige Owner, antiforgery e rate limiting. A transação SQL Server é serializável, recusa anexar um cabeçalho a dados existentes, permite repetição idempotente do mesmo cabeçalho e nunca substitui um cabeçalho diferente.
- No login por password/TOTP, o browser usa a password em memória para desbloquear a réplica antes de mostrar os dados. Ao falhar, limpa as referências e mantém o ecrã bloqueado; não inicializa nem substitui um cofre que tenha cabeçalho.
- Passkeys continuam a autenticar a conta. Sem envelope PRF validado, o utilizador fornece a password principal para abrir o cofre.
- Contas antigas com password do cofre diferente mantêm o desbloqueio manual. Não se altera a chave, não se reembrulha cabeçalho e não se migram dados nesta decisão.

## Garantias e limites

A password segue para Identity por HTTPS e o servidor pode observá-la durante o pedido de autenticação. Identity guarda o hash; o browser não coloca a password em storage persistente, cookie, URL ou logs. Chaves de desencriptação e conteúdo do cofre não são enviados em claro aos endpoints de dados. Portanto, esta arquitetura não oferece autenticação de conhecimento-zero nem proteção contra um servidor de autenticação malicioso.

Não são introduzidas primitivas ou dependências criptográficas. A alteração não muda o formato do cofre nem o schema SQL. A CSP continua same-origin e não recebe origens adicionais.

## Verificação e estado

**Correção de configuração local (2026-10-20):** `appsettings.Development.json` seleciona `Vault:ReplicaSource=Store`, para que a réplica lida após o login seja a mesma persistência SQL usada pela inicialização autenticada do cabeçalho. Sem esta opção, a app lia apenas `replica/vault.json`, enquanto a inicialização SQL estava desativada; isso causava a página de desbloqueio e o 503 reportados. Produção mantém a seleção explícita do operador. É necessário reiniciar a aplicação para a configuração entrar em vigor. O fluxo real com a base do utilizador não foi executado.

O código e os testes comprovam a criação/desbloqueio do cabeçalho no cliente, validação do pedido de inicialização, recusa de dados anteriores, idempotência e concorrência do store. O fluxo completo de browser com conta sintética, TOTP, gravação de registo, logout, novo login e lock por expiração ainda não foi observado num browser E2E, pelo que não é declarado pronto para produção.

`dotnet build PocketVault.slnx --configuration Release -m:1` passou sem avisos/erros. Testes do cliente passaram 43/43. SQL LocalDB descartável passou os quatro testes do cabeçalho; Web Integration passou 243/243; integração desktop passou 393 testes e ignorou 4 testes de clipboard real por opt-in. A primeira execução integral teve uma falha transitória em `IdleAnimationTests.WithAnimationsOffTheSpinnerIsDrawnStill` (1254/1255), mas a execução isolada passou e a segunda execução integral passou todos os projetos: ClipboardGuard 12/12, Integration 393/4 ignorados, UnitTests 1255/1255 e Web Integration 243/243. Consultar `docs/current-status.md` para os comandos e limitações.

Após adicionar um teste HTTP de recusa anónima e antiforgery, o grupo focado passou 2/2 e Web Integration passou 244/244. A suite integral não foi repetida após esta alteração exclusivamente de testes.
