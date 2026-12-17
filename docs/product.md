> **Landing grafite — 2026-10-28:** direção aprovada e implementada no site público: tema único, ilustrações próprias, conteúdo comercial PT/EN e refinamento de navbar/offline/FAQ/download/rodapé. Build e 51 testes passaram; Lighthouse local 100/100/100/92 (limitação robots/CSP). Publicação autorizada, confirmação e limites no [relatório desta fase](landing-grafite-2026-10-28.md). Desktop/cofre Web e regras comerciais preservados.

# PocketVault — decisões do produto

> **Confirmação do teto — 2026-11-16:** o proprietário manteve o limite inicial em 25 contas ativas. A implementação reserva capacidade para inscrições pendentes válidas e conta contas Active numa transação SERIALIZABLE. A conclusão MFA cria estado Active antes da prova de email/pagamento; falta confirmar se reservar vaga desde o início da inscrição é a política pretendida.


> **Capacidade académica inicial — 2026-11-15:** o proprietário confirmou um máximo de 25 contas ativas e um teto Cloud agregado de 15 GB decimais (15 000 000 000 bytes), mantendo Pro a 5 GB por conta, Família a 150 MB partilhados e Free/Lifetime Local sem Cloud. A referência do MonsterASP.NET é 25 GB por website/subdomínio; o limite SQL indicado é separado, 2 GB por base no Premium Single. Os 10 GB restantes são margem planeada, não uma medição do uso real do website. A métrica da aplicação é lógica e o tamanho físico SQL/website tem de ser acompanhado separadamente. Ver [ADR-0091](decisions/ADR-0091-lancamento-academico-publico.md); nenhum alojamento ou limite de produção foi alterado.

> **Ativação inicial da conta e assistente WPF — 2026-11-14:** uma instalação nova exige autenticação online inicial em qualquer plano, incluindo Free. Depois da ativação, o uso local permitido continua offline; utilizadores com cofres de versões anteriores podem adiar a associação à conta. A autenticação não desbloqueia o cofre nem concede direitos pagos. A decisão substitui apenas o ponto 1 da ADR-0061; desenho técnico e implementação continuam pendentes. Ver [ADR-0062](decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md).

> **Kit de recuperação do cofre — direção aceite, 2026-10-22:** permitir recuperação offline da password mestra com chave independente preparada previamente. Desktop offline em implementação; Web/sync aguarda contrato próprio. V1 revela a chave transitoriamente para cópia manual. SMTP não é requisito; PDF/exportação automática ficou fora desta fase. Ver ADR-0057.

> **Histórico — autenticação inicial dos planos pagos, 2026-10-24 (ponto 1 parcialmente substituído):** Free podia começar sem conta; Lifetime Local, Pro Cloud e Family exigiam conta PocketVault e autenticação online inicial para ativar/associar direitos. Unlock do cofre permanece independente da rede. PVLL/v1 mantém compatibilidade e uso offline permanente após ativação; PVCE/v1 dura no máximo sete dias desde validação positiva, limitado ao período pago. Family usa autorização por membro sem partilha criptográfica implícita. Login Cloud em novo dispositivo recupera ciphertext para armazenamento local. A regra anterior de Free sem conta não se aplica a instalações novas; a ADR-0061 mantém-se nos restantes pontos. Ver [ADR-0061](decisions/ADR-0061-autenticacao-inicial-e-associacao-dos-planos-pagos.md), [ADR-0062](decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md) e [gates](pro-cloud-consolidation-2026-10-24.md); sem implementação operacional ou migração.

> **Landing comercial — concluída localmente, 2026-10-23:** cartões, comparação e FAQ PT/EN alinhados com as decisões de 2026-10-22: Pro 5 GB; Família cinco contas/10 GB; desconto Lifetime individual e extras revistos. Extras sempre visíveis por pedido do proprietário; +25 GB assinalado como fase posterior. Ponte local/autofill continuam planeados. Node 36/36; browser 16 combinações em 320/390/768/1440, temas e idiomas, sem overflow/erros/violações CSP nos percursos; limites Taste/leitor de ecrã documentados. [Evidência, capturas e retoma](landing-commercial-ui-2026-10-23.md). Sem backend/catálogo, extensão/Desktop, SQL, compra, push ou publicação.

