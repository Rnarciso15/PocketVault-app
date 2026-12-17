# Operação futura de Stripe Checkout e webhooks

**Estado:** runbook de preparação. Não configura uma conta Stripe, não ativa cobrança e não autoriza publicação, migrações ou alterações no MonsterASP.NET.

## Limites da implementação local

- Checkout é criado pelo servidor para a conta autenticada por cookie Web, com antifalsificação. O preço e os Price IDs são lidos do catálogo/configuração do servidor; dados de preço enviados pelo browser não são autoritativos.
- Só `invoice.paid` verificado, associado a uma tentativa e ao snapshot de catálogo, pode iniciar ou prolongar o período pago Pro Cloud. Falha de pagamento e cancelamento não o encurtam; não há período de tolerância. Reembolsos e disputas são registados para revisão manual e não alteram direitos automaticamente.
- O sucesso do Checkout não prova pagamento. Lifetime Local é recusado antes de contactar o gateway enquanto a emissão/entrega PVLL não tiver um desenho e aprovação próprios.
- O endpoint futuro de configuração do produto é `POST /api/billing/webhook`. Valida assinatura sobre os bytes originais, exige um único cabeçalho `Stripe-Signature`, aceita apenas `application/json` e limita o corpo a 256 KiB, o tempo de leitura a 15 segundos e a concorrência a 16 pedidos. O rate limiter dedicado é 600 pedidos por minuto. A assinatura tem tolerância de 300 segundos.
- O corpo bruto, assinatura, dados de cartão e URL de Checkout não são persistidos nem registados pela implementação. A inbox e a projeção de direitos são escritas na mesma transação SQL Server e a inbox deduplica por Event ID.
- O verificador aceita apenas estes tipos de evento; configurar no Dashboard Stripe somente esta lista para cada endpoint (atualizada em 2026-11-05): `invoice.paid`, `invoice.payment_failed`, `invoice.payment_action_required`, `checkout.session.completed`, `checkout.session.expired`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`, `customer.subscription.created`, `customer.subscription.updated`, `customer.subscription.deleted`, `customer.subscription.paused`, `customer.subscription.resumed`, `charge.refunded`, `charge.dispute.created`, `charge.dispute.updated` e `charge.dispute.closed`. Um tipo diferente é recusado com `400`.
- **Atualização 2026-11-05:** com um `BillingWebhookProcessor` composto, os eventos de subscrição/fatura passam a disparar uma leitura direta da subscrição na API Stripe e o estado resulta desse snapshot (independente da ordem de entrega); falha da leitura devolve `503` e a Stripe repete. A compra única Lifetime Local só concede com `payment_status=paid` e montante/moeda/sessão coincidentes. Ver [commercial-stripe-lifecycle-2026-11-05.md](commercial-stripe-lifecycle-2026-11-05.md) e [ADR-0064](decisions/ADR-0064-ciclo-comercial-stripe-e-entitlements.md). As afirmações acima sobre «só `invoice.paid` prolonga» valem enquanto não houver processador/leitor Stripe configurado.

Estas propriedades foram exercitadas localmente com fakes, eventos/identificadores sintéticos e SQL Server LocalDB descartável. Não confirmam compatibilidade de payloads reais, edição SQL Server do alojamento ou configuração do MonsterASP.NET.

## Configuração por ambiente

Use configurações independentes para cada ambiente. Nunca copie segredos de teste para produção nem segredos live para Development/Staging. `whsec_` não distingue teste de live pelo prefixo; obtenha o segredo do endpoint Stripe criado para o ambiente correspondente e mantenha-o emparelhado com o `Mode` e a conta Stripe desse ambiente.

Os nomes de configuração suportados pelo binding são:

| Variável de ambiente | Finalidade |
|---|---|
| `PocketVault__Billing__Stripe__Mode` | `test` fora de Production; `live` apenas em Production. |
| `PocketVault__Billing__Stripe__SecretKey` | Chave server-side de Checkout. O prefixo deve corresponder ao ambiente: `sk_test_` ou `sk_live_`. |
| `PocketVault__Billing__Stripe__WebhookSecret` | Segredo de assinatura do endpoint webhook daquele ambiente (`whsec_`). |
| `PocketVault__Billing__Stripe__PublicOrigin` | Origin canónico textual do site PocketVault nesse ambiente: `https://` seguido imediatamente pela autoridade, sem barra final/path, backslash, percent-encoding, query, fragmento, userinfo ou wildcard. Porta omitida usa HTTPS predefinido; quando explícita, tem de ser decimal canónica entre 1 e 65535, sem zeros iniciais e diferente de `443` (por exemplo `:8443`). IPv6 usa literais entre parênteses retos, opcionalmente seguidos pela porta. |
| `PocketVault__Billing__Stripe__SuccessUrl` | URL HTTPS do próprio site, com `{CHECKOUT_SESSION_ID}` na query. |
| `PocketVault__Billing__Stripe__CancelUrl` | URL HTTPS no mesmo origin da URL de sucesso. |
| `PocketVault__Billing__Stripe__ProMonthlyPriceId` | Price ID mensal configurado no servidor. |
| `PocketVault__Billing__Stripe__ProAnnualPriceId` | Price ID anual configurado no servidor. |
| `PocketVault__Billing__Stripe__AddonMonthlyPriceIds__{addonId}` | Price ID mensal de cada extra ativo. |
| `PocketVault__Billing__Stripe__AddonAnnualPriceIds__{addonId}` | Price ID anual de cada extra ativo. |

