# Runbook de ativação do email — beta público (2026-11-11)

Âmbito: ativar o email transacional (SMTP da MonsterASP, [ADR-0069](decisions/ADR-0069-decisoes-de-lancamento-2026-11-11.md) #4) no beta público. **Este documento não executa nada**: cada passo é do proprietário (P) ou preparado pelo agente (A) e exige confirmação expressa. Variáveis só por **nome**; nenhum valor, password ou chave aparece aqui nem em logs. Detalhe do transporte e do key ring em [transactional-email-monsterasp.md](transactional-email-monsterasp.md); validação do código em [email-integration-validation-2026-11-10.md](email-integration-validation-2026-11-10.md).

## 1. Ordem de ativação (não saltar passos)

| # | Passo | Resp. | Critério para avançar |
|---|---|---|---|
| 1 | Backup de base e do key ring ([backup-recovery-evidence-template.md](backup-recovery-evidence-template.md)) | P | Template preenchido; restauro verificado |
| 2 | Migrations explícitas por ordem (ver [checklist de implantação](monsterasp-deployment-checklist-2026-11-11.md)) | P | `web_schema_migrations` e preflight verdes |
| 3 | Key ring em `private/keys`, fora do `wwwroot`, com ACL mínima | P | Arranque em Production passa a prova de criar/ler/apagar e o marcador protege/desprotege |
| 4 | Variáveis de ambiente do SMTP e `PocketVault__Email__DeliveryEnabled=false` | P | Readiness verde; **nada** é enviado |
| 5 | DNS: SPF, DKIM, DMARC do domínio remetente | P | Registos publicados e verificados (secção 3) |
| 6 | Teste de entrega com um destinatário autorizado (secção 4) | P com A | Cabeçalhos com SPF/DKIM/DMARC `pass` |
| 7 | Backfill das provas de email das contas existentes (secção 5) | P | Contas existentes recuperam acesso sem depender de SMTP não testado |
| 8 | `PocketVault__Email__DeliveryEnabled=true` e monitorização da fila (secção 7) | P | Fila drena; sem crescimento sustentado |
| 9 | Abrir o registo público | P | Só depois de 1–8 |

**Atualização 2026-11-24:** em Production o arranque falha (só com nomes de opções) se as variáveis SMTP faltarem ou forem inválidas, e também se o registo público estiver aberto com `DeliveryEnabled=false`; durante os passos 4–7 manter `PocketVault__Academic__PublicRegistrationEnabled=false`. Lista completa em [matriz de variáveis](operations/matriz-variaveis-producao-2026-11-24.md).

Reversão a qualquer momento: `DeliveryEnabled=false` (a fila deixa de ser drenada; pedidos anónimos de reposição deixam de ser admitidos, a resposta pública continua neutra). Nunca apagar nem substituir o key ring.

## 2. Variáveis de ambiente (nomes)

Definidas no painel do host (nunca em `appsettings`, repositório, scripts versionados ou logs). Marcar com «segredo» as que o são:

| Nome | Notas |
|---|---|
| `PocketVault__Email__Host`, `__Port`, `__Username`, `__From`, `__ReplyTo` | Remetente e utilizador SMTP têm de coincidir; transporte só `mail2516.mailasp.net:587` com STARTTLS obrigatório |
| `PocketVault__Email__Password` | **segredo**; operação separada das restantes |
| `PocketVault__Email__DeliveryEnabled` | `false` até ao passo 8 |
| `PocketVault__Email__PublicOrigin` | `https://pocketvault.pt` (links nos emails; o código recusa outra origem) |
| `PocketVault__DataProtection__KeysPath` | `../private/keys`; em Production o arranque recusa ausente ou dentro de `wwwroot` |
| `ConnectionStrings__PocketVaultAuth` | **segredo**; identidade de runtime com privilégios mínimos |
| `ConnectionStrings__PocketVaultAuthMigration` | **segredo**; só durante `--migrate-schema`, depois removida |
| `PocketVault__Auth__OwnerBootstrapCode`, `PocketVault__Auth__OwnerBootstrapCodeExpiresUtc` | **segredo**; só para o primeiro Owner |
| `PocketVault__ForwardedHeaders__KnownProxies__0…`, `PocketVault__ForwardedHeaders__KnownNetworks__0…` | Só atrás de proxy (secção 6); ausentes por omissão |
| `PocketVault__RateLimits__*` | Opcional; ver abaixo |

Limites de pedidos (T18). Por omissão não é preciso configurar nada; os valores só se ajustam se a monitorização o justificar. Valores inválidos impedem o arranque (nunca são ignorados).

| Nome (`PocketVault__RateLimits__…`) | Omissão | Efeito |
|---|---|---|
| `AuthGlobalPerMinute` | 1200 | Último recurso do conjunto «auth» (o limite por origem é 20/min e não é configurável) |
| `VaultReadsGlobalPerMinute`, `VaultWritesGlobalPerMinute` | 6000 | Último recurso de leituras/escritas do cofre (por conta+origem: 30/min) |
| `PasswordResetRequestGlobalPerHour`, `PasswordResetCompleteGlobalPerHour` | 3000 | Último recurso da reposição de password (por origem: 5/h e 10/h) |
| `PasswordResetRequestPerEmailPerHour` | 3 | Pedidos de reposição aceites por endereço de email (qualquer origem); o excedente é descartado em silêncio com a mesma resposta 202 |
| `VerificationResendPerAccountPerHour` | 3 | Reenvios de verificação por conta; excedente descartado com o mesmo 202 |

Um pedido limitado por origem ou pelo teto global recebe 429 com `Retry-After`. Os limites por endereço de email nunca devolvem 429: respondem 202 igual para existir ou não a conta (sem oráculo de enumeração) e o email não é guardado em claro (HMAC com chave de processo).

## 3. DNS: SPF, DKIM, DMARC

Fonte dos valores: painel de email do host (nunca copiar chaves privadas para o repositório). O que verificar:

1. **SPF** — registo TXT do domínio remetente a autorizar o servidor de saída da MonsterASP (`include:` indicado pelo painel). Um único registo SPF por domínio; terminar em `~all` ou `-all`.
2. **DKIM** — selector indicado pelo painel publicado como TXT/CNAME; a assinatura da mensagem de teste tem de validar (`dkim=pass`, domínio alinhado com o `From`).
3. **DMARC** — registo `_dmarc` com política explícita. Para o arranque: `p=none` com `rua=` para um endereço que o proprietário lê, durante pelo menos uma semana de tráfego real; subir para `quarantine` e depois `reject` só com relatórios limpos. O ensaio anterior não alterou a política DMARC existente; manter esse cuidado.
4. Alinhamento: `From` = `notifications@pocketvault.pt` = utilizador SMTP; `Reply-To` = `support@pocketvault.pt`.

## 4. Teste de entrega (destinatário autorizado)

1. Com `DeliveryEnabled=false` confirmar que a leitura efetiva da configuração está certa (readiness) e que `private/keys` persiste após recycle.
2. Ativar a entrega **apenas** durante o teste. Destinatário explicitamente autorizado, conta sintética, sem dados pessoais ou conteúdo de cofre.
3. Disparar um email real do fluxo (verificação de email de uma conta de ensaio).
4. Na mensagem recebida, abrir os cabeçalhos originais: `spf=pass`, `dkim=pass`, `dmarc=pass`; STARTTLS no salto SMTP; `From`/`Reply-To` corretos; link para `https://pocketvault.pt/...`; logótipo CID presente; sem recursos externos.
5. Repor `DeliveryEnabled` para o valor acordado. Guardar a evidência (cabeçalhos com endereços anonimizados) no template de evidência. **Não verificado até hoje:** nenhum envio real foi feito.

## 5. Backfill das provas de email

Contexto: a migração `20261104_account_email_verification_contract` repõe o DEFAULT de `email_verified` a 0 **sem backfill** e `account_email_proofs` não é preenchida. O middleware devolve 403 a sessões sem prova atual (exceto verificar, reenviar, alterar email e terminar sessão). Contas existentes com `email_verified=1` herdado ficam sem cofre/sync até verificarem o email.

Opções, a decidir pelo proprietário **antes** de abrir (nenhuma está implementada como script):

- **A (recomendada):** só ativar o beta público depois de o SMTP estar testado (passo 6) e pedir às contas existentes que confirmem o email pelo botão de reenvio. Sem contas reais ainda, esta é a opção natural.
- **B:** backfill administrativo explícito, com o proprietário a assumir que o email dessas contas é de confiança: uma operação única, com backup prévio, que insere uma linha em `account_email_proofs` por conta elegível (método `verify`) e que **não** é um fluxo da aplicação. Exige script revisto, ensaio em cópia e registo do número de contas afetadas. Nunca inferir prova a partir da flag `email_verified` sem esta decisão.

## 6. ForwardedHeaders e IP real

- **MonsterASP / IIS in-process (decisão ADR-0069 #1):** o IP real do cliente chega em `RemoteIpAddress`; **não configurar** `ForwardedHeaders`. Sem configuração o código ignora `X-Forwarded-*`, o que impede forjar o IP para escapar aos limites.
- **Atrás de proxy ou CDN (por exemplo Cloudflare, se o proprietário o escolher):** declarar explicitamente os proxies de confiança com `PocketVault__ForwardedHeaders__KnownProxies__0`, `__1`… (endereços) e/ou `KnownNetworks__0`… (CIDR). Só então `X-Forwarded-For`/`-Proto` são aplicados, e apenas a pedidos vindos desses pares e só o último salto. Uma entrada inválida impede o arranque. Confirmar depois, com dois clientes de IPs distintos, que cada um tem o seu balde de limites.
- Os limites agrupam IPv6 por prefixo /64 e partilham um balde «unknown» se o servidor não fornecer endereço remoto (não esperado em IIS in-process).

## 7. Monitorização da fila (sem expor conteúdo)

A fila tem capacidade de 1000 mensagens pendentes ou em processamento, repartida logicamente: pedidos **anónimos** de reposição ocupam no máximo 500; as outras 500 são reserva de emails de segurança autenticada (verificação, alteração de email/password). Com a fila cheia: pedidos anónimos são descartados (resposta 202 igual), os avisos de segurança que acompanham revogações são best-effort (a alteração conclui-se sem o aviso) e a ligação de verificação/alteração falha de forma limpa. O despacho dá prioridade aos emails de segurança.

Métricas (`PocketVault.Email.Outbox`): `email.outbox.transitions` (por estado), `email.outbox.age`, `email.outbox.dropped` (etiquetas `lane` = `anonymous-reset` ou `security-notice`, `reason` = `capacity` ou `lock`). Alertar se `dropped` crescer ou se a idade da fila ultrapassar alguns minutos com SMTP configurado: indica SMTP degradado, inundação de pedidos ou lock de capacidade indisponível.

## 8. O que este runbook não prova

Não houve envio SMTP real, DNS real, ACL real do key ring no MonsterASP nem carga real. Tudo acima é procedimento a executar e a evidenciar pelo proprietário.