> **Direção comercial e extensão local confirmadas — 2026-10-22:** [decisões atuais](commercial-and-extension-decisions-2026-10-22.md): Pro Cloud com 5 GB; Família com cinco pessoas/10 GB partilhados; extras revistos; desconto Lifetime de 15% no Cloud individual e renovações. Extensão local básica para Free/Lifetime, com ou sem Internet; modo Cloud continua exclusivo de Pro ativo. Catálogo, landing e implementação ainda não foram atualizados por esta decisão; sem ativação de vendas ou exceção à regra do Registry. A [análise de mercado](commercial-market-analysis-2026-10-22.md) preserva a fundamentação e cenários, não o estado executável.

> **Cancelamento Cloud — princípio confirmado, 2026-10-22:** cancelar a renovação mantém acesso até ao fim do período já pago; os dados não são apagados automaticamente no termo. Janela de exportação, retenção e operações após expiração continuam por definir. Não é promessa de acesso Cloud ilimitado após o termo. Ver planeamento.

> **Contas de clientes — planeamento, 2026-10-22:** o proprietário confirmou conta antes da compra, sem cartão; criar conta não concede cofre Web/sync. Desktop local não passa a exigir conta. Administração `/admin` mantém identidade separada. Proposta por fases para revisão, sem implementação autorizada; políticas comerciais ainda por fechar.

> **Recuperação do cofre — direção aprovada, 2026-10-22:** planear um kit preparado antecipadamente que permita recuperar os dados e definir outra password mestra sem depender de SMTP. Conta/MFA e cofre continuam separados. A recuperação existente ainda exige a password mestra. Especificação, plano e ADR-0057 são propostas em revisão, não funcionalidade disponível nem decisão criptográfica aceite. Conservação/exportação do segredo pendente; primeiro incremento local offline, Web/sync sujeito a desenho próprio. SMTP posterior não bloqueia o planeamento local.

> **Abertura automática do cofre Web — avaliação OPAQUE, 2026-10-20:** o proprietário aprovou a direção em que a password OPAQUE abre também o cofre no navegador, com reinscrição obrigatória das contas existentes, preservação dos cofres existentes e PRF de passkey quando suportado. Uma prova local cruzada demonstrou interoperabilidade prática entre Serenity Kit 1.1.0 e Vaultic .NET 1.4.0. Vetores RFC, revisão do wrapper e validação de deployment continuam pendentes antes da integração operacional. O fluxo atual da ADR-0053 ainda separa as passwords. Ver [ADR-0054](decisions/ADR-0054-web-opaque-interoperability-gate.md).

> **Conta Web — 2026-10-19:** a direção de autenticação foi atualizada pela [ADR-0053](decisions/ADR-0053-autenticacao-da-conta-web-e-passkeys.md): criar conta com email/password, confirmar TOTP por QR e oferecer passkey opcional; login com password+TOTP ou passkey. A password principal continua a abrir o cofre só no browser. O P azul de `branding/` é a marca ativa. Implementação local ainda aguarda validação de SQL Server/LocalDB e cerimónia WebAuthn; sem migração/deploy em Produção.

> **Isolamento de recuperação — 2026-11-05:** recuperar autenticação da conta nunca recupera a password principal, a chave ou o conteúdo do cofre. Recuperação de MFA/passkey/email pode restabelecer a sessão da conta; o cofre continua bloqueado até uma credencial criptográfica legítima. Email reset ainda não tem rota/UI pública. A perda da password principal e de todos os meios criptográficos legítimos pode resultar em perda definitiva dos dados. Ver [ADR-0064](decisions/ADR-0064-account-recovery-and-vault-crypto-isolation.md).

> **Atualização — persistência Web SQL Server, 2026-10-19:** a persistência Web/Server usa exclusivamente Microsoft SQL Server; SQLite mantém-se apenas no Desktop local. Os adaptadores, composição, migração/readiness e preflight foram convertidos. As dependências e ferramentas estão alinhadas com SQL Server; o importador só valida e escreve uma réplica cifrada em ficheiro. Build Release passou. A cobertura de integração Web antiga foi removida com o fixture específico; a cobertura HTTP ainda precisa de ser reconstruída sobre SQL Server antes de considerar a validação completa. Não houve migração de dados, operação em MonsterASP ou alteração de produção.

