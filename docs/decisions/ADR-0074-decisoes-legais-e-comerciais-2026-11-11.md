# ADR-0074 — Decisões legais e comerciais do beta público (2026-11-11)

Estado: **aceite** pelo proprietário em 2026-11-11, em resposta a perguntas diretas sobre as lacunas apontadas pelos rascunhos em `docs/legal/`. Complementa o [ADR-0069](ADR-0069-decisoes-de-lancamento-2026-11-11.md). Nada aqui publica textos nem ativa cobranças: os textos continuam rascunhos para validação jurídica e a publicação é o gate G4.

| # | Decisão | Consequência |
|---|---|---|
| 1 | **Eliminação de conta por botão na conta**, com confirmação forte (password da conta + código do Authenticator), aviso de que o cofre cifrado e os documentos são apagados sem recuperação. | Tarefa de código **T19**; os dados de faturação não se apagam: anonimizam-se ou retêm-se pelo prazo fiscal (definir no texto de privacidade); testes de apagamento completo, de revogação de sessões/clientes/extensão e de que outras contas não são afetadas. |
| 2 | **Compras com acesso imediato: não se pedem as duas confirmações** (execução imediata + perda do direito de livre resolução). Aceita-se **reembolso total nos primeiros 14 dias**, em qualquer plano. | Simplifica o checkout; os Termos e a política de reembolsos deixam de invocar a exceção do conteúdo digital; risco de abuso aceite. |
| 3 | **Pro Cloud: reembolso total nos primeiros 14 dias**; depois, cancelamento para o fim do período pago, sem reembolso proporcional. | Atualizar política e fluxo (T12). |
| 4 | **Banner de consentimento de cookies/armazenamento já**, mesmo que hoje só existam cookies estritamente necessários. | Tarefa **T20**: banner acessível (site, Help, Web app), registo local da escolha, sem cookies não essenciais antes do consentimento; mantém a página informativa. |
| 5 | **Lifetime Local: uso pessoal, vários computadores do próprio, não transmissível.** | Atualizar os Termos; sem contagem de ativações (compatível com validação offline). |
| 6 | **Revisão de segurança antes de abrir o beta** (o parecer de 2026-10-28 «NÃO APTO» tem de ser revisto): um pentest/revisão externa que o altere é pré-requisito de abertura. | Item 13 do checklist passa a **bloqueante**; os Termos deixam de depender de um aviso de «não guardar credenciais críticas» como solução e passam a descrever o estado real após a revisão. |
| 7 | **Faturas: nome e NIF recolhidos opcionalmente no Stripe Checkout** (tax ID collection), sem guardar dados fiscais no nosso servidor além dos identificadores do Stripe. | Tarefa **T21**: ativar a recolha no gateway de checkout e atualizar a política de privacidade (Stripe como responsável/subcontratante para esse efeito). |

**Custo se estiver errado:** (2) sem as duas confirmações, o produto fica sujeito a reembolsos de 14 dias mesmo depois de uso (aceite); (4) o banner acrescenta fricção sem ser obrigatório hoje; (6) atrasa o prazo de 1–2 meses se a revisão externa não for rápida.
