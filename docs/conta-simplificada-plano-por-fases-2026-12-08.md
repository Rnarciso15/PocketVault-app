# Plano por fases — conta simplificada (ADR-0105) e decisões do proprietário

- **Estado (2026-12-08):** ADR-0105 **aceite**; todas as decisões D-xx confirmadas pelo proprietário (as de ponta D-13, D-01, D-11, D-04 (24 h), D-18 e as restantes com a recomendação do plano, secção 4). **Fases 2, 3 e 4 condicionadas a uma revisão de segurança independente concluída antes de implementar; a Fase 1 pode avançar já.** Nada implementado. Nota de produto (AGENTS.md, 2026-12-02): planos e Família foram eliminados — onde este plano diz «Cloud paga/Família», ler «Cloud» (D-10: sem imposição no arranque).
- **Regras transversais:** migrações **só aditivas**, descritas em `SqlServerSchemaContract`/`LegacySchemaSteps` e executadas apenas por operação explícita com os gates de backup/restauro existentes; cada comportamento novo atrás de um **interruptor de configuração desligado por omissão**; sem alterar formato do cofre, KDF, envelopes, PVKR1 ou `vault_headers`; testes só com dados sintéticos; build sequencial `-m:1`; sem push/deploy; commit local só com autorização.
- **Cada fase fecha com:** testes da fase a verde, regressão «cofre intacto» onde toca na conta, atualização de `docs/current-status.md`, `docs/roadmap.md`, ADR afetados e diário académico.

## 1. Fases

### Fase 0 — Decisões e documentação (sem código) — concluída em 2026-12-08 para D-13, D-01, D-11, D-04, D-18
- Proprietário decide a secção 2 e aceita/rejeita o ADR-0105. Aplicar as emendas da secção 11 do ADR (texto) e reconciliar o esboço do ADR-0103 se necessário.
- **Saída:** ADR com estado «Aceite» e decisões D-xx fixadas. **Bloqueia** todas as outras.

### Fase 1 — Kit Desktop num só ecrã (independente da conta; menor risco) — **autorizada a avançar já (D-18)**
- **Muda:** `RecoveryKitSetupView.xaml` + `RecoveryKitViewModel` (um ecrã; verificação por grupos aleatórios; botão Imprimir opt-in se D-08 = sim); novo `IRecoveryKitPrinter` na App (adaptador WPF `PrintDialog`), nenhuma alteração em Core/Application/Infrastructure de criptografia.
- **Não muda:** PVKR1, `RecoveryKitService.ConfirmPreparationAsync` (a ativação continua a validar o kit no cofre), migração de esquema, obrigatoriedade, «Bloquear e fazer depois».
- **Testes:** `RecoveryKitPresentationTests` (ecrã único, estados de comando, grupos sorteados diferentes a cada tentativa, erro não revela o grupo certo), `RecoveryKitMandatoryTests` (sem regressão), novo teste do impressor com fake (documento só texto, sem escrever em disco, sem clipboard), `WpfDesignSystemAuditTests` (a11y/AutomationProperties), render WPF sintético. Execução: `dotnet test` dos projetos UnitTests/Wpf com `-m:1`.
- **Migração:** nenhuma. **Rollback:** reverter o commit; dados intactos.

### Fase 2 — Modelo de conta com 2.º fator opcional (servidor, sem mudar o registo) — **só depois da revisão de segurança independente**
- **Muda:** `AccountPasswordService` (conta sem TOTP ⇒ sessão direta; desafio isca preservado para inexistente/errada), `PasskeyService.BeginRegistrationAsync` (deixa de exigir `HasTotp`), `AccountRegistrationService.UpgradeLegacyAsync` (revisão), `AccountAuthEndpoints` (`hasTotp` → também `hasSecondFactor`), associação Desktop (`VerifyPasswordAsync`: 2.º fator **se existir**). Interruptor `PocketVault:Auth:OptionalSecondFactor` (desligado ⇒ comportamento atual).
- **Aditivo SQL:** opcional `accounts.second_factor_nudge_dismissed_utc`; sem alterar colunas existentes.
- **Testes novos:** matriz «login com/sem 2.º fator, interruptor on/off», `AccountPasswordTotpRetryTests` (sem regressão), teste temporal inexistente vs errada, `DesktopRegistrationAccountSelectionTests` (Desktop com e sem 2.º fator), `SqlServerAccountIdentityStoreTests`, regressão «contas existentes com TOTP continuam a exigi-lo».
- **Degraus de autenticação (step-up) para contas sem 2.º fator:** alteração de e-mail (password + ligação ao novo + aviso ao antigo; espera D-06), eliminação de conta (password + ligação ao e-mail atual), desativar 2.º fator (password + fator).