> **Atualização — 2026-10-15:** Fases 2A–2E e 3A–3B implementadas localmente. A Fase 3B aplica Lifetime Local validada às mutações Premium de notas/documentos; leitura/exportação, eliminação explícita e drafts mantêm-se, e sync Premium preserva fila/cursor sob negação. Ver [evidência 3B](licensing-phase3b-2026-10-15.md). Keyring de release vazio; não há licenças comerciais reais, emissão operacional ou cobrança. A missão integral continua em curso e o produto não está declarado pronto.


> **Atualização — provider Web SQL Server, 2026-10-19:** Web/Server usa Microsoft SQL Server; apenas a persistência local Desktop usa SQLite. MonsterASP.NET é o destino escolhido, mas ainda não foi validado. O provider Web SQL Server foi implementado no código local e testado com dados sintéticos em LocalDB; a base PostgreSQL existente e os ficheiros `.pvchunk` não foram migrados. Não fazer cutover, publicação ou escrita alojada sem plano operacional, backup/restauro e aprovação próprios. Ver [ADR-0052](decisions/ADR-0052-monsterasp-sqlserver-target.md) e [inventário de transição](monsterasp-sqlserver-transition-inventory-2026-10-17.md).

> **Histórico — estado de 2026-10-11:** Fase 3A implementada localmente: concessão Lifetime Local assinada, validação/ativação/restauro offline e store separado do cofre; emissor backend dependente de autoridade ainda não preparada. [Evidência da 3A](licensing-phase3a-2026-10-11.md), ADR-0051. O estado atual da integração está na atualização acima e no relatório da [Fase 3B](licensing-phase3b-2026-10-15.md).



> **Histórico — 2026-10-11:** Fase 2B implementada: catálogo comercial tipado/validado e cálculo puro, sem persistência ou UI. [Evidência e decisões](commercial-phase2b-2026-10-11.md). Fase 2A preservada; Fase 2C exige nova aprovação. Sem push/deploy.

> **Histórico — 2026-10-11:** Fase 2A aprovada e implementada apenas no domínio puro e testes. Ver [evidência e limites](licensing-phase2a-2026-10-11.md). Enforcement Desktop/Web, catálogo e backoffice continuam pendentes. 1 GB = 1 000 000 000 bytes; apresentação por confirmar. Fase 2B exige nova aprovação; sem push/deploy.

Decisões confirmadas pelo proprietário até 2026-10-11; novo modelo comercial pedido para auditoria antes da implementação. Este documento guarda escolhas estáveis; [estado-atual.md](estado-atual.md) descreve a implementação.

## Identidade e site

