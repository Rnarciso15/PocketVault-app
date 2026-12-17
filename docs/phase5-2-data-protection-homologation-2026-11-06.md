# Fase 5.2 — Homologação operacional de Data Protection

**Data/estado:** 2026-11-06. Alterações e validações locais concluídas na worktree `email-security-consolidation`; sem commit, merge, rebase, push, publicação, migrações operacionais ou alterações no MonsterASP.

## Resultado técnico

Foi confirmada uma lacuna em `DataProtectionKeyRing.EnsurePersistentDirectory`: depois de `ResolvePath` aceitar `../private/keys`, a folha podia ser substituída por uma junction para `wwwroot` antes de o provider ser configurado. A regressão nova falhou primeiro com «No exception was thrown». O código agora volta a canonizar e comparar o caminho com `wwwroot` antes e depois de criar a pasta; o método devolve o caminho físico verificado, que é passado ao `PersistKeysToFileSystem`.

A pasta pai continua a ter de existir. A aplicação lê os XML existentes e faz uma prova temporária de leitura, escrita, flush e eliminação. A limpeza não substitui a exceção principal se uma operação anterior falhar; falha de limpeza após um probe bem-sucedido também interrompe o arranque. `VerifyProvider` continua a executar um round-trip antes de a aplicação começar a servir tráfego.

Esta verificação reduz o risco de configuração por junction/alias, mas não elimina a janela entre a última validação do caminho e as operações posteriores do provider se outro principal privilegiado puder alterar a árvore. O controlo operacional necessário é impedir escrita concorrente no diretório pelo ACL da identidade do site. Não se afirma resistência absoluta a alterações concorrentes do sistema de ficheiros.

Os testes locais cobrem namespaces Windows, alias com ponto final, junction válida/dangling, substituição da folha por junction pública, ausência do pai privado e falhas de leitura/escrita sob a identidade de teste. O código resolve links existentes com `ResolveLinkTarget` e rejeita reparse points que não consiga resolver; não foi executado um teste separado com symlink NTFS real nesta fase, pelo que esse caso permanece revisto no código, não demonstrado por teste.

## Continuidade, perda e restauro sintético

O novo teste inicia processos .NET independentes com `ApplicationName=PocketVault.Web`: usa o `TicketDataFormat` real de cookie, `DataProtectionTotpSecretProtector` v2 e o purpose exato `PocketVault.Web/TransactionalEmail/v1` usado pela outbox. Um segundo processo descodifica os três artefactos sintéticos com o mesmo key ring; um key ring substituto vazio falha nos três. A cópia dos XML para uma pasta de backup sintética e a reposição integral dos ficheiros permitem descodificá-los novamente. Os ficheiros temporários são eliminados pelo teste.

Separadamente, a integração SQL instancia `SqlServerEmailOutbox` e descodifica uma mensagem persistida depois de recriar o provider. Estes resultados demonstram continuidade local com os mesmos ficheiros e nome de aplicação, incluindo processos independentes para cookie, TOTP e purpose da outbox. Não provam a identidade/ACL, recycle, deployment ou restauro do MonsterASP. Substituir ou perder o key ring pode tornar cookies, segredos TOTP e payloads anteriores irrecuperáveis; uma pasta vazia gera chaves novas e não reconstitui as antigas.

Data Protection permanece exclusivamente interna à aplicação. Não recebe nem protege password principal, chaves do cofre, envelopes criptográficos ou conteúdo decifrado. ADR-0064, formatos do cofre, migrações e grants não foram alterados.

## Alojamento MonsterASP: evidência e pendências

A documentação oficial do MonsterASP, atualizada em 2026-11-02, descreve uma pasta `private` junto de `wwwroot`, fora do acesso HTTP, acessível pela identidade própria de cada website e preservada durante deployment. Recomenda o key ring em `../private/keys` e explica que os XML ficam em texto simples sem DPAPI. A documentação de backups indica cópia diária, 14 dias de retenção, inclusão de diretórios privados e restauro de ficheiros por pedido ao suporte. A orientação ASP.NET Core da Microsoft requer restringir leitura, escrita e criação à identidade da aplicação. Isto é evidência documental do fornecedor, não validação da conta PocketVault.

A tentativa de inspeção read-only no Chrome foi terminada pelo bloqueio do mecanismo Computer Use, que não conseguiu identificar com confiança o URL atual da janela. Não foi contornado esse bloqueio. Assim, continuam **pendentes** a identidade efetiva do application pool, ACL resultante em `private/keys`, confirmação visual da árvore do website, persistência real após recycle/deployment, e capacidade/tempo de restauro desta conta. O proprietário tinha reportado anteriormente que `private` existe e `private/keys` não; nesta fase não foi confirmado no painel.

O provider de ficheiros não cifra os XML automaticamente. A confidencialidade depende da ACL, isolamento do website e cópias de segurança cifradas, controladas separadamente. No servidor, conceder à identidade efetiva do application pool apenas permissões equivalentes a **Modify** na pasta e conteúdo: ler/listar XML, criar/escrever e apagar ficheiros. Não conceder `Full Control`, `Everyone`, utilizadores anónimos ou outros sites. ACL local simulada não prova os direitos efetivos do host.