### Fase 3 — Registo «e-mail primeiro» — **só depois da revisão de segurança independente**
- **Aditivo SQL:** tabela `pending_email_registrations` (id, `email_normalized`, `password_hash`, `display_name`, `invite_hash?`, `mode`, `token_hash`, `expires_utc`, `created_utc`, `origin_hash`, `consumed_utc`; índices por e-mail e expiração; só hash do token). Gatilhos/limpeza por expiração. **Nenhuma coluna existente alterada.**
- **Novo:** `POST /api/auth/register/request` (202 neutro; fila `IAccountRegistrationRequestQueue`, worker igual ao da reposição), `POST /api/auth/register/verify` (cria conta ativa **com prova**, sem sessão), e-mails `RegistrationVerify` e `RegistrationAccountExists` em `PocketVaultEmailCopy` (PT-PT/EN) com `LocalizedEmailCatalogTests`; teto de registos pendentes (substitui `MaxUnverifiedAccounts` para novos), limite por origem/endereço. Endpoints antigos (`register/begin|confirm`) ficam **ativos** atrás do interruptor `PocketVault:Auth:EmailFirstRegistration`.
- **Cliente:** `Client/security/account-page.js` e `Vault.razor`: formulário simples; página «Verifica o e-mail»; página da ligação (POST sem efeitos antes de ação, D-03); retoma após login para criar a password principal (ADR-0065 §retoma de registo interrompido).
- **Testes novos:** idempotência/neutralidade (existente vs novo), tetos por corrida (`AccountRateLimitIsolationTests`), consumo atómico e uso único (concorrência), expiração, token só em hash na SQL, e-mail desligado ⇒ falha neutra visível, `AcademicPublicRegistrationTests`/convite/bootstrap sem regressão, distribuição temporal registo existente vs novo, teste cliente (`tests/client`), CSP (`SecurityHeadersTests`), regressão «cofre intacto».
- **Rollback:** desligar interruptor; a tabela nova fica vazia/ignorada.

### Fase 4 — Recuperação da conta e do 2.º fator — **só depois da revisão de segurança independente**
- **Muda:** textos «repõe a conta, não o cofre» na página e e-mail de reposição; avisos `PasswordChanged` incluindo, quando aplicável, o endereço anterior.
- **Aditivo SQL:** `account_second_factor_resets` (id, account_id, `requested_utc`, `effective_utc`, `status` {Pending,Cancelled,Completed}, `email_at_request`, `token_hash`, `cancel_token_hash`), só-acrescentar, sem apagar.
- **Novo:** `POST /api/auth/second-factor/recovery/request` (password da conta + ligação), `…/confirm` (agenda), `…/cancel` (ligação de cancelamento e por sessão), worker de conclusão (remove 2.º fator e revoga acessos só se `Pending` e prova atual), avisos a ambos os endereços, indicador de pedido pendente em sessão/login. Interruptor `PocketVault:Auth:SecondFactorRecovery`.
- **Se D-05 = sim:** `account_cloud_quarantine_until` (aditivo) após reposição em conta sem 2.º fator com cofre Cloud; guardas de leitura de cabeçalho/registos honram-no.
- **Testes novos:** e-mail comprometido não remove 2.º fator antes da espera; cancelamento a partir de sessão e ligação; pedido repetido não encurta a espera; revogação total (`AccountAuthenticationRevocationRaceTests` estendido); mensagens iguais existente/inexistente; regressão SQL «cofre, TOTP, passkeys e códigos antes/depois» (como a reposição); `Phase5AccountEmailAtomicityTests` para atomicidade; teste temporal.

