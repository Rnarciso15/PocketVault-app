# Levantamento — registo, e-mail, recuperação e kit (estado do código a 2026-12-08)

- **Âmbito:** só leitura. Base: ramo `integracao-ux-2026-12-05` (`bb2f3d35`). Nenhum código de produção, configuração ou migração foi alterado.
- **Finalidade:** alimentar o [ADR-0105](decisions/ADR-0105-conta-simplificada-mfa-opcional-e-recuperacao-por-ligacao-2026-12-08.md) e o [plano por fases](conta-simplificada-plano-por-fases-2026-12-08.md).
- **Método:** leitura dos ficheiros indicados; nenhum teste foi executado nesta fase (a lista de testes existentes é só referência). Datas e números vêm do código/ADR citados.

## 1. Resumo em cinco frases

1. O registo Web tem **dois passos obrigatórios antes de existir conta** (e-mail+password+nome → Authenticator TOTP) e um terceiro depois (criar o cofre/password principal); o e-mail só é pedido **depois** de a conta existir.
2. O TOTP é **estruturalmente obrigatório**: o login por password, o registo de passkeys e a associação do Desktop exigem `HasTotp`.
3. O acesso Cloud/sync/extensão **já exige prova duradoura do e-mail**; o que falta é o utilizador ser levado a verificá-lo antes.
4. A recuperação de conta **por ligação já existe** (`/api/auth/password-reset/*`): token de uso único, só hash, fragmento do URL, resposta `202` neutra, sessões revogadas, sem tocar no cofre.
5. O kit do Desktop tem **dois passos** (gerar → guardar e reescrever o código completo + declaração); não há impressão; a Web ainda não tem kit (ADR-0103, proposto).

## 2. Web — registo (hoje)

| Passo | Ficheiro | O que faz |
|---|---|---|
| 1 | `src/PocketVault.Web/Auth/AccountAuthEndpoints.cs` `POST /api/auth/register/begin` | Valida nome/apelido (`AccountDisplayName`), calcula hash da password **antes** de olhar para convite/estado, cria registo pendente (10 min) e inicia inscrição TOTP. Devolve segredo/QR. Limite `auth` + antiforgery. |
| 2 | `AccountRegistrationService.BeginAsync` (`src/PocketVault.Web.Application/Auth/AccountRegistrationService.cs`) | Três modos: Owner (código de bootstrap), convite beta, académico público. E-mail já registado → **registo isca** (`Decoy`) com a mesma resposta (sem enumeração). |
| 3 | `POST /api/auth/register/confirm` → `TotpAccountService.ConfirmPendingRegistrationAsync` | Confirma o código TOTP, **cria a conta e a sessão**; limites por origem de contas por verificar (`UnverifiedRegistrationOriginLimiter`), alerta de pool (`UnverifiedPoolAlert`). |
| 4 | mesmo endpoint, depois da sessão | `AccountEmailService.RequestVerificationAsync`: só aqui se envia a ligação de verificação. |
| 5 | `Client/security/account-page.js`, `vault-page.js`, `Components/Pages/Vault.razor` | Criação do cabeçalho do cofre (password principal) no browser; ADR-0065 descreve a retoma de registos interrompidos. |

Pontos relevantes:

- Contas por verificar têm teto próprio (`MaxUnverifiedAccounts`, ADR-0091 adenda 2026-11-18) e limpeza (`UnverifiedAccountCleanup`, `SqlServerUnverifiedAccountStore`).
- Conta ativa com e-mail «verificado» herdado sem prova duradoura **não** conta como prova (ADR-0064 §3).
- ADR-0053 (fluxo simples escolhido pelo proprietário) e ADR-0055: a password da conta e a password principal do cofre são, por escolha anterior do proprietário, **a mesma** no fluxo simples. O servidor vê a password da conta por HTTPS (ADR-0064 §5); se coincidir com a principal, é vista. Isto pesa na análise de ameaças do ADR-0105.

## 3. Web — login, MFA e códigos de recuperação (hoje)

