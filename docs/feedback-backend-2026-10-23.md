# Feedback, avaliações e suporte — backend local

Data: 2026-10-23. Estado: implementação local, sem publicação, migração remota ou envio real de correio. Não constitui aprovação jurídica nem auditoria independente.

> **Atualização — 2026-11-05:** as notas abaixo sobre `Feedback:Email:*`, envio SMTP direto, ausência de outbox e ausência de dependência descrevem a implementação histórica. Foram substituídas localmente por `PocketVault:Email`, MailKit e outbox transacional protegida. A entrega continua desligada; valores, ACL, key ring e gates estão em [transactional-email-monsterasp.md](transactional-email-monsterasp.md). O host não foi configurado.

> **Atualização — 2026-11-18 ([ADR-0096](decisions/ADR-0096-kpis-agregados-e-feedback-no-cofre-2026-11-18.md)):** o formulário mostra agora a informação de privacidade e retenção (365 dias, eliminação pela administração), o painel tem o botão «Eliminar submissões expiradas» sobre `POST /api/admin/feedback/retention` (MFA recente + confirmação) e há uma página de indicadores agregados (`/api/admin/kpis`). O esquema e os contratos de feedback não mudaram; sem migration.

## Âmbito e reutilização

O módulo reutiliza `Web.Application` → `Web.Infrastructure` → composição `Web`, o mesmo SQL Server, o migrador explícito e a identidade administrativa existente. Não adiciona dependências, EF Core, uma base de dados ou outro serviço. A persistência existente usa `Microsoft.Data.SqlClient`; as consultas parametrizadas ficam concentradas em `SqlServerFeedbackStore`. LINQ é usado apenas sobre resultados limitados/agregados, sem carregar todas as mensagens para calcular indicadores.

O objetivo é melhorar o produto e o suporte. A utilização académica posterior limita-se aos agregados e às finalidades comunicadas; não transforma submissões voluntárias num estudo formal de usabilidade. Sem `ConnectionStrings:PocketVaultAuth` configurada, o adaptador indisponível oculta testemunhos e recusa operações privadas, sem abrir ligações ou tentar um servidor implícito.

## Modelo de dados

A migração aditiva `20261023_feedback_support`, em `SqlServerAuthSchemaMigrator`, cria:

- `feedback_submissions`: identidade aleatória, tipo feedback/suporte, categoria, estado, data UTC, comentário/mensagem, nome/email/assunto opcionais ou exigidos pelo tipo; classificação global e seis dimensões anuláveis; recomendação 0–10; contexto gratuito/pago/não aplicável; plano, versão e plataforma declarados; consentimentos independentes para texto e nome; aprovação editorial; hash do token de retirada, data de retirada e versão do aviso de privacidade.
- `feedback_admin_audit`: identificador do evento, submissão, administrador, ação e data; sem texto, email, token ou cópia do conteúdo. Não tem FK para a submissão, para preservar a evidência de eliminação sem conservar a mensagem eliminada.

Os índices apoiam período, fila por tipo/estado e contexto plano/versão. Os `CHECK` restringem classificações, estados, publicação com consentimento válido, avaliação de suporte apenas quando utilizado e valor apenas com contexto aplicável. O esquema é incluído no contrato de readiness, sem criação automática no arranque.

As mensagens de feedback não são conteúdo de cofre nem recebem o formato criptográfico do cofre. A confidencialidade em repouso depende dos acessos, backups e proteção do SQL Server do alojamento; não se declara cifragem ponta a ponta deste módulo. O formulário proíbe envio de segredos.

## Contratos HTTP

Todos os nomes JSON são `camelCase`. As páginas públicas usam o antiforgery existente: `GET /api/feedback/token` devolve `{requestToken}` e as mutações enviam `RequestVerificationToken` com o cookie correspondente.

| Rota | Resultado |
|---|---|
| `POST /api/feedback` | `{id,withdrawalToken}`; token apenas quando é autorizado publicar, mostrado uma vez |
| `POST /api/support` | `{id,withdrawalToken:null}`; não devolve o conteúdo |
| `POST /api/feedback/withdraw-consent` | `{id,withdrawalToken}` no pedido; resposta genérica `{withdrawn:true}` sem revelar existência |
| `GET /api/testimonials` | Até 12 projeções públicas, sem email; exige consentimento, aprovação e ausência de retirada |
| `GET /api/admin/feedback` | `{items,total}`, paginação no servidor |
| `GET /api/admin/feedback/{id}` | Detalhe privado autorizado |
| `PUT /api/admin/feedback/{id}/status` | `{status: new/reviewing/resolved}` |
| `DELETE /api/admin/feedback/{id}` | Corpo `{confirm:true}` |
| `POST /api/admin/feedback/{id}/testimonial` | `{published,confirm:true}` |
| `GET /api/admin/feedback/statistics` | Agregados dos últimos 7, 30 ou 90 dias UTC |
| `GET /api/admin/feedback/export` | CSV privado filtrado, máximo 5000 linhas |
| `POST /api/admin/feedback/retention` | `{confirm:true}`; eliminação explícita em lotes de até 1000 |