### Fase 5 — Interface, textos e ajuda
- Registo/definições: aviso honesto sobre MFA (ADR §4.5), lembrete dispensável, página de estado do 2.º fator, copy PT-PT/EN (`pt-pt-language-quality`, `web-csp-security`), a11y.
- Help Center/Guia: atualizar artigos de conta/recuperação; roteiro manual `docs/…-roteiro-manual-…`.
- **Testes:** client tests, a11y/keyboard, `SecurityHeadersTests`, revisão visual (browser) com dados sintéticos.

### Fase 6 — Homologação e rollout (gates do proprietário)
- Ensaio ponta a ponta em LocalDB descartável (como a Fase 1.5 de auth), SMTP de teste, SPF/DKIM/DMARC verificados, `Email__DeliveryEnabled` ligado só por decisão, ensaio de migração aditiva contra cópia, plano de reversão, monitorização (tetos, fila, falhas de envio). **Sem** migração de produção nem ligar interruptores sem aprovação expressa.

## 2. Ordem e dependências

`0 → 1` (paralelizável com `2`) → `2 → 3 → 4 → 5 → 6`. A Fase 1 é independente e pode seguir logo que D-01/D-08/D-11 estejam decididas. A Fase 3 depende da 2 (a conta nova nasce sem 2.º fator). A Fase 4 depende da 2.

## 3. Riscos residuais (resumo; detalhe no ADR §4)

1. Contas sem 2.º fator: e-mail e password da conta passam a bastar para **descarregar texto cifrado**; a segurança do cofre passa a depender mais da força da password principal (e do KDF).
2. Pré-sequestro residual no registo (T5) se a ligação concluir sem exigir a password.
3. Recuperação do 2.º fator por e-mail é nova superfície; o atraso protege só se o dono vir os avisos (caixas partilhadas/abandonadas).
4. Reutilização da password da conta como principal (ADR-0053/0055): o servidor vê a da conta.
5. Dependência de SMTP externo (entrega, spam, SPF/DKIM) para **criar conta**: falha de e-mail = nenhuma conta nova.
6. Scanners de e-mail e prefetch (T10).
7. Impressão do kit (T16).
8. Tetos de registos pendentes podem ser esgotados por abuso (DoS suave).
9. Teste temporal prova só distribuições locais, não igualdade na rede (limite já assumido em `account-recovery-vault-isolation-2026-11-05.md`).

## 4. Decisões do proprietário (estado a 2026-12-08)

**Decididas pelo proprietário:** D-13 (aceitar o ADR-0105; Authenticator recomendado, não imposto), D-10 (sem imposição no arranque, reavaliar com dados), D-01 (opção a: verificação curta mas real), D-11 (3 de 13 grupos aleatórios no Desktop), D-04 (24 h), D-18 (Fase 1 já).

**Confirmadas pelo proprietário em 2026-12-08, com a recomendação do autor:** D-02 (não pedir a password ao concluir o registo), D-03 (botão/POST em vez de consumo automático), D-05 (quarentena de 24 h do texto cifrado após reposição sem 2.º fator), D-06 (espera de 24 h e cancelamento na alteração de e-mail sem 2.º fator), D-07 (ligação de registo válida 24 h), D-08 (impressão do kit opt-in com aviso), D-09 (aviso de login em novo dispositivo sem 2.º fator), D-12 (lista local de passwords comuns), D-14 (limites herdados da reposição), D-15 (SPF/DKIM/DMARC verificados antes de ligar o envio), D-16 (mesmas regras académica/convite/bootstrap), D-17 (desativar o 2.º fator com password + fator atual).

### Tabela completa

Recomendação do autor em **negrito**; todas as respostas ficam registadas no ADR-0105.