| Tema | Ficheiro | Estado |
|---|---|---|
| Login por password | `AccountPasswordService.BeginAsync/VerifyAsync` | Devolve **sempre** um `challengeId` (desafio isca para password errada/inexistente; hash fictício `_dummyHash`; atraso crescente por e-mail `PasswordFailureDelay`). `hasModernCredentials` exige `PasswordHash` **e** `HasTotp`. |
| Segundo passo | `POST /api/auth/login/totp`, `/login/recovery` | Só aqui se cria sessão. TOTP com bloqueio (`TotpPolicy.LockDuration`, 429 + `Retry-After`), guarda por origem (`TotpOriginGuard`). |
| Códigos de recuperação | `AccountRecoveryCodeService` (8 códigos, hash), `POST /api/auth/recovery-codes` | Emissão exige TOTP válido. Servem para o login e para o pedido de alteração de e-mail. |
| Passkeys | `PasskeyService.BeginRegistrationAsync` | Exige `PasswordHash` + `HasTotp`; a passkey é **adicional**, não substitui TOTP no registo. |
| Inscrição TOTP depois do registo | `POST /api/auth/totp/enroll/begin|confirm`, `account-page.js` | Existe para contas antigas sem TOTP (`legacy/upgrade`). |
| Alteração de e-mail | `POST /api/auth/email/change/request|confirm`, `AccountEmailService` | Exige password atual **e** TOTP **ou** código de recuperação; ligação vai ao **novo** endereço; aviso `AddressChangeRequested` ao antigo e `AddressChanged` depois; revoga acessos. |
| Eliminação de conta | `POST /api/auth/account/delete` | Fora do âmbito do ADR-0105, mas usa o mesmo degrau de autenticação. |
| Administração | ADR-0049 | Identidade própria com MFA obrigatório — **fora do âmbito** e inalterada. |

Superfície que assume `HasTotp` (grep `HasTotp` em `src`): `AccountPasswordService.cs:50`, `AccountRegistrationService.cs:96`, `PasskeyService.cs:26`, `AccountAuthEndpoints.cs:66` (devolve `hasTotp` ao cliente), `AccountCredentialContracts.cs`, `AdminCustomerEndpoints.cs`. É a lista de pontos a rever para tornar o MFA opcional.

## 4. Web — e-mail e reposição de password (hoje)

| Peça | Ficheiro | Comportamento |
|---|---|---|
| Serviço | `Web.Application/Auth/AccountEmailService.cs` | Tokens de 32 bytes aleatórios (base64url, 43 chars), **só SHA-256 guardado**, `purpose` ∈ `verify`/`reset`/`change-email`. Verificação e alteração: 30 min; reposição: `ResetTokenLifetime` (5–30 min, por omissão 30; `AccountEmailOptions`). |
| Pedido de reposição | `POST /api/auth/password-reset/request` | Antiforgery, limite de taxa, `AccountRequestThrottle.TryAcquirePasswordReset` (silencioso, mesmo `202`). O pedido só valida e **enfileira** (`IAccountPasswordResetRequestQueue`); a consulta da conta e a emissão ocorrem no worker, para igualar a latência (mitigação documentada em `docs/account-recovery-vault-isolation-2026-11-05.md`; ensaio `AccountPasswordResetTimingTests`). |
| Elegibilidade | `RequestPasswordResetCoreAsync` | Conta com password **e prova duradoura atual do e-mail** (`HasCurrentEmailProofAsync`). Senão, nada acontece, sem sinal. |
| Conclusão | `POST /api/auth/password-reset/complete`, `ApplyEmailTokenOnceAsync` (`SqlServerAuthStore.Email.cs`) | Transação `Serializable`: conta ativa + e-mail do emissor + `password_hash` esperado + prova atual; token por consumir/não expirado; muda `password_hash`; `AccountAccessRevocation.RevokeAsync` revoga sessões Web, dispositivos, clientes Desktop, tokens/grants de extensão e desafios; aviso `PasswordChanged` na outbox. **Não cria sessão**, **não toca** em `vault_headers`/envelopes/TOTP/passkeys/códigos (regressão SQL documentada). |
| Verificação | `POST /api/auth/email/verify`, `/verification/resend` | Reenvio só por sessão (corpo ignorado, sem oráculo), limite por conta + arrefecimento de 1 min. |
| Entrega | `Web.Infrastructure/Email/SqlServerEmailOutbox.cs`, `TransactionalEmailWorker.cs`, `PocketVaultEmailCopy` | Outbox SQL, payload protegido por Data Protection; `Email__DeliveryEnabled=true` em produção segundo o proprietário; avisos «best-effort» (`TryInsertNoticeAsync`) para a fila cheia não bloquear revogações. |
| Cloud | `Web/Auth/CloudAccessAuthorization.cs` (4 pontos), `AccountAuthenticationMiddleware.cs`, extensão e Desktop | Prova atual do e-mail **já é requisito** de Cloud/sync/extensão. |

Texto/UX: `Client/security/account-password-recovery.js`, páginas `/account/password-reset` e `/en/account/password-reset`, `/account/recovery` (alteração de e-mail e verificação). Copy: `PocketVaultEmailCopy` + `LocalizedEmailCatalogTests`.

## 5. Desktop — kit de recuperação (hoje)