Os Price IDs têm de corresponder aos produtos, moeda e periodicidade do catálogo publicado no servidor. Cada ambiente tem de declarar o seu `PublicOrigin` canónico exato, sem normalizações de caminho: formas como `/anything/..`, `/a/%2e%2e` ou `/.` são recusadas mesmo que `System.Uri` as reduza a `/`. O código valida a origem HTTPS e exige que `SuccessUrl` e `CancelUrl` pertençam exatamente a ela. A origem não é inferida do cabeçalho `Host`/`Origin` do pedido. O domínio live ainda não está decidido/configurado; por isso, enquanto faltar essa origem ou qualquer configuração de Checkout, a compra fica indisponível. O webhook tem uma validação própria: segredo ausente, `Mode` incompatível com o ambiente ou evento cujo `livemode` não corresponda ao processo são recusados. Manter o segredo e modo corretos do endpoint configurado para processar eventos pendentes mesmo quando o Checkout está fechado por falta de Price IDs. Um evento recebido em produção tem de ser assinado pelo endpoint live correto.

Na futura configuração do MonsterASP.NET, adicionar cada variável através do mecanismo privado de configuração da aplicação no painel do alojamento, com acesso limitado aos operadores necessários, e reiniciar a aplicação. Não guardar segredos em `appsettings*.json`, ficheiros versionados, argumentos de linha de comandos, logs, tickets, capturas de ecrã ou variáveis partilhadas entre ambientes. Confirmar previamente com o fornecedor o mecanismo disponível para segredos, TLS, tamanho/timeout do pedido e versão/edição SQL Server. Este procedimento ainda não foi executado nem validado no alojamento.

Antes de ativação comercial continuam obrigatórios: decisão e aprovação dos preços/Price IDs live, moeda, impostos, termos e conta Stripe; segredo de produção criado no painel Stripe e colocado no alojamento por operador autorizado; endpoint HTTPS público; plano independente aprovado para migração/backup/restauro e permissões SQL Server; publicação assinada e revisão operacional; testes de sandbox e ensaio de recuperação/rollback. Este documento não autoriza nenhum desses passos.

## Retries, duplicados e falhas