| Id | Decisão | Opções | Recomendação / impacto |
|---|---|---|---|
| **D-13** | Aceitar o ADR-0105 e **retirar o TOTP obrigatório** das contas novas e do invariante | Aceitar tudo / aceitar com MFA obrigatório para Cloud paga (D-10) / rejeitar | **Aceitar com D-10 em estudo.** É a decisão central: muda a promessa de segurança da conta |
| **D-10** | MFA obrigatório para quem tem Cloud paga ou Família? | Nunca / só Cloud paga e Família / sempre recomendado sem imposição | **Recomendação forte sem imposição no arranque; reavaliar com dados.** Impor para Família/partilha (ADR-0100) é defensável |
| **D-01** | Leitura de «sem prova de posse removida» no kit | (a) manter uma prova real mas curta; (b) retirar a prova (só declaração); (c) manter a prova do servidor do ADR-0103 | **(a).** O texto do pedido é ambíguo; assumi (a). Se a intenção era (b), a erosão é só da deteção de erros de cópia — o PocketVault perderia o aviso de «copiaste mal» |
| **D-11** | Critério da verificação curta e se é igual na Web (ADR-0103) | 3 de 13 grupos aleatórios / 2 de 13 / reescrita integral | **3 de 13 no Desktop (código lido de volta no ficheiro) e integral na Web.** 3/13 deteta ~23 % dos símbolos; o resto fica coberto pela leitura do ficheiro e por «Verificar kit» |
| **D-08** | Imprimir o kit no Desktop | Sim com aviso / não | **Sim, opt-in com aviso.** Risco: fila de impressão/impressoras de rede; o ficheiro de texto atual já sugere imprimir |
| **D-02** | A ligação de registo exige re-introduzir a password para concluir? | Sim / não | **Não no arranque** (menos atrito), com cópia «se não pediste isto, ignora»; **sim** se a Fase 5 mostrar pré-sequestro relevante. Ver ADR T5 |
| **D-03** | Consumo da ligação: botão «Confirmar» vs automático ao abrir | Botão / automático por script | **Botão ou POST sem efeitos prévios.** Evita scanners consumirem a ligação (T10); custa um clique |
| **D-07** | Validade da ligação de verificação do registo | 30 min / 24 h / 7 dias | **24 h.** Só prova a caixa; curta demais gera reenvios |
| **D-04** | Espera para recuperar o 2.º fator só por e-mail | 24 h / 72 h / 7 dias | **DECIDIDO pelo proprietário: 24 h.** Menos tempo para o dono reagir a um e-mail comprometido; compensado por avisos aos dois endereços e cancelamento |
| **D-05** | Quarentena do texto cifrado após reposição em conta sem 2.º fator com cofre Cloud | Sem / 24 h / 72 h | **24 h** só para quem tem cofre Cloud e sem MFA, com aviso. Reduz T6; custa um sync atrasado (o Desktop local continua a funcionar) |
| **D-06** | Alteração de e-mail em conta sem 2.º fator: espera + ligação de cancelamento ao antigo | Sem espera / 24 h | **24 h** com cancelamento. Mantém TOTP/código como hoje nas contas com MFA |
| **D-09** | Aviso por e-mail de login a partir de novo dispositivo em conta sem 2.º fator | Sim / não | **Sim**, best-effort, sem bloquear. Custa e-mails e quota |
| **D-12** | Lista local de passwords comuns na conta e no cofre | Sim / não | **Sim**, lista local embebida (sem serviço externo). Compensa parte da perda do MFA |
| **D-14** | Limites de taxa para os endpoints novos (por endereço/hora, por origem, teto de registos pendentes) | Herdar dos de reposição / definir novos | **Herdar** (5/h origem; 3/h endereço; teto a rever com ADR-0091) |
| **D-15** | Pré-condições de rollout do envio real de e-mail | SPF/DKIM/DMARC verificados e ensaio SMTP antes de ligar interruptores / ligar já | **Verificar primeiro.** Registo passa a depender do e-mail |
| **D-16** | Contas académicas/convite/bootstrap Owner no registo e-mail-primeiro | Mesmas regras / simplificar | **Mesmas regras** (só muda o passo do TOTP) |
| **D-17** | Contas existentes com TOTP podem desativá-lo sozinhas? | Sim com password + fator / não | **Sim**, com password + fator atual e aviso. É coerente com «opcional» |
| **D-18** | Ordem: Fase 1 (kit Desktop) já, ou depois da conta? | Já / depois | **Já.** Independente e de menor risco |

## 5. Estado a registar ao aceitar

Quando o proprietário decidir: preencher a coluna «Decisão» no ADR, atualizar `docs/current-status.md`/`roadmap.md`/`handoff.md`, ADR-0053/0064/0065 por emenda, e abrir as fases como trabalho separado (um commit local por fase, sem push).