Filtros de lista/exportação: `kind`, `category`, `status`, `from` inclusivo, `to` exclusivo, `search`, `plan`, `version`, `offset` e `limit` (1–100). Pesquisa literal parametrizada com `CHARINDEX`; não interpreta curingas SQL. Estatísticas aceitam `days`, `plan` e `version`; aplicar contexto a pedidos sem esse contexto exclui-os também dos respetivos totais.

Os dados de plano, versão e plataforma são sempre identificados como `self-reported`, não conferem direitos nem são inferidos de uma sessão administrativa. Não se recolhem IP persistente, fingerprint ou identidade de participante único.

## Segurança e privacidade

- Feedback privado por defeito. O consentimento para publicar texto e o consentimento para publicar o nome são independentes; sem o segundo, a projeção usa `Anonymous`.
- Aprovação, estado e eliminação exigem `RequireAdmin`, identidade administrativa separada e permissões existentes `CustomerSupportRead`/`CustomerSupportOperate`. Publicação/retirada editorial, eliminação, retenção e exportação exigem MFA recente. Mutações exigem antiforgery.
- HTTPS obrigatório, exceto loopback explícito em Development. O servidor não confia em cabeçalhos de IP enviados arbitrariamente pelo cliente.
- Limite público de corpo de 32 KiB, incluindo transferências chunked. Buffer apenas em memória e limpo. Campos limitados: comentário/mensagem 4000, nome 80, email 254, assunto 160 e versão 40 caracteres.
- Honeypot e rate limiting em memória por IP de ligação: cinco submissões por dez minutos; 60 leituras por minuto; retirada separada a 20 por minuto. A última não fica bloqueada por uma janela de submissões já consumida. Os limites reduzem abuso; não garantem impedir spam distribuído. Não se altera a confiança de proxies existentes.
- Erros genéricos, sem exceções SQL/SMTP, mensagens privadas ou emails nos logs. Texto não confiável é devolvido como JSON; os consumidores HTML devem codificar texto e nunca usar HTML fornecido pelo utilizador.
- Token de retirada com 256 bits de CSPRNG; só SHA-256 dos bytes fica persistido. Não é um token de autenticação de conta/cofre. O endpoint de retirada não confirma se existe uma submissão com aquele ID.
- A retirada limpa consentimentos e publicação numa única operação SQL. As leituras públicas reavaliam essas condições e usam `Cache-Control: no-store, max-age=0`. A landing deve igualmente ser servida sem cache ao incorporar testemunhos. Não é possível recuperar texto já copiado ou uma resposta recebida antes da retirada.
- CSV com quoting de células e neutralização de prefixos de fórmulas, incluindo após espaços. Exportação limitada, autorizada e sem hashes/tokens. O ficheiro continua a conter dados pessoais privados: não deve ser colocado na documentação académica ou no repositório.

## Indicadores e critérios

Todos os indicadores dizem respeito ao período/contexto selecionado. `totalSubmissions` e `feedbackTotal` contam registos, não pessoas únicas. `evaluationCount` conta feedback com pelo menos uma avaliação global, dimensão ou recomendação; `global.count` conta apenas classificações globais válidas.

Médias excluem `NULL`/não aplicável; cada dimensão inclui o respetivo número de respostas. `value-free` e `value-paid` distinguem perceção gratuita e experiência paga declaradas. A recomendação só apresenta índice com pelo menos dez respostas válidas: `100 × (respostas 9–10 − respostas 0–6) / respostas 0–10`. Dez é um limiar de apresentação prudente, não uma garantia de representatividade.

São calculados distribuição 1–5, categorias, estados de suporte e séries diárias de contagem/média. Oportunidades mostram as três médias mais baixas com pelo menos três respostas e o volume da categoria problema. São sinais exploratórios transparentes, sem IA, análise semântica ou identificação automática de problemas recorrentes. Não existem resultados reais de clientes nesta implementação.

## Configuração externa e operação

