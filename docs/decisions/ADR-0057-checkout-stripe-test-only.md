# ADR-0057 — Stripe Checkout de teste sem direitos comerciais

- **Estado:** aceite pelo proprietário em 2026-10-22
- **Âmbito:** prova técnica do Checkout Form Stripe no PocketVault Web; não aprova cobrança comercial.
- **Relacionada:** ADR-0056 para configuração externa do host; ADR-0046 para a direção atual do produto.

## Contexto

O proprietário está a preparar um checkout Stripe e pediu uma página Web de demonstração integrada. O Checkout Form usa `ui_mode=form`, API Stripe `2026-09-30.endive` e Stripe.js carregado diretamente do domínio oficial. A configuração deve permitir validar apenas o fluxo de pagamento de teste, sem criar uma autoridade comercial no cliente.

## Decisão

1. A integração é server-side no adaptador `PocketVault.Web.Infrastructure`, usando Stripe.net 53.0.0. O host cria uma Checkout Session com `mode=payment`, `ui_mode=form`, uma linha, quantidade 1 e um Price obtido exclusivamente da configuração do servidor. O `return_url` também vem da configuração do servidor, deve ser HTTPS (ou HTTP loopback no desenvolvimento) e tem o caminho de conclusão de teste fixo. Chaves live, configuração incompleta, configuração desligada ou ambiente Production fecham o endpoint.
2. `/checkout/test` mostra uma demonstração visual responsiva e pede Stripe.js apenas nessa rota. `POST /api/checkout/test-session` exige antiforgery, rate limit, não aceita dados do produto no body e responde `no-store` com o `client_secret` da sessão.
3. O browser usa o Checkout Form completo do Stripe; número de cartão, validade e CVC não passam pelos servidores PocketVault. Stripe.js não é empacotado, alojado localmente nem incluído noutras páginas. A CSP permite `https://js.stripe.com` em `script-src` e `frame-src` apenas no caminho exato `/checkout/test`.
4. Chaves e Price permanecem fora do código e do `appsettings.json`; a integração começa desativada. Só chaves `pk_test_`/`sk_test_` são aceites e o processo Web recusa Production. O Price configurado deve pertencer ao ambiente Stripe de teste.
5. Sucesso visual ou redirect Stripe não concede licença, acesso, entitlement, sincronização nem outro direito PocketVault. Não se implementam webhooks, fulfillment, emissão de licença, faturação comercial, cliente/subscrição persistente, migrações ou publicação.
6. Para promover o fluxo a cobrança real, exigir nova decisão do proprietário, revisão da oferta/catálogo e dos direitos, endpoint e operação de produção, webhooks idempotentes verificados por assinatura, tratamento de eventos/estados, testes de abuso/replay, política de dados/privacidade, reconciliação e gates de backup/restauro/deployment adequados.

## Consequências

- O checkout pode ser revisto com um Price do Stripe de teste. O SDK fica no lado servidor e as áreas de autenticação, cofre, administração e extensão não carregam Stripe.js.
- O Checkout Form requer que a conta Stripe tenha acesso à funcionalidade `ui_mode=form`; sem essa permissão, a configuração técnica não permite validar o iframe.
- Um pagamento de teste apenas valida o fornecedor e a apresentação. Não demonstra fulfillment, operação comercial ou segurança de uma futura integração live.
- O host publicado mantém o checkout desativado e sem endpoint de criação; esta ADR não autoriza acesso ou escrita em Production.

## Verificação

As provas usam chaves, Price, sessão, request e exceções sintéticos. Testes cobrem as opções da sessão, antiforgery, configuração desativada e live, resposta sanitizada, CSP isolada e carregamento do bundle apenas na página Checkout. Consultar [STRIPE_INTEGRATION_TODO.md](../../STRIPE_INTEGRATION_TODO.md) para a preparação local segura e os limites da prova.
