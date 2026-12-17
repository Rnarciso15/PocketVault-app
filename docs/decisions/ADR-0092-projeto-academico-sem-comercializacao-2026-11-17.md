# ADR-0092 — Projeto académico, sem comercialização (2026-11-17)

Estado: **aceite** pelo proprietário em 2026-11-17 (respostas diretas na sessão de revisão do trabalho do ferramenta externa). Consolida e, onde indicado, **substitui** decisões anteriores. Nada é publicado nem enviado por este ADR.

Contexto: o proprietário decidiu que o PocketVault **não será comercializado**. É um projeto de licenciatura a entregar em dezembro de 2026: o objetivo é desenvolver e demonstrar funcionalidades, não gerar receita nem tratar de burocracia comercial (preços reais, faturação, reembolsos, EULA, validação jurídica de venda).

| # | Decisão | Consequência / ressalva |
|---|---|---|
| 1 | **Licença AGPL-3.0-only, código aberto.** Sem EULA e sem DCO/CLA. | Substitui ADR-0090 #3 («source-available + EULA; só issues»), a parte de licença de ADR-0075 #4 e de ADR-0077 #3, e o «T27» (licença source-available). **Continua por confirmar pelo proprietário a titularidade** (regras da instituição, contexto profissional, contributos) antes de a exportação pública tornar a licença visível e irrevogável; o inventário de licenças das dependências (WPF-UI, SQLite, imagem, etc.) e a oferta do código correspondente da Web alojada (AGPL §13) ficam por fechar (`docs/licensing/agpl-readiness-2026-11-14.md`). Falta o aviso de copyright com titular e SPDX. |
| 2 | **Os planos mantêm-se como simulação.** Escolher plano, pagar na Stripe em **modo de teste (Sandbox)** e ficar com o acesso desse plano. Tudo rotulado como simulação, sem cobrança real. | Preços e quotas são **valores de demonstração**; deixam de se tratar como decisões comerciais. As partes do ADR-0074 e do ADR-0083 que só existem para venda real (NIF, IVA, retenção fiscal, política real de reembolsos) ficam **fora de âmbito**; o fluxo técnico (checkout, webhook, disputas, direito derivado da subscrição) mantém-se porque é o que se demonstra. Os limites 25 contas / 15 GB do ADR-0091 mantêm-se até nova decisão (o ratificado 50 GB do ADR-0090 #4 fica substituído). |
| 3 | **A app local exige ativação online com conta, incluindo o plano grátis** (ADR-0062). | O ADR-0062 passa de proposto a aceite. **Contradiz a mensagem pública atual** («o Desktop funciona sem conta e sem Internet», README, FAQ do site e da Ajuda): têm de ser reescritas, mantendo verdadeiro que os dados do cofre ficam locais e cifrados. O princípio de AGENTS.md «preservar uso local» aplica-se ao cofre (dados), não à instalação: confirmar a redação. O fluxo de ativação tem de funcionar offline depois de ativado e não pode enviar dados do cofre. |
| 4 | **Âmbito a demonstrar até dezembro:** descarregar e instalar o Desktop; Web alojada com registo e sincronização; extensão do browser; Família, feedback e KPIs. | Tudo o resto fica fora do âmbito (logos dos sites, tutorial, perfil com foto, SQLite→EF só depois de corrigido, etc., por ordem de valor). A extensão demonstra preencher; **guardar passwords fica dormente** (ADR-0090 #1) salvo nova decisão, porque depende de parecer de segurança. |

## O que não muda

Segurança e privacidade: criptografia, AAD, privilégios mínimos, gate de backup, eliminação de conta, RGPD para testadores reais, cookies e política de privacidade. O parecer de segurança externo (ADR-0074 #13) deixa de ser bloqueante **só** para uma demonstração controlada; é obrigatório antes de abrir o registo a pessoas fora do círculo de testes.

## Por fazer a seguir a este ADR

Atualizar README, SECURITY, CONTRIBUTING, FAQ, Ajuda e site para a licença e para a ativação; corrigir as contradições de números e de decisões apontadas na revisão independente de 2026-11-17; fechar o ADR-0086 (Família) com as perguntas P-16 a P-23; e as correções técnicas do plano de reconciliação.

## Adenda (2026-11-17): respostas de fecho

- **Família e teto:** Família de demonstração com 150 MB partilhados e teto Cloud global de 15 GB (25 contas), rotulados como valores de simulação; o ADR-0086 fecha-se com isto. Substitui os 10 GB / 50 GB anteriores.
- **SQLite:** as constraints com nome (`PK_*`, `AK_*`, `CK_*`) aceitam-se como **o mesmo formato** (cofres antigos e novos abrem em ambos os sentidos), documentado no ADR-0068 e nos testes de compatibilidade; sem ADR de formato à parte.
- **Titularidade:** o proprietário confirma que pode licenciar o código como AGPL-3.0-only; fica por acrescentar o aviso de copyright com titular e o inventário de licenças das dependências.
- **Próximo passo:** validar e consolidar o branch reconciliado antes de promover.

## Adenda (2026-11-17): registo Web aberto por omissão

Decisão do proprietário: quem cria conta na Web alojada fica com a **sua** conta e o **seu** cofre, sem código de proprietário nem convite no formulário.

- `PocketVault:Academic:PublicRegistrationEnabled` passa a **aberto por omissão** quando existem SQL (`PocketVaultAuth`) e Stripe Sandbox ativos. Ausente ou inválido segue esse critério; `false` fecha o registo (volta ao fluxo por convite/código do proprietário, que continua implementado); `true` explícito sem os pré-requisitos impede o arranque (fail-closed). Sem SQL/Sandbox o registo nunca abre, nem falha o arranque quando a chave não existe. Implementação: `AcademicRegistrationSetting`.
- **Não mudam:** o primeiro administrador só nasce por provisionamento explícito ([admin-provisioning](../admin-provisioning.md)), nunca por flag ou campo do cliente; o gate SQL+Stripe Sandbox; a resposta sem enumeração de contas (email já registado dá a mesma resposta); o teto de 25 contas, que conta só contas com segundo fator provado; o custo de hash só com o registo aberto; o registo só se completa depois do MFA.
- O texto «registo reservado ao proprietário» passa a aparecer apenas com o registo fechado; com o registo aberto o ecrã diz «Cria a tua conta».
- Sem o parecer de segurança externo (ADR-0074 #13), abrir o registo fora do círculo de testes continua a ser uma decisão operacional do proprietário na configuração do alojamento; este ADR não publica nem faz deploy.

## Adenda (2026-11-24): direito Cloud real em simulação (ADR-0097)

Decisão do proprietário de 2026-11-18, implementada em [ADR-0097](ADR-0097-direito-cloud-real-g-wire-2026-11-18.md): o plano escolhido e pago em Stripe Sandbox passa a dar acesso real ao cofre Web e à sincronização (Pro Cloud e Família), derivado do estado persistido da conta. Liga-se **só** com SQL (`PocketVaultAuth`) e Stripe Sandbox, a mesma condição do registo aberto; fora disso o Cloud fica fechado. Não altera o gate de escrita de Production (`Vault:WritesEnabled` e gate de backup), que passa também a fechar a criação do cabeçalho do cofre. Lifetime Local continua sem Cloud.