## SQL runtime e migrações

A suite Web Integration completa usou nova instância LocalDB `PocketVaultEmailProof_<guid>` e manifesto de isolamento exigido pela fixture. O preparador verificou a instância LocalDB privada, o processo/proprietário e apenas `master`, `model`, `msdb` e `tempdb` antes de qualquer DDL de teste. Após a suite, a instância continha apenas essas quatro bases; foi removida somente a instância criada nesta execução. Os manifestos sintéticos permanecem na pasta temporária de auditoria. As sete instâncias LocalDB preexistentes não foram alteradas.

Os 691 testes Web Integration passaram, incluindo fixtures de readiness, grants runtime Auth/Email, permissões administrativas/DDL e separação da ligação explícita de migração. Não foram concedidos privilégios SQL fora das fixtures. A validação Auth/Email e outbox usou dados sintéticos e bases identificadas pela fixture.

## Validação executada

| Verificação | Resultado |
|---|---:|
| RED da regressão da junction substituída | 1 falha esperada: o código anterior aceitou o caminho público |
| `DataProtectionKeyRingTests` | 15/15 |
| `DataProtectionProcessContinuityTests` | 1/1 |
| Data Protection, restart e homologação (filtro combinado) | 19/19 |
| Web Integration completa, SQL-backed e LocalDB dedicada (reexecução final após a última alteração) | 691/691, 0 falhas, 0 ignorados; 18 min 21 s |
| UnitTests Release | 1 522/1 522 |
| `dotnet restore PocketVault.slnx` | passou; dependências atualizadas |
| Build Release sequencial `dotnet build PocketVault.slnx --configuration Release -m:1` | passou; 0 avisos, 0 erros |
| `git diff --check` | passou; sem erros, apenas avisos de normalização LF/CRLF do Git |

O conjunto Web Integration inclui regressões Auth/Email, outbox, TOTP, MFA/Passkeys, readiness e cabeçalhos/CSP. Não foram executados SMTP real, testes de cliente, Desktop ou WebCryptoProof, pois não foram alterados e a homologação desta fase centra-se no alojamento Data Protection.

## Procedimento operacional, critérios e rollback

Executar apenas após autorização operacional específica. Manter `PocketVault__Email__DeliveryEnabled=false` durante a validação do key ring.

1. No painel, confirmar que `wwwroot` é a raiz publicada e que `private` é a pasta privada adjacente. Confirmar a identidade efetiva do application pool e criar `private/keys` apenas se não existir.
2. Atribuir permissões equivalentes a **Modify** apenas à identidade do website em `private/keys` e conteúdo. Confirmar listagem/leitura, criação/escrita e eliminação; não alterar ACL de outras pastas nem usar identidades gerais.
3. Antes de qualquer reinício, fazer uma cópia independente, cifrada e de acesso restrito de todos os XML existentes. Nunca substituir nem apagar um key ring existente por uma pasta vazia. Registar o conjunto de ficheiros da cópia sem incluir conteúdo de chaves em tickets/logs.
4. Configurar `PocketVault__DataProtection__KeysPath=../private/keys`. Confirmar no arranque que a aplicação passa o probe de armazenamento e o round-trip do provider; readiness só deve ficar disponível depois dessas verificações e da validação SQL existente.
5. Num ambiente de homologação isolado, validar ticket/sessão, TOTP e payload de outbox protegidos antes e depois de recycle. Para recuperação, repor o conjunto completo de XML da cópia sintética, arrancar com a mesma versão/configuração de `ApplicationName`, e descodificar payload previamente protegido.
6. Aceitar a homologação apenas se a pasta persistir fora de `wwwroot`, a identidade real mantiver os acessos mínimos após recycle/deployment, nenhum XML for servido por HTTP, o mesmo conjunto de chaves descodificar payloads pré-restart e o restore sintético passar. Confirmar ainda o procedimento e prazo de restauro de backups do host para esta conta.

**Rollback:** se startup ou teste falhar, manter envio desativado, preservar a pasta e os XML atuais, recolher apenas logs sem segredos, e reverter a alteração de configuração/código enquanto mantém o caminho persistente do key ring. Se for necessário restaurar chaves, parar a aplicação e repor o conjunto completo de uma cópia conhecida antes do arranque. Uma cópia antiga pode não incluir chaves geradas depois dela; não restaurar até avaliar os dados protegidos desde essa cópia. Não voltar a armazenamento efémero, não apagar ficheiros para “forçar” geração de chaves e não enviar SMTP até a continuidade estar homologada.

## Recomendação

**NO-GO para ativar SMTP ou `DeliveryEnabled` no MonsterASP.** O código local e as regressões estão preparados, mas ACL/identidade, recycle/deployment e restore desta conta não foram observados. A homologação operacional permanece pendente dessas provas e de uma operação autorizada no painel.

Referências oficiais: [Data Protection keys MonsterASP](https://help.monsterasp.net/websites/configuration/data-protection-keys), [backups MonsterASP](https://help.monsterasp.net/websites/manage/backups), [variáveis de ambiente MonsterASP](https://help.monsterasp.net/websites/configuration/environment-variables), [configuração ASP.NET Core Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0).