| Peça | Ficheiro | Notas |
|---|---|---|
| Formato | `Core/Recovery/RecoveryKitCodec.cs`, `RecoveryKitContracts.cs`, ADR-0057 | PVKR1, código em `PVKR1-XXXX-…`, migração de esquema 4 com cópia prévia. **Não muda** neste trabalho. |
| Serviço | `Application/Recovery/RecoveryKitService.cs` | `BeginPreparationAsync` → `ConfirmPreparationAsync(preparation, session/access, confirmation, currentPassword)`; `ConfirmationMatches(...)` compara o código reescrito; `VerifyActiveKitAsync`; recuperação com `VaultRecoverySession`. |
| ViewModel | `App/Presentation/RecoveryKitViewModel.cs` | Comandos `PrepareCommand` (pede a password principal), `SaveToFileCommand`, `ConfirmCommand` (exige `Confirmation` + `Acknowledged` + password), `VerifyCommand`, `BeginRecovery/CompleteRecovery/ConfirmRecovery`. |
| Vistas | `App/Views/RecoveryKitSetupView.xaml` («Passo 1 de 2 — Gerar o kit», «Passo 2 de 2 — Guardar e confirmar»), `RecoveryKitView.xaml`, `LockedView.xaml`, `SecurityView.xaml` | Guardar em ficheiro com leitura de volta (`IRecoveryKitFileSaver`, `RecoveryKitFile.cs`); texto do ficheiro já sugere «imprime-o». **Não há botão de impressão.** «Bloquear o cofre e fazer isto mais tarde» existe. |
| Obrigatoriedade | `RecoveryKitMandatoryTests`, `IRecoveryKitRequirementStore` | Cofre novo exige kit. |
| Assistente inicial | `Views/OnboardingWindow.xaml`, `Presentation/OnboardingViewModel.cs`, ADR-0062 | Guia de passos (ação/tempos/logótipos/resumo); o kit é uma vista própria, não um passo do guia. |

## 6. Web — kit (proposto, não implementado)

ADR-0103 (proposto) e `experiments/PocketVault.WebRecoveryKitPoc` (PoC, 12/12 testes segundo a nota da sessão filha): kit PVKR v1 reutilizado, nova geração de cabeçalho só-acrescentar, prova de posse do kit por token HKDF, reescrita integral obrigatória. Não implementa o ecrã único do Desktop; ver a articulação no ADR-0105.

## 7. Testes existentes relevantes (referência — não executados nesta fase)

- Web e-mail/reset: `AccountEmailServiceTests`, `AccountPasswordResetTimingTests`, `AccountEmailProofPolicyTests`, `Phase5AccountEmailAtomicityTests`, `Phase5EmailOutboxTests`, `EmailOutboxQuotaTests`, `SqlServerRuntimeAuthEmailTests`, `EmailVerifiedMigrationCompatibilityTests`, `AccountAuthenticationRevocationRaceTests`, `AccountRateLimitIsolationTests`, `LocalizedEmailCatalogTests`.
- Web registo/login: `AcademicPublicRegistrationTests`, `AcademicOnboardingHttpTests`, `AccountPasswordTotpRetryTests`, `DesktopRegistrationAccountSelectionTests`, `SqlServerAccountIdentityStoreTests`, `SqlServerWebAccountIdentityTests`, `SqlServerAuthStoreTests`.
- Cliente: `tests/client/account-enrollment.test.js`, `tests/client/account-password-recovery.test.js`.
- Desktop kit: `RecoveryKitServiceTests`, `RecoveryKitPresentationTests`, `RecoveryKitMandatoryTests`, `RecoveryKitCryptographyTests`, `RecoveryKitFormatTests`, `RecoveryKitKeyCodecTests`, `RecoveryKitRealCompositionTests`, `RecoveryKitPersistenceTests`, `RecoveryKitMigrationTests`, `RecoveryKitProcessConcurrencyTests`.

## 8. Lacunas observadas (input para o ADR)

1. Não há registo «e-mail primeiro» nem página «definir password depois da ligação».
2. Não há modelo de **MFA opcional**: «tem TOTP» é pré-condição de login, passkey e Desktop.
3. Não há **recuperação de MFA** por e-mail (ADR-0053 §7 exclui-a); hoje, perder TOTP **e** códigos exige suporte/processo manual (ADR-0065 (secção de contas só com Google) refere «reinscrição do TOTP» com prova duradoura, sem fluxo implementado).
4. O aviso ao e-mail antigo existe para **alteração** de e-mail, não para reposição de password nem para ativação/remoção de MFA.
5. Sem passo de impressão no kit Desktop; confirmação por reescrita completa (comprida) e três controlos (código, declaração, password).
6. A cópia da UI atual diz «Entra na conta com a password e o Authenticator…» (`account-page.js:64`) e a inscrição TOTP está no registo — vai mudar em conjunto.