1. O Stripe deve receber uma resposta 2xx apenas depois de assinatura válida e persistência transacional. Qualquer entrega sem resposta 2xx é considerada falhada e pode ser repetida automaticamente com backoff; a duração e o calendário variam por modo e devem ser confirmados no Dashboard. A documentação Stripe indica retries live por até 3 dias. `400`, `408`, `413` e `415` indicam pedido inválido, expirado ou acima dos limites; corrigir a causa antes de pedir novo envio. `429` indica capacidade temporariamente ocupada. `503` indica persistência indisponível. Consultar o estado do evento e próximas tentativas no Dashboard antes de agir ([retries Stripe](https://docs.stripe.com/webhooks#automatic-retries), [diagnóstico de entregas](https://support.stripe.com/questions/troubleshooting-webhook-delivery-issues?locale=en-GB)).
2. Entrega repetida com o mesmo Event ID devolve sucesso idempotente e não duplica o período. Uma falha SQL antes do commit reverte inbox e projeção; o evento pode ser reenviado. Testes sintéticos confirmaram rollback e reaplicação, além da deduplicação concorrente.
3. Reenvio operacional futuro deve ser iniciado por operador autenticado e autorizado no Stripe Dashboard, selecionando o evento original e usando a função oficial de resend para o endpoint correspondente. Nunca copiar payload para tickets, terminal, logs ou ferramenta externa, nem fabricar evento ou alterar assinatura. Antes do resend, confirmar ambiente, hora da falha, estado HTTP e conectividade SQL; depois confirmar apenas contagens/estado agregado da inbox e período da conta através de uma ferramenta operacional autenticada aprovada.
4. A aplicação ainda não tem endpoint administrativo de replay/reconciliação nem consulta administrativa de direitos/inbox para este fim. Não editar tabelas manualmente nem expor Event ID, Account ID ou estado comercial em interfaces públicas. Se um operador não conseguir determinar o resultado, suspender replay e escalar para revisão técnica autorizada; não conceder direitos manualmente.
5. Eventos `charge.refunded` e disputas ficam em `ManualReview`. A decisão sobre ação, eventual revogação e comunicação ao cliente não está definida. Não alterar os direitos até haver política aprovada e procedimento auditável.

## Capacidade e observabilidade

A recolha deve ser feita pelo monitor de infraestrutura, com agregados e sem corpos, cabeçalhos, tokens, identificadores Stripe, Account IDs, emails ou valores de pagamento.

Monitorizar, por intervalos de 5 minutos e ambiente:

- contagem e taxa de respostas HTTP do endpoint por código (2xx, 400, 408, 413, 415, 429, 503), sem registar cabeçalhos nem conteúdo;
- latência p50/p95/p99 e timeouts do endpoint;
- disponibilidade/latência SQL do serviço Web e falhas de transação agregadas;
- inbox: contagem por `status`, contagem `review_required=1`, idade do evento não processado mais antigo e crescimento diário da tabela;
- tamanho e crescimento da base SQL Server, espaço livre e estado do backup/restore operado pelo fornecedor.

Consulta agregada de referência para operador com acesso SQL de leitura, após confirmar schema e janela temporal no ambiente aprovado:

```sql
SELECT
    status,
    COUNT_BIG(*) AS event_count,
    SUM(CASE WHEN review_required = 1 THEN CONVERT(bigint, 1) ELSE CONVERT(bigint, 0) END) AS manual_review_count,
    MIN(CASE WHEN processed_utc IS NULL THEN received_utc END) AS oldest_unprocessed_utc,
    MIN(received_utc) AS first_received_utc,
    MAX(received_utc) AS last_received_utc
FROM dbo.billing_webhook_inbox
GROUP BY status;
```

Esta consulta só devolve agregados, mas ainda não é um dashboard nem uma garantia de telemetria completa. A transação atual normalmente grava estados finais; erros que fazem rollback não deixam uma linha `Failed`, pelo que alertas HTTP/SQL do host são necessários para detetar falhas de processamento. Estados `Received` ou `Failed`, se encontrados, exigem investigação e não devem ser reprocessados por SQL manual.

Limiares iniciais para configurar e calibrar em sandbox, antes de qualquer ativação live:

| Sinal | Aviso | Ação operacional |
|---|---|---|
| Respostas 5xx/timeout do webhook | Mais de 1% por 10 min ou pelo menos 5 em 5 min | Verificar saúde do processo e SQL; preservar logs sanitizados; observar retries do Stripe. |
| Respostas 429 | Mais de 10 em 5 min | Avaliar carga/concorrência e capacidade do host; não elevar limites sem teste e revisão. |
| Eventos não processados (`Received`/`Failed`) | Qualquer evento com mais de 5 min | Abrir incidente operacional; comparar apenas contagens/idade com HTTP e Stripe Dashboard; não alterar a base manualmente. |
| `ManualReview` | Qualquer aumento | Criar fila de revisão restrita quando houver processo autorizado; não revogar acesso automaticamente. |
| Base SQL | 70% de ocupação: aviso; 85%: crítico | Rever taxa de crescimento e capacidade do plano; definir retenção/arquivo apenas após decisão, backup e validação legal. |

A inbox atual não tem purga nem retenção definida e os eventos devem ser preservados até haver decisão aprovada. Não executar `DELETE`, truncar tabelas ou adicionar retenção automática. Rever projeção de crescimento diariamente durante sandbox/rehearsal e antes de ativação, usando apenas tamanho agregado e número de eventos. Os limiares são valores iniciais propostos; validar com o plano do fornecedor, volume real autorizado e responsável de operação.

## Rollback e resposta a incidente

- Não desativar validação de assinatura, correspondência de ambiente, idempotência ou enforcement para recuperar disponibilidade.
- Se houver configuração errada, colocar Checkout indisponível removendo/inválidando a configuração no secret store, reiniciar e confirmar resposta fechada; preservar o endpoint para que Stripe possa reenviar depois da correção, quando autorizada.
- Se houver crescimento anormal ou falhas, pausar Checkout através da configuração operacional segura aprovada. Não apagar inbox, não atualizar direitos à mão e não fazer downgrade de schema sem plano de restauração testado.
- Qualquer alteração futura de schema exige migração aprovada, backup restaurável e ensaio de rollback. Não foi definido procedimento de reversão da migration de billing; a reversão segura atual é restaurar um backup validado em ambiente isolado e seguir plano próprio.
- Registar hora, ambiente, versão, métricas agregadas, alteração operacional aprovada e resultado. Excluir segredos, corpo do evento, cabeçalho de assinatura, dados de cartão e identificadores pessoais.

## Verificações pendentes antes de produção

- Validar a versão e edição SQL Server, limites de armazenamento, permissões de runtime e backups no MonsterASP.NET sem alterar produção até aprovação própria.
- Testar publicação e arranque no ambiente alvo, TLS/proxy, limite real de corpo e timeout, resposta do endpoint e comportamento de retry com eventos de sandbox.
- Validar amostras de payload reais de sandbox para cada evento suportado e a versão atual da API Stripe; os testes atuais usam payloads construídos sinteticamente.
- Adicionar consulta operacional administrativa autenticada para reconciliação somente após desenho e aprovação de segurança; hoje não existe.
- Executar SBOM formal quando ferramenta aprovada estiver disponível, e validar publish final/RID e assinatura do artefacto. O scan NuGet local não substitui estes gates.
- Reexecutar o filtro amplo da Task 5 e resolver/investigar o deadlock observado; completar a regressão de entitlement da réplica Production e uma matriz de quota quando existir fonte autoritativa.