`Feedback:PublicSubmissionEnabled` é falso por omissão fora de Development/Testing. Antes de ativar recolha pública em produção, é necessário aplicar a migração por operação autorizada, confirmar contactos/responsável de privacidade, finalidade/base de tratamento, prazo e processo operacional de eliminação. A ativação deste módulo não altera `Vault:WritesEnabled` nem permite escrever cofres.

`Feedback:RetentionDays` tem valor técnico provisório 365, limitado a 30–3650. A eliminação é explícita no endpoint administrativo e não ocorre no arranque. O operador deve calendarizar e verificar a execução e definir a retenção dos backups e dos metadados de auditoria. O valor predefinido não substitui uma política aprovada.

Não existia um remetente SMTP reutilizável. O adaptador usa o cliente SMTP da plataforma, sem biblioteca adicional. Por omissão, não envia correio e regista apenas o ID do pedido para desenvolvimento. Para ativar, configurar externamente `Feedback:Email:Enabled`, `Host`, `Port` (587 por omissão), `From`, `To`, `Username` e `Password`. TLS é obrigatório; nunca colocar credenciais em JSON versionado. A notificação só inclui a referência, sem email do cliente ou mensagem. Timeout de dez segundos; a submissão permanece guardada quando falha o envio. Não há fila persistente nem retries automáticos: o painel é a fonte de pedidos pendentes.

## Verificações e limitações

Foram executados build Release sequencial com zero warnings/erros, 24 testes de validação/CSV/tokens, seis testes SQL Server em bases LocalDB descartáveis e cinco testes de migração/readiness. Os testes SQL verificam consentimentos, ausência de publicação automática, retirada imediata e repetível, hash persistido, paginação/filtros, médias e denominadores, recomendação, estados, eliminação e auditoria. Nenhuma base remota ou conta de email real foi contactada.

A suite HTTP adicional passou oito testes, verificando antiforgery, payload, spam/limites, recibos privados, autorização administrativa, permissões, MFA, confirmação e `no-store`. O desenvolvimento encontrou uma fixture com token administrativo base64url não canónico; a fronteira recusou-o corretamente. A fixture foi alinhada com o token sintético canónico das suites existentes, sem alterar a validação de autenticação.

Permanecem fora deste módulo: anexos, conversações/chat, CRM, autenticação própria, identificação de participantes únicos, votação pública, classificação semântica, deduplicação de submissões após falhas de rede, prova formal de anonimização e ensaio real de SMTP. Moderação humana continua necessária para impedir divulgação voluntária de dados confidenciais.

## Decisões de implementação desta fase

| ID/data | Estado | Decisão e alternativas |
|---|---|---|
| FB-001 / 2026-10-23 | Implementada localmente | Uma tabela de submissões com discriminador feedback/suporte e colunas tipadas de avaliação; evita tabelas/questionário ou armazenamento JSON desnecessário e permite agregação SQL eficiente. Compromisso: novas dimensões requerem migração. Reutiliza a arquitetura aprovada, sem a substituir. |
| FB-002 / 2026-10-23 | Implementada localmente | Consentimento do texto separado do nome, aprovação e retirada com token aleatório; alternativa apenas por email criaria dependência operacional e atraso. Compromisso: o utilizador deve guardar a referência/token; a recuperação manual exige contacto e verificação pelo responsável. |
| FB-003 / 2026-10-23 | Implementada localmente | Sem cache das projeções públicas; alternativa cache por TTL atrasaria a retirada. Compromisso: consulta SQL limitada por pedido; monitorizar carga antes de introduzir invalidation mais complexa. |
| FB-004 / 2026-10-23 | Implementada localmente | Permissões, MFA e antiforgery administrativos existentes; rejeitada autenticação paralela. Menor superfície e manutenção; sem alterar direitos comerciais ou regras do cofre. |
| FB-005 / 2026-10-23 | Implementada localmente | Correio externo opt-in, referência sem conteúdo e falha independente da persistência; não criar serviço de filas nesta fase. Compromisso: sem entrega garantida/retry; o painel guarda os pedidos. |
| FB-006 / 2026-10-23 | Provisória/configurável | Retenção técnica de 365 dias e recolha pública desativada por omissão em produção até completar configuração/política. O prazo não é apresentado como aprovado juridicamente. |

As decisões refletem a implementação e o pedido desta fase, não uma aprovação retrospetiva de opções históricas. Sem commit correspondente: trabalho local não submetido. Referências de evidência: ficheiros do módulo e suites `FeedbackValidationTests`, `SqlServerFeedbackStoreTests`, `FeedbackHttpSecurityTests` e `SqlServerSchemaMigrationTests`.
