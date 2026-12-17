# Auditoria — recuperação da conta e isolamento do cofre

**Data:** 2026-11-05 · **Âmbito:** leitura de código e testes locais sintéticos na worktree email-security-consolidation; hardening temporal e regressões executados nesta fase. A implementação não acedeu a produção, não alterou o alojamento, não executou migração operacional, publicação ou envio.

## Conclusão

A recuperação de identidade e o desbloqueio criptográfico permanecem separados. O percurso local de reposição de password da conta usa prova atual, token de uso único, antiforgery e limites; o pedido é admitido na outbox apenas quando a entrega SMTP está ativa, e a resposta HTTP mantém-se neutra sem criar sessão. MFA, passkeys e o ciphertext do cofre permanecem intactos, segundo regressões SQL sintéticas. Desktop mantém o kit local do ADR-0057; Data Protection protege apenas finalidades internas do host.

A mitigação assíncrona reduziu a separação observada nas distribuições locais de latência. Os resultados não demonstram igualdade temporal na rede, sob carga adversarial ou em produção. A password nova da conta continua a chegar ao Identity; se for igual à password principal, o mesmo texto chega ao servidor. Não se afirma não transmissão absoluta nem resistência temporal. A rota permanece apenas nesta worktree.

## Fronteiras verificadas

| Superfície | Evidência observada | Resultado |
|---|---|---|
| Web — password e MFA | `AccountPasswordService`, `AccountRecoveryCodeService` e `AccountAuthEndpoints`; recuperação MFA completa desafio da password e um código de uso único | Sessão de conta apenas; não chama o desbloqueio do cofre |
| Web — passkeys | `PasskeyService` e endpoints WebAuthn | Autentica a conta. O browser continua a pedir a password principal separadamente |
| Web — password principal | `vault-page.js`, `browser-unlock.js`, BrowserCore `browser-unlock.js` | Argon2id/unwrap acontecem no browser. A chave devolvida não é enviada no pedido de auth |
| Email e prova | `AccountEmailService`, `SqlServerAuthStore.Email.cs` | Prova atual consultada à parte da flag histórica; reset muda `password_hash` e revoga sessões, sem alterar tabelas do cofre |
| Data Protection | `DataProtectionTotpSecretProtector` usa `PocketVault.Web / AccountTotp / v2`; outbox usa `PocketVault.Web/TransactionalEmail/v1`; cookies/antiforgery usam finalidades do framework | Usos internos do host. Nenhuma finalidade ou consumidor usa chave/content do cofre |
| Cloud e Sync | `EncryptedVaultRecordEndpoints`, stores SQL de cabeçalhos/registos, `PocketVault.Sync` e tokens de dispositivo | Server devolve/persiste envelopes cifrados; token autoriza transporte. A cifra e decifragem continuam no cliente |
| Desktop — cofre | `RecoveryKitService`, `VaultRecoverySession` e Browser/Desktop crypto services | Kit PVKR é um meio criptográfico local, sem dependência de conta, Data Protection Web ou servidor |
| Desktop — associação da conta | `DesktopAccountProtocol`, `DesktopAccountAuthEndpoints`, `DesktopAccountAuthService` e `DesktopAccountGateway` | OAuth authorization code + PKCE concede apenas `account.profile account.device`; o consentimento limita-se ao perfil/associação. O bearer não autoriza cofres, ciphertext, sync ou licenças |
| Family | Código de catálogo comercial e memberships; sem endpoints de convite nem envelopes de partilha | Family pode existir no catálogo, mas acesso criptográfico familiar ainda não está implementado |

Não foi encontrado escrow, chave mestra administrativa nem rota silenciosa para substituir o cabeçalho existente. A associação/membership da conta não cria uma chave de conteúdo. O host Web ainda pode servir JavaScript malicioso numa sessão; a CSP não elimina este risco do modelo de ameaça.

## Correção e regressões

