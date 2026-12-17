# PocketVault — decisões comerciais e extensão local

Data: 2026-10-22. Estado: direção de produto confirmada pelo proprietário após a análise de mercado e a discussão sobre extensão local. Este documento prevalece sobre preços/quotas/lugares anteriores e sobre a exclusividade Cloud da extensão quando contrariados abaixo. Decisão de produto não significa implementação, disponibilidade, aprovação técnica de transporte, publicação ou cobrança.

## Planos e desconto Lifetime

| Plano | Mensal | Anual/único | Direitos e capacidade aprovados como direção |
|---|---:|---:|---|
| Free | Gratuito | Gratuito | Passwords locais e funcionalidades gratuitas atuais; integração local básica no browser, quando implementada; sem Web/sync. |
| Lifetime Local | — | 9,99 € uma vez | Premium local permanente durante a vida comercial do produto, com notas/documentos cifrados e extensão local; sem serviço Cloud incluído. |
| Pro Cloud | 1,99 € | 19,99 €/ano | Premium local durante a subscrição, Web/sync e 5 GB totais por conta. |
| Família Pro Cloud | 4,99 € | 49,99 €/ano | Titular + quatro membros, cinco contas no total; 10 GB numa bolsa familiar partilhada. |
| Membro adicional | 1,49 € | 14,99 €/ano | Lugar adicional; não aumenta automaticamente a bolsa de armazenamento. |

Lifetime validada dá 15% de desconto no Pro Cloud individual, incluindo renovações: 1,69 €/mês ou 16,99 €/ano, com o arredondamento comercial existente. A elegibilidade será verificada no servidor por licença válida associada à conta; não aceitar uma flag do cliente. Não aplicar o desconto aos extras nem o acumular com campanhas. Não estender à Família ou a packs sem regra própria. Cancelar Cloud preserva Lifetime e o acesso local permitido pelo plano.

Preços apresentados ao consumidor devem ter informação fiscal correta; o IVA de 23% usado na análise foi apenas uma hipótese de cálculo, não confirmação do enquadramento do proprietário ou de todos os clientes. Não inventar uma garantia fiscal na landing.

## Extras

| Capacidade adicional | Mensal | Anual | Sequência comercial |
|---|---:|---:|---|
| +5 GB | 1,49 € | 14,99 € | Primeira oferta de extras, após validação. |
| +10 GB | 2,49 € | 24,99 € | Primeira oferta de extras, após validação. |
| +25 GB | 5,99 € | 59,99 € | Fase posterior, depois de medir custos, retenção e carga. |

São capacidades adicionais à quota base: Pro com +5 GB tem 10 GB totais; Pro com +10 GB tem 15 GB totais. Na Família aumentam a bolsa comum. Um escalão ativo de extras, substituível por outro; não combinar todos nem vender armazenamento perpétuo. Mesmo ciclo/fatura da subscrição, sem desconto Lifetime nos extras. Catálogo/calculadora atuais ainda precisam de atualização própria; o modelo puro atual aceita combinações de IDs distintos, portanto esta política não está implementada.

Documentos cifrados usam disco (`DiskDocumentContentStore`); SQL mantém notas, metadados e registos cifrados. Expansão de disco MonsterASP em blocos de 25 GB é custo de fornecedor, não obrigação de vender ao cliente em blocos de 25 GB. Preservar quota/reserva transacional, folga operacional e backups/restauro. Não prometer capacidade operacional apenas porque existe preço comercial.

## Extensão em dois modos

| Modo | Free | Lifetime Local | Pro Cloud/Família |
|---|---|---|---|
| Neste computador: cofre Desktop | Sim, passwords locais | Sim, direitos locais do plano | Sim, direitos locais aplicáveis |
| Cloud: API alojada | Não | Não, sem subscrição Cloud | Sim, com direito Cloud ativo/membership autorizada |

