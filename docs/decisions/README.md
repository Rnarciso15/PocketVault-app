# Decisões

**Kit de recuperação obrigatório na Web (PROPOSTO, não aceite; só prova de conceito isolada em `experiments/`):** [ADR-0103](ADR-0103-kit-de-recuperacao-obrigatorio-na-web-proposta-2026-12-05.md). O esboço anterior está [superado (ADR-0103a)](ADR-0103a-esboco-kit-web-superado-2026-12-05.md) e mantém-se só como história.

**Desktop pela Microsoft Store e cofre fora do armazenamento virtualizado (2026-12-05, preparação; nada submetido):** [ADR-0101](ADR-0101-distribuicao-desktop-pela-microsoft-store-2026-12-05.md), [ADR-0102](ADR-0102-cofre-fora-do-armazenamento-virtualizado-do-pacote-2026-12-05.md).

**Partilha segura entre contas (2026-12-03):** [ADR-0100](ADR-0100-partilha-segura-entre-contas-2026-12-03.md).

**Prova v2 pré-migração: importação manual de `.bak` e baseline legado no `restore-check` (implementado localmente em 2026-11-27, sem MonsterASP):** [ADR-0099](ADR-0099-prova-v2-pre-migracao-importacao-manual-de-bak-2026-11-27.md).

**Formulário de feedback simples, encaminhamento e convite único (implementado localmente em 2026-11-24, migration escrita e nunca executada):** [ADR-0098](ADR-0098-formulario-de-feedback-simples-encaminhamento-e-convite-2026-11-24.md).

**KPIs agregados e feedback no cofre e no Desktop (implementado localmente em 2026-11-18, sem migration):** [ADR-0096](ADR-0096-kpis-agregados-e-feedback-no-cofre-2026-11-18.md). Indicadores de contas, ativações Desktop, sincronização, quota e feedback calculados no servidor a partir das tabelas autoritativas, sem dados pessoais e sem alargar privilégios; ligações de feedback no cofre Web e no Desktop; privacidade e retenção no formulário. Parte do ADR-0089; o resto (pedido após uso real, SUS, contagem anónima) continua por implementar.

**Fotografia de perfil partilhada Web/WPF (aceite em 2026-11-16; integrada no `master` em 2026-11-17, ver nota de integração):** [ADR-0094](ADR-0094-fotografia-de-perfil-partilhada.md). Uma imagem normalizada até 50 000 bytes por conta, SQL separada do cofre, leitura privada e scope OAuth opcional para escrita Desktop.

**Manifesto cifrado dos backups externos:** [ADR-0093](ADR-0093-pvbak-full-v2-manifest-cifrado.md) aceita v2 apenas para destinos escolhidos; writer local em `AppDataVaultPaths` permanece v1 até decisão própria. Integrado no `master` em 2026-11-17 (refeito a partir do PR #23, ver nota de integração); gate operacional por destino físico e cópia pré-atualização pendentes. Renumerado: era o ADR-0084 do PR.

**Kit de recuperação offline — ADR-0057 aceite para o Desktop:** [decisão](ADR-0057-offline-vault-recovery-kit.md). O suporte Web/sync espera desenho próprio.

**Assistente inicial WPF e ativação de conta:** [ADR-0062](ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md). Instalações novas exigem ativação online, incluindo Free; uso local após ativação permanece offline e cofres existentes podem adiar associação. Desenho técnico e implementação pendentes. Substitui apenas o ponto 1 da ADR-0061.

**Autenticação inicial dos planos pagos:** [ADR-0061](ADR-0061-autenticacao-inicial-e-associacao-dos-planos-pagos.md). Lifetime Local, Pro Cloud e Family requerem conta/autenticação inicial, preservando unlock local, PVLL/v1, lease PVCE/v1 de sete dias e Family sem partilha criptográfica implícita. O ponto 1 sobre Free foi parcialmente substituído pela ADR-0062. Implementação e migração pendentes.

**Direito offline Pro Cloud no Desktop:** [ADR-0060](ADR-0060-direito-offline-pro-cloud-desktop.md). Política aceite: prova assinada por até sete dias; depois, unlock/leitura/exportação locais permanecem, escritas Premium e sync suspendem sem apagar dados. Emissão, validação Desktop e defesa contra rollback de relógio ainda pendentes.

**Produto confirmado, 2026-10-22 — comercial/extensão:** [decisões atuais](../commercial-and-extension-decisions-2026-10-22.md). Revê quotas/lugares/extras, preserva desconto Lifetime e aprova direção de extensão local Free/Lifetime; modo Cloud continua Pro. ADR-0055 e âmbito ADR-0047 emendados. Transporte local ainda sem ADR técnico aceite; proibição de escritas no Registry preservada.

**Proposta, não aceite — kit de recuperação do cofre:** [ADR-0057](ADR-0057-offline-vault-recovery-kit.md). Recuperação offline da password mestra; formato/migração/conservação em revisão, sem implementação. Não altera a recuperação MFA existente da ADR-0010/0056.

**Autenticação da conta Web:** [ADR-0053 — email/password, MFA TOTP e passkeys](ADR-0053-autenticacao-da-conta-web-e-passkeys.md). Supersede a ADR-0033 apenas no fluxo de autenticação da conta.

**OPAQUE — avaliação histórica:** [ADR-0054 — gate de interoperabilidade](ADR-0054-web-opaque-interoperability-gate.md). Mantém a avaliação e a decisão de não integrar OPAQUE.

**Alojamento, autenticação e recuperação Web:** [ADR-0056](ADR-0056-web-hosting-auth-and-recovery.md). Configuração via ASP.NET Core, passwords distintas, Data Protection para novos TOTP e códigos de recuperação apenas para conta/MFA.

**Recuperação da conta e isolamento criptográfico do cofre:** [ADR-0064](ADR-0064-account-recovery-and-vault-crypto-isolation.md). Recuperação de identidade nunca recupera chave/conteúdo do cofre; limitações atuais de email reset e de passwords legadas ficam explícitas.

**Checkout Stripe:** [ADR-0057](ADR-0057-checkout-stripe-test-only.md). Formulário incorporado apenas em test mode; sem fulfillment ou direitos, faturação live ou deployment.

**Abertura local do cofre Web:** [ADR-0055](ADR-0055-password-conta-e-abertura-local-do-cofre-web.md), com a correção de passwords distintas definida pela ADR-0056.

**Administração:** [ADR-0049](ADR-0049-identidade-administrativa-e-api.md).



**Direção atual:** [ADR-0046 — Desktop local, Web sincronizada e alojamento](ADR-0046-desktop-local-web-sincronizada-e-alojamento.md).

**Novo pedido comercial (2026-10-11):** [Free, Lifetime Local e Pro Cloud](../commercial-model-audit-2026-10-11.md); investigação concluída no âmbito estático, plano de implementação em revisão. Os ADRs comerciais anteriores abaixo são históricos onde contrariem o pedido.

**Modelo comercial anterior:** [site/Pro Lifetime](ADR-0041-site-publico-e-pro-lifetime.md), complementado por [produto](../product.md).

**Acesso Web:** [ADR-0047 — exclusivo Pro](ADR-0047-acesso-web-exclusivo-pro.md). Revê a exclusão anterior do serviço Web/sync da oferta Pro.

Branches antigas atribuíram números repetidos a decisões diferentes. Os nomes completos foram preservados para não quebrar evidências e ligações. Identificar uma decisão pelo título e nome do ficheiro, nunca só pelo número. ADR-0046 tem precedência nas escolhas atuais de produto/host; as invariantes técnicas e gates de segurança existentes mantêm-se.