- `AccountEmailService` e a fronteira SQL exigem prova duradoura atual tanto ao emitir como ao consumir o token. `email_verified` histórico, sem prova atual, não autoriza o envio nem a alteração. A SQL limita emissões por conta e consome cada token uma vez, sob transação.
- Expiração configurável por `PocketVault:Auth:PasswordResetTokenLifetimeMinutes`, default 30 e intervalo aceite 5–30 minutos. Emissão: 3 por conta/hora na SQL; por origem, 5 pedidos/hora e 10 conclusões/hora; limite global por processo 300/hora para cada endpoint.
- `POST /api/auth/password-reset/request` dá a mesma resposta `202` para endereço inexistente, sem prova, elegível ou limitado por conta; a limitação por origem pode responder `429`. `POST /api/auth/password-reset/complete` usa antiforgery, limites e erros genéricos, não cria sessão e revoga acessos conforme o contrato existente.
- O pedido HTTP só valida e enfileira um item protegido por Data Protection; a consulta de conta/prova e emissão do token ocorrem no worker. A inserção é idêntica para endereços elegíveis, inexistentes e sem prova atual. Com `PocketVault:Email:DeliveryEnabled=false`, o adaptador não cria filas de reposição que o worker não consegue drenar, preservando a capacidade partilhada da outbox e a resposta neutra.
- A interface PT-PT/EN só recolhe email e password da conta. O token usa o fragmento do URL e é removido do histórico antes do pedido; a página não pede a password principal. A cópia informa que o cofre não é recuperado e recomenda credenciais distintas no fluxo legado.
- A regressão SQL compara cabeçalho, envelopes, registos e snapshots cifrados, estados/sync e contadores TOTP, passkeys e códigos de recuperação antes/depois do reset. Nenhum valor criptográfico ou fator MFA foi alterado.
- CSP permanece inalterada; as rotas/pedidos aplicáveis usam `no-store`; não foram adicionados recursos externos.
- WebCryptoProof confirma que a recuperação MFA continua sem desbloquear o cofre. A revisão independente confirmou as fronteiras de token, CSRF, revogação e acesso ao cofre. Identificou ainda risco P2 de disponibilidade quando a entrega SMTP está desativada e pedidos se acumulam na outbox; a admissão foi bloqueada nesse estado e ganhou regressão SQL.

## Medição de latência

O ensaio `AccountPasswordResetTimingTests.Password_reset_request_distributions_are_recorded_for_synthetic_addresses` usou LocalDB privada SQL Server 17.0.4025.3, endereços `.invalid`, 10 aquecimentos e 120 amostras por ramo. A ordem das amostras foi aleatorizada. O ramo sem prova duradoura atual foi semeado com a flag histórica `email_verified=1`, mas sem linha de prova duradoura. Cada medição cobre serviço e inserção protegida na outbox; não inclui percurso HTTP/TLS nem envio SMTP. O analisador usa interpolação linear nos quantis (posição `(n−1)·p`) e cálculo de Cliff's delta por pares; os resultados podem variar entre execuções/hosts. Os dados por amostra, sem endereços, estão em [before.csv](academic/evidence/account-recovery-timing-2026-11-05/before.csv) e [after.csv](academic/evidence/account-recovery-timing-2026-11-05/after.csv); o analisador reproduzível é [Analyze-AccountPasswordResetTiming.ps1](../scripts/testing/Analyze-AccountPasswordResetTiming.ps1).

| Distribuição | Elegível, antes | Sem prova atual, antes | Inexistente, antes | Elegível, depois | Sem prova atual, depois | Inexistente, depois |
|---|---:|---:|---:|---:|---:|---:|
| n | 120 | 120 | 120 | 120 | 120 | 120 |
| Mediana (µs) | 13 875,5 | 7 972,5 | 3 920 | 5 389,5 | 5 296,5 | 5 371 |
| P95 (µs) | 117 950,1 | 82 909,6 | 68 357,3 | 75 585,15 | 75 204,75 | 75 330,25 |
| IQR (µs) | 82 499,25 | 5 401,5 | 623,5 | 691 | 935 | 672 |