Integração local básica, incluindo o futuro preenchimento de passwords, não exige subscrição, conta Cloud ou Internet. Isto aprova a direção funcional, não um autofill já pronto. Cada funcionalidade terá implementação e validação próprias. O modo local não concede edição Premium a Free, não concede quota remota e não exporta documentos/notas para o browser por inferência.

O utilizador escolhe o modo e confirma a ligação ao Desktop. A disponibilidade da Internet não seleciona o cofre, não associa identidades e não autoriza fallback automático para Cloud. Cofres locais e remotos não são considerados iguais só por terem nomes semelhantes. A sincronização continua opcional e separada.

A aplicação Desktop controla desbloqueio e autorização. Não transmitir password mestra, MK/VEK ou o cofre completo à extensão; só informação estritamente necessária à operação autorizada. Bloqueio/revogação/logout/fecho terminam o acesso local e invalidam pedidos/respostas em trânsito. Preenchimento exige ação explícita e validação da origem, incluindo frames e casos de phishing, num desenho próprio. Não criar cache persistente de credenciais decifradas nem uma API local acessível a páginas por conveniência.

Native Messaging é uma opção a avaliar, não um transporte escolhido/aprovado. [Chrome](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging) e [Edge](https://learn.microsoft.com/en-us/microsoft-edge/extensions/developer-guide/native-messaging) documentam registo Windows via Registry. A regra atual de não escrever no Registry mantém-se; esta aprovação não cria exceção, nem sequer para o instalador. Exigir decisão técnica/ADR e resolução explícita da compatibilidade antes de instalar/registar uma ponte. Não contornar a restrição com serviço HTTP/WebSocket inseguro. Nenhum transporte, IPC, protocolo criptográfico, permissão ou instalação adicional fica aprovado por esta direção de produto.

## Cancelamento e isolamento

No termo do período Cloud pago, cessam sync, escrita remota e modo Cloud da extensão. Mantêm-se os 30 dias de leitura/exportação Web e a política provisória de retenção sem apagamento automático conforme o desenho de contas; a política final de dados/backups é gate antes de cobrança. O modo local continua utilizável segundo os direitos locais e a sessão Desktop; não passa a exigir Pro por a subscrição ter expirado. Bloqueio do cofre local continua a impedir acesso.

Bolsa familiar comum não concede acesso aos cofres pessoais dos membros. Partilha de conteúdo exige os gates criptográficos/ADR/migração/backup/compatibilidade existentes. Cinco lugares comerciais não implementam essas capacidades.

## Packs e ordem de lançamento

Família é o pack principal. As ideias Lifetime + primeiro ano Cloud a 24,99 € e Cloud com 10 GB totais a 29,99 €/ano permanecem opções futuras da análise, sem ativação, nova UI de compra ou termos comerciais fechados. O desconto Lifetime no pack Cloud 10 GB e a seleção definitiva de packs ainda carecem de decisão; não publicar packs como oferta comprável. Não acumular descontos por inferência.

Primeiro concluir os fundamentos individuais e a operação local. Cloud, extras, Família e packs só ficam disponíveis após os gates das respetivas fases. A beta Desktop e o seu download de teste não demonstram disponibilidade comercial destes benefícios.

## Estado e trabalho separado

Nesta tarefa só se atualiza documentação. O catálogo/seed, contratos, quotas, membros, preços executáveis, landing, extensão, Desktop e instalação não foram modificados. Não houve build/testes funcionais, dados reais, instalação, SQL, Stripe, commit, push ou deploy. Verificação documental: links, UTF-8, consistência de preços/quotas e `git diff --check`.

O trabalho da extensão deve ter especificação técnica, análise de fronteiras e plano revistos antes de implementação; preservar o cliente Cloud existente. O trabalho UI limita-se a conteúdo/apresentação PT/EN sobre a base visual em curso e não altera cobrança, catálogo backend ou a disponibilidade das funcionalidades. Ambos consultam este documento como fonte de produto e mantêm âmbitos de escrita separados.