- Logótipo principal: **P com elementos brancos sobre azul**, preservado em [branding](../branding/README.md). Versão nítida com transparência exterior, sem moldura branca e com branco central preservado, aprovada em 2026-10-10. O cadeado de `img/logo.png` é histórico e não deve voltar a ser usado como marca principal.
- Azul e branco no modo claro; versão escura com o mesmo azul. Paleta já aprovada na [PR #6](https://github.com/Rnarciso15/PocketVault/pull/6): acento `#2F81F7`, hover `#4C93FF`, pressed `#1F63D1`, subtle `#14213D`, foco `#79B8FF`. O site usa variações de texto com contraste adequado.
- Site em português de Portugal e inglês, com troca de idioma e de tema.
- Domínios confirmados pelo proprietário em 2026-11-16: `pocketvault.pt` para o site público e `help.pocketvault.pt` para o Help Center; referências anteriores a `pocketvault.org` ficam históricas. Destino escolhido em 2026-10-17: MonsterASP.NET + SQL Server. Site público em `marketing/`, separado do cofre Web. DNS resolve ambos. HTTPS GET serve os dois sites, mas a raiz ainda anuncia canonical `pocketvault.org`; a origem pública do cofre Web continua por confirmar.
- **Emenda de implementação, 2026-10-21:** landing e Web/API ficam preparadas para o mesmo website ASP.NET Core (`/`, `/app`, `/api`) sem mover a fonte da landing de `marketing/`. Arranque usa configuração ASP.NET Core e SQL runtime; Recovery Secrets/DPAPI LocalMachine foram removidos do host Web (ADR-0056). Pacote local continua sem aprovação de publicação: falta validar key ring Data Protection e memória no painel, suites completas e deployment sintético.

- Primeira publicação: **brevemente**, apresentação do Desktop e comparação dos planos. O modelo Free/Lifetime Local/Pro Cloud está implementado no domínio/catálogo e o enforcement Lifetime Local Desktop está integrado; compra, emissão operacional, publicação e cobrança continuam desligadas. Sem ZIP Alpha ou download ativo até o lançamento estar pronto.

## Desktop e licença

O produto tem **Desktop Windows com cofre cifrado localmente e versão Web alojada, sincronizada com o Desktop**. O uso local não depende da disponibilidade do alojamento. O código de sincronização foi recuperado de outra cópia de trabalho e integrado. A próxima prioridade é validar o conjunto ponta a ponta; não afirmar disponibilidade pública. G4/VPN não são requisitos do produto. Ver [ADR-0046](decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md).

### Modelo comercial atual — atualização de âmbito e capacidade, 2026-10-25

Substitui a oferta anterior **Pro Lifetime com Web** descrita nos ADRs 0041/0047. O pedido integral, a investigação do código e o plano estão na [auditoria comercial](commercial-model-audit-2026-10-11.md). As regras abaixo são direção comercial; não significam funcionalidades bloqueadas ou disponíveis para venda.

| Plano | Preço pretendido | Direitos |
|---|---|---|
| Free | Gratuito | Passwords locais ilimitadas, CRUD, gerador, pesquisa/organização, backup cifrado e atualizações de segurança; sem Web/cloud nem criação/edição Premium |
| Lifetime Local | 9,99 € uma vez | Premium local: notas, documentos/anexos cifrados, melhorias locais e offline após ativação; permanente durante a vida comercial do produto; sem Web/sync/cloud |
| Pro Cloud | 1,99 €/mês ou 19,99 €/ano | Premium local durante a subscrição, Web e sync cifrada; direção revista em 2026-10-22 para 5 GB por conta; não concede Lifetime |

| Pro Cloud | 1,99 €/mês ou 19,99 €/ano | Premium local durante a subscrição, Web e sync cifrada; 5 GB decimais por conta (5 000 000 000 bytes); não concede Lifetime |

Lifetime válido dá 15% de desconto no Pro Cloud individual e renovações: 1,69 €/mês ou 16,99 €/ano, sem acumular campanhas nem descontar extras. Revisão confirmada em 2026-10-22: +5 GB por 1,49 €/mês ou 14,99 €/ano; +10 GB por 2,49 €/mês ou 24,99 €/ano; +25 GB por 5,99 €/mês ou 59,99 €/ano, este último só numa fase posterior. Um escalão de extras ativo por subscrição, mesmo ciclo/fatura; não existe extra de +1 GB nesta direção. Catálogo/calculadora ainda refletem a versão anterior e exigem atualização própria sem ativar vendas. Ver [decisões atuais](commercial-and-extension-decisions-2026-10-22.md).

### Pack Família Pro Cloud — preços aprovados, implementação pendente

O proprietário aprovou 4,99 €/mês ou 49,99 €/ano, revisto em 2026-10-22 para 1 titular + 4 membros (5 contas) e 10 GB numa bolsa partilhada. Cada membro adicional custa 1,49 €/mês ou 14,99 €/ano, sem aumentar automaticamente o armazenamento. O titular deverá gerir os membros e a subscrição. A versão de três contas é anterior; o catálogo ainda precisa de refletir a revisão, mantendo a oferta indisponível. Estes preços não ativam checkout nem direitos de conta.

O proprietário aprovou 4,99 €/mês ou 49,99 €/ano, incluindo 1 titular + 4 membros (5 contas no total) e 10 GB decimais agregados (10 000 000 000 bytes). Cada membro adicional custa 1,49 €/mês ou 14,99 €/ano. O titular deverá gerir os membros e a subscrição. Estes preços não ativam checkout nem direitos de conta; catálogo comercial tipado guarda os valores e mantém a oferta indisponível por omissão. A quota agregada e os memberships pertencem à Fase E; a B2 trata apenas a quota individual Pro.

O cofre familiar partilhado é um requisito aprovado, ainda indisponível. A ADR-0040 mantém cofres isolados e exige novo desenho criptográfico por utilizador, ADR de formato, migração versionada, backup cifrado pré-migração e testes de compatibilidade. Não criar envelopes/chaves/grants nem anunciar partilha antes de cumprir esses gates. Subscrições, alterações de plano, quantidade de membros, reconciliação de webhooks e cobrança Stripe também não estão implementadas. Não usar modo live, migrar bases existentes, publicar ou cobrar sem autorização e validação próprias. Ver a especificação Família e cobrança.

Expiração Cloud suspende Web/sync normal, preserva passwords locais e Lifetime independente. Sem Lifetime, notas/documentos locais existentes continuam consultáveis/exportáveis, com criação/edição bloqueadas. A especificação de 2026-10-22 mantém como requisito provisório, pendente de decisão na Fase D, 30 dias de leitura/exportação Web após o termo; isto não recupera chaves, password mestra ou conteúdo em claro. Preservar a política de retenção até decisão expressa; não implementar eliminação automática em downgrade. O site público mantém-se aberto.

**Emenda de validade offline Pro Cloud, 2026-10-24:** por decisão do proprietário, o Desktop pode honrar um entitlement Cloud assinado até sete dias desde a última validação online bem-sucedida. Findo o prazo sem renovação, desbloqueio local, leitura e exportação permanecem disponíveis; novas escritas Premium e sync são bloqueados e os dados locais/fila não são apagados. Subscrição expirada mantém leitura/exportação local; Lifetime válido é independente. A prova assinada, a integração com a autoridade Cloud e a política técnica contra alteração do relógio ainda não estão implementadas. Ver [ADR-0060](decisions/ADR-0060-direito-offline-pro-cloud-desktop.md).

Separar `LocalPremiumLifetime`, `CloudSubscriptionActive` e `CloudStorageQuota`; não usar `IsPro` como autoridade única. Validação Lifetime offline por concessão assinada, sem chave privada no cliente. A aplicação Desktop integra o enforcement local da Fase 3B; a chave pública de release/keyring está ausente, portanto o build não ativa licenças comerciais. Autoridade cloud e elegibilidade backend para desconto continuam pendentes.

Separar `LocalPremiumLifetime`, `CloudSubscriptionActive` e `CloudStorageQuota`; não usar `IsPro` como autoridade única. Free e Lifetime Local não incluem capacidade Cloud. Validação Lifetime offline por concessão assinada, sem chave privada no cliente. A aplicação Desktop integra o enforcement local da Fase 3B; a chave pública de release/keyring está ausente, portanto o build não ativa licenças comerciais. A B2 não liga autoridade persistente Cloud, Stripe/billing/subscrições, extensão local, PVCE ou mudanças criptográficas; direitos Cloud continuam fail-closed até fonte server-side aprovada. A Fase D trata billing e políticas comerciais de expiração/downgrade; a Fase E trata memberships e quota agregada Família.


**Histórico, substituído em 2026-10-17/19:** Cloudflare Workers/D1/R2 e Pages/Workers foi uma hipótese anterior. O destino atual é MonsterASP.NET + SQL Server. O provider já foi convertido e testado localmente; a compatibilidade do alojamento e a migração dos dados permanecem por validar. Não voltar a discutir G4/VPN como requisito.

### Ainda por confirmar para operação comercial e cloud

Identidade multi-conta, percurso de migração do alojamento, dispositivos/ativação/transferência/revogação, formato e autoridade da prova Pro Cloud, mitigação do rollback do relógio, regras de extras/cancelamento, retenção e condições fiscais/pagamentos. A janela offline Pro de sete dias foi decidida em 2026-10-24; emissão/validação Desktop ainda não existem. Os preços base, desconto e recuperação de 30 dias já foram fornecidos. As fases locais de catálogo e dashboard 2A–2E estão implementadas; emissão, faturação e operação cloud continuam por decidir/operacionalizar.

## Critério de lançamento

Cumprir ADR-0038 e SECURITY.md: revisão de segurança, distribuição preparada, íntegra por SHA-256 e validada em instalação/atualização/desinstalação; a assinatura Authenticode é recomendada, mas não obrigatória, salvo exigência externa específica, condições comerciais, termos/privacidade e suporte. O site «brevemente» não implica que o Desktop esteja pronto para venda.

## Backoffice administrativo — fases 2A–2E implementadas


## PocketVault Web — autenticação de conta e abertura local do cofre (revisto em 2026-10-21)

O utilizador define uma password da conta e uma password mestra distintas. A password de conta autentica via Identity/TOTP e o servidor guarda o hash; a password mestra é usada apenas pelo browser para criar/abrir o cofre. A password mestra e os dados decifrados não são enviados ao servidor. Isto não é OPAQUE nem autenticação Zero-Knowledge: o servidor de autenticação recebe a password de conta por HTTPS. A abertura automática reaproveita apenas um valor introduzido explicitamente como password mestra, nunca a password Identity. Cabeçalhos existentes não são substituídos automaticamente. Ver [ADR-0056](decisions/ADR-0056-web-hosting-auth-and-recovery.md).

## Decisões comerciais e de identidade — 2026-10-22

Conta, membership e vault são conceitos separados. Conta pode existir sem vault; o registo não cria membership nem concede Cloud/sync. A Fase A planeada abrange apenas backend e testes sintéticos, mantendo registo público fechado até haver verificação de contacto aprovada. O canal aprovado como direção futura é email verificado para a conta e recuperação da conta; nunca recupera password, chaves ou conteúdo do vault. Consultar a proposta de contas e planos Cloud.

Cancelar Pro Cloud mantém acesso até ao fim do período pago. Seguem-se 30 dias de leitura/exportação apenas pela Web; sync, escrita remota e modo Cloud da extensão ficam bloqueados no termo. Sem apagamento automático: retenção até pedido explícito de eliminação é provisória; política final de dados e backups é gate antes de faturação. Família usa quota partilhada com reserva transacional. O modo Cloud da extensão requer Pro ativo/membership autorizada; a integração local básica passa a ser direção aprovada para Free/Lifetime sem conta Cloud nem Internet, preservando bloqueio e direitos locais. A ponte Desktop e o preenchimento ainda não estão implementados. Ver [decisões atuais](commercial-and-extension-decisions-2026-10-22.md). Estes pontos são decisões de desenho, não comportamento implementado.

**Etapa 3T, 2026-10-26:** `/vault-local` é uma rota opcional sem conta ou sync, isolada em IndexedDB por perfil/origem e limitada a entradas/notas cifradas. Não altera o cofre Web autenticado/sincronizado nem o demo volátil. Pode perder-se quando o browser limpa ou evicta os dados do site; não existe backup/recuperação nesta versão. Ver [ADR-0057](decisions/ADR-0057-persistencia-cifrada-local-no-browser.md).
## Recuperação da conta — estado local

A reposição da password da conta por email foi implementada localmente com prova atual do endereço e não recupera nem altera o cofre. Ainda não está publicada nem validada no alojamento. Pedidos são processados pelo worker/outbox quando a entrega está ativa; com entrega desativada, não ocupam a capacidade da outbox e a resposta permanece neutra. Um ensaio local aleatorizado reduziu a separação das distribuições de latência, mas não demonstra equivalência temporal na rede ou em produção. A password de conta chega ao Identity; se for reutilizada como password principal, o mesmo texto chega ao servidor. Não anunciar garantias absolutas de não transmissão ou resistência a enumeração temporal. Ver [ADR-0064](decisions/ADR-0064-account-recovery-and-vault-crypto-isolation.md) e [auditoria](account-recovery-vault-isolation-2026-11-05.md).

> **Direção académica — 2026-11-14 (nota histórica):** decisões aceites em [ADR-0091](decisions/ADR-0091-lancamento-academico-publico.md): âmbito Desktop/Web/extensão/Família completo, registo público, planos diferenciados via Stripe Sandbox, Família cinco pessoas/150 MB partilhados e AGPLv3 sujeita a revisão de compatibilidade. A implementação e validação evoluíram em 2026-11-16; ver o estado e limitações atuais no [relatório](testing/academic-candidate-validation-2026-11-16.md) e plano.