Cliff’s delta antes: elegível>sem prova `0,6479`, elegível>inexistente `0,8732`, sem prova>inexistente `0,7586`. Depois: `0,0454`, `0,0344` e `−0,0074`. Antes, o pedido síncrono consultava identidade/prova e fazia trabalho SQL diferente por ramo. Depois, os três ramos fizeram a mesma admissão assíncrona. Não foram acrescentados atrasos artificiais, CPU ou consultas fictícias. O P95 continua perto de 75 ms nos três grupos e varia com escalonamento/carga; as amostras não provam equivalência, resistência a medições remotas ou comportamento sob ataque distribuído.

## Testes executados nesta fase

Restore e build Release `-m:1`: passaram, 0 avisos/0 erros. A suite .NET integral passou 2 685 testes e ignorou 10: ClipboardGuard 12/12; Integration 427/431 (4 skips de clipboard real); Unit 1 522/1 522; Web Integration SQL 679/679; WebBackup 45/51 (6 skips opt-in). `node --test tests/client/*.test.js` passou 177/177; `npm test --prefix experiments/PocketVault.WebCryptoProof` concluiu todas as verificações com exit code 0. Regressões focadas de reset/outbox em LocalDB passaram 5/5; o ensaio temporal depois da alteração passou 1/1. Os testes CSP, Auth/Email, MFA/Passkeys e revogação estão incluídos nos 679 Web Integration. `git diff --check` foi executado após a atualização documental e não reportou whitespace errors.

A fixture LocalDB integral foi criada por `Prepare-DisposableLocalDb.ps1`; antes do DDL, o manifesto e a consulta confirmaram owner/processo atuais, instância LocalDB privada e só as quatro bases de sistema. As fixtures descartaram as bases de teste; os manifestos e CSVs sintéticos foram preservados como evidência local. Nenhum envio SMTP, conta, mailbox, alteração de alojamento, migração operacional ou formato criptográfico foi usado.

## Pendências e risco

1. A diferença temporal medida caiu substancialmente após passar a admissão assíncrona. Residual: P95 variável e medição só local serviço+SQL; rede, distribuição adversarial, carga e comportamento de produção não foram ensaiados. A disponibilidade está protegida contra acúmulo de pedidos de reset enquanto SMTP está desligado; a outbox permanece limitada e partilhada.
2. Como a nova password da conta é enviada ao Identity, a reutilização da password principal envia esse mesmo texto ao servidor. A UI avisa e não pede a password principal para a reposição; sem PAKE/OPAQUE ou alteração de protocolo fora do âmbito, não alegar não receção absoluta. A garantia de igualdade nos fluxos legados também não está demonstrada.
3. O DOM/acessibilidade desktop local mostrou título, campo rotulado, botão, estado `aria-live` e ligações PT/EN, sem erro de página. A captura visual nativa foi interrompida pelo controlo de segurança do Computer Use; não houve screenshot, validação visual mobile, teclado manual nem leitor de ecrã. Node e Web Integration passaram, mas não substituem estes ensaios.
4. Não houve configuração SMTP/MonsterASP, envio real, validação DNS/ACL/persistência do key ring ou publicação. A rota existe apenas na worktree.
5. Family não tem convites/envelopes criptográficos. Qualquer partilha ou recuperação que substitua chave exige desenho e compatibilidade explícitos.
6. A perda da password principal e de todos os meios criptográficos legítimos pode tornar o conteúdo definitivamente irrecuperável; suporte, email, MFA, administrador e key ring não o restauram.

Ver [ADR-0064](decisions/ADR-0064-account-recovery-and-vault-crypto-isolation.md), [invariantes de segurança](security-invariants.md) e [instruções do kit](vault-recovery-kit.md).
