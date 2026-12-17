# Feedback simples, encaminhamento e convite — operação e privacidade (2026-11-24)

Decisão: [ADR-0098](decisions/ADR-0098-formulario-de-feedback-simples-encaminhamento-e-convite-2026-11-24.md). Estado: implementado localmente, **desligado por omissão**; migration escrita e nunca executada.

## Configuração (Options Pattern, validada no arranque)

| Variável | Predefinição | Efeito |
|---|---|---|
| `PocketVault__Email__DeliveryEnabled`, `__From`, `__Username`, `__Password`, `__Host`, `__PublicOrigin` | já existentes | Remetente autenticado e origem pública. Em produção `From`/`Username` = `notifications@pocketvault.pt` (valor do deployment, não do repositório; as credenciais nunca vêm para o repositório). |
| `PocketVault__Feedback__ForwardingEnabled` | `false` | Liga o encaminhamento. Exige `DeliveryEnabled` e destinatário. |
| `PocketVault__Feedback__SupportRecipient` | vazio | Destino **fixo** (p. ex. `support@pocketvault.pt`). Uma única caixa simples; nunca vem do pedido. |
| `PocketVault__Feedback__MinimumFillSeconds` | `3` (0–30) | Tempo mínimo entre abrir e enviar, medido no servidor. |
| `PocketVault__Feedback__TokenLifetimeMinutes` | `120` (5–1440) | Validade do token de envio. |
| `PocketVault__Feedback__Invitations__Enabled` | `false` | Liga o serviço do convite único. |
| `PocketVault__Feedback__Invitations__EligibleSince` | obrigatório se ligado | Só emails provados a partir desta data são convidados. |
| `PocketVault__Feedback__Invitations__DelayDays` / `MaxAgeDays` / `BatchSize` / `ScanIntervalMinutes` | `7` / `60` / `20` / `10` | Atraso, janela máxima, lote e ciclo. |

Arranque recusado (exceção de opções) se: encaminhamento sem destinatário simples ou sem entrega de email; convites sem `EligibleSince`, com janelas fora dos limites, sem entrega de email ou com origem pública não HTTPS. Já existentes e inalteradas: `Feedback:PublicSubmissionEnabled`, `Feedback:RetentionDays`.

## O que acontece a uma submissão

1. O browser abre o formulário e pede `GET /api/feedback/token` (CSRF + token de envio).
2. Validação no cliente e no servidor; honeypot, tempo mínimo, limites de tamanho e de pedidos.
3. A linha é guardada (idempotente pelo hash do token). Com encaminhamento ligado, a mensagem entra no outbox cifrado; só então a resposta é 200 com `delivery: "queued"`. Se isso falhar → 503 e a repetição com o mesmo token completa a colocação.
4. O worker do outbox envia pelo SMTP autenticado, com retentativas; «na fila» não significa «entregue».

## Dados pessoais (texto base para a política de privacidade)

| Dado | Finalidade | Base | Armazenamento | Retenção |
|---|---|---|---|---|
| Classificação, respostas às perguntas curtas (inseguro, 2FA, linguagem, sugestão; ADR-0098, adenda de 2026-11-25), comentário, plano/versão/plataforma indicados (versões antigas do formulário) | Melhorar o produto, apoiar a avaliação do projeto académico, responder | Interesse legítimo | SQL (`feedback_submissions`) e uma mensagem no email de suporte | Base: até 365 dias (eliminação explícita pela administração). Caixa de suporte: **por decidir pelo proprietário** |
| Email (opcional) | Responder; só em `Reply-To` | Interesse legítimo | Idem | Idem |
| Nome/pseudónimo (opcional) | Contexto; publicação só com consentimento | Consentimento para publicar | Idem | Idem |
| Hash do token de envio | Idempotência | Interesse legítimo | `submission_key_hash` (SHA-256; não reversível a uma pessoa) | Com a submissão |
| Convite: hash do token de recusa, estado, datas, **sem email** | Convite único e recusa | Interesse legítimo (contas verificadas) | `feedback_invitations` | 365 dias; apagado pelo serviço |

Não se recolhem passwords, tokens, dados do cofre nem identificadores do dispositivo; o IP é usado em memória para limitar pedidos e não é guardado com a submissão. O email do convite vai para o email da conta, sem qualquer conteúdo do cofre. Direitos: o aviso do formulário remete para o suporte (categoria Privacidade) com a referência recebida.

## Para pôr em produção (nada disto foi feito)

1. Aplicar a migration com o plano e os gates habituais (backup, ensaio, aprovação) e correr `Grant-RuntimePermissions.sql`.
2. Definir `SupportRecipient`, `ForwardingEnabled` e, só se se quiser, `Invitations__*` com `EligibleSince` à data do arranque.
3. Teste controlado do encaminhamento com um envio real **pelo proprietário**; confirmar `Reply-To` e remetente.
4. Decidir a retenção da caixa de suporte e preencher P1/P9 da política de privacidade.
