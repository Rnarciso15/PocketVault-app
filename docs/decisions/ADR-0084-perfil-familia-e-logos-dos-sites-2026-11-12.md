# ADR-0084 — Perfil, família e logos dos sites (2026-11-12)

Estado: **aceite** pelo proprietário em 2026-11-12 (respostas a perguntas na sessão de fecho). **Nada disto está implementado**: é trabalho **pós-RC** e respeita o congelamento de funcionalidades do [plano do RC](../release-candidate-plan-2026-11-11.md). Substitui as perguntas em aberto de [family-profile-wpf-proposal.md](../family-profile-wpf-proposal.md) sobre armazenamento da fotografia, âmbito da família e primeira fatia. Não autoriza publicação, cobrança nem alteração de produção.

| # | Decisão | Consequência / ressalva |
|---|---|---|
| 1 | **Fotografia de perfil do titular guardada no servidor, cifrada, com sincronização** entre Desktop e Web. | «Cifrada» entende-se como o resto do produto: **cifrada no cliente** (a mesma cripto aceite para registos/documentos, sem inventar formato novo) e o servidor guarda só bytes opacos. Exige limites de bytes/píxeis, re-codificação e remoção de EXIF **antes** de cifrar, nome aleatório, quota própria, retenção e eliminação na eliminação de conta (ADR-0080), cópia de segurança e restauro. Formato novo de registo = ADR de formato + migração versionada (AGENTS.md). |
| 2 | **Família: só subscrição e quota** (plano Família: cinco pessoas, 10 GB). Cada pessoa mantém conta e cofre próprios; **sem cofre partilhado** nesta fase. | O titular vê membros, estado e espaço usado, **não** dados nem fotografias dos membros (como a foto é cifrada no cliente, o servidor não a mostra a terceiros). Os cofres partilhados continuam bloqueados por desenho e fora do beta. |
| 3 | **Primeira fatia pós-RC: perfil e família juntos** (titular, convite e gestão de membros, avatar). | Fatia grande: antes de código, decidir o modelo de dados (subscrição familiar, `family_memberships`), a autorização (a conta vem sempre da sessão, nunca do cliente), as métricas de espaço (só de um serviço autoritativo) e o catálogo/direitos (`FamilyCloudOffer` continua indisponível até haver faturação real). |
| 4 | **Logos dos sites das credenciais descarregados por opção do utilizador**, guardados **cifrados no cofre**. A opção vive nas **Definições**, desligada por omissão, e o **tutorial inicial** (a criar) pergunta se a quer ativar; ao guardar uma password já não pergunta de cada vez. | Contraria a regra atual de `branding/services/README.md` («nenhum pedido de favicon»): passa a haver um pedido ao site, que revela a esse site o interesse do utilizador. Por isso só com consentimento explícito, texto claro e **desligada por omissão**. A promessa de privacidade e o texto da política têm de mudar no mesmo trabalho. |

## Notas técnicas para a implementação do ponto 4

- **Web:** a CSP restritiva (`connect-src 'self'`) e o CORS impedem o cliente Web de descarregar ícones de outros sites. A Web só mostra logos já guardados no cofre; não os descarrega. Relaxar a CSP é recusado.
- **Extensão:** ao guardar a password a partir de uma página, o ícone pode ser lido **na própria página** (`<link rel="icon">`, pedido do mesmo site que o utilizador já visita), sem destino novo. Depende do pedido «Guardar password?» (T23, congelado, ramo `feat/extension-save-prompt-20261111`).
- **Desktop:** pedido HTTPS do cliente, só com a opção ativa, com limites de tamanho e tempo, descodificação segura e re-codificação; o URL da credencial nunca vai ao servidor PocketVault.
- Armazenamento: imagem pequena (limite por ícone), cifrada no cofre; a exportação/backup inclui-a. Os 72 domínios do catálogo local mantêm-se como alternativa sem rede (monograma ou logo aprovado).
- O tutorial inicial não existe: é pré-requisito do «perguntar na criação da conta».

## Risco se estiver errado

Fotografia no servidor e descarga de logos aumentam a superfície de ataque (parsers de imagem, SSRF no lado Desktop se um dia passar pelo servidor, retenção de dados pessoais). Mitigação: re-codificação, limites duros, opção desligada por omissão, revisão de segurança antes de ligar e nenhum pedido de logo a partir do servidor PocketVault.

## Adenda: tutorial inicial (decisões do proprietário, 2026-11-12)

Pré-requisito do ponto 4 («perguntar ao criar a conta»). Continua **sem implementação**, pós-RC.

| # | Decisão | Nota |
|---|---|---|
| T1 | **Desktop e Web com o mesmo guia** (mesmas etapas e textos). | As escolhas que tiverem sentido na conta (por exemplo a dos logos) sincronizam; as locais (bloqueio, clipboard, cópia de segurança) ficam no dispositivo. |
| T2 | **Assistente curto em passos**: 4 a 6 ecrãs, uma escolha cada, «Saltar» sempre visível, reabrível em Definições. | Acessível por teclado e leitor de ecrã; nenhuma etapa obrigatória para usar o cofre. |
| T3 | **Escolhas perguntadas:** logos dos sites (desligado por omissão, com aviso de privacidade); bloqueio automático e limpeza do clipboard; Authenticator (MFA) e kit de recuperação; primeira cópia de segurança completa e extensão do browser. | Cada escolha só muda a definição correspondente; nenhuma é ativada sem o utilizador escolher. |
| T4 | **Arranca uma vez, após o primeiro desbloqueio**; reabre em Definições > Rever o tutorial. | Não repete por versão. As etapas novas futuras ficam para uma decisão própria. |

Por desenhar antes de código: o estado «tutorial concluído/saltado» (local por dispositivo; a Web pode guardá-lo por conta), os textos em PT e EN com o Centro de Ajuda («Primeiros 10 minutos»), a ligação ao pedido «Guardar password?» da extensão e as verificações humanas de acessibilidade (G6).

## Adenda 2: respostas às perguntas abertas da especificação (2026-11-12)

Fecha as perguntas P-01 a P-15 de [`docs/specs/perfil-familia-logos-tutorial-2026-11-12.md`](../specs/perfil-familia-logos-tutorial-2026-11-12.md) §16. O que **diverge da recomendação** da especificação está marcado (≠). Continua sem implementação. Os ADR [0085](ADR-0085-formato-dos-registos-de-perfil-e-icones.md) (formato dos registos), [0086](ADR-0086-modelo-da-familia.md) (modelo da família) e [0087](ADR-0087-excecao-de-rede-dos-logos.md) (exceção de rede dos logos) estão redigidos como **propostos** e aguardam aprovação do proprietário; a especificação e o plano foram revistos em conformidade. Perguntas ainda abertas: P-11 e as novas P-16 a P-23 (§16.2 da especificação).

| # | Resposta do proprietário | Consequência |
|---|---|---|
| P-01 ≠ | **Uma família só existe se o plano Família for pago**, mesmo com a Stripe em Sandbox: «tudo montado como se fosse real, mas não é». Nada de concessão administrativa. | O checkout do plano Família (subscrição, preço do catálogo) usa o mesmo caminho do Pro Cloud em Sandbox; o webhook com a subscrição ativa cria o grupo e o titular; o direito deriva do estado da subscrição (como `ProCloudLifecycle`), com as mesmas regras de reembolso e disputa do ADR-0083. A oferta Família fica visível só na composição Sandbox. Mantém-se a regra de que o catálogo, sozinho, nunca concede direitos. |
| P-02 ≠ | **Teto por membro configurável pelo titular**, com 3 perfis standard por tipo de uso e um 4.º personalizado: **Passwords 250 MB, Notas 2 GB, Documentos 5 GB**. | A bolsa de 10 GB continua a ser o limite autoritativo; o teto de cada membro é uma tabela nova de configuração aplicada na contabilidade de quota (a soma dos tetos pode exceder a bolsa). Exige teste de concorrência da ordem de locks bolsa→conta. |
| P-03 | O convite de família **não dispensa** o convite de registo do beta. | — |
| P-04 ≠ | O titular vê **imagem de perfil, email, MB/GB e nome** de cada membro. O membro vê o total da bolsa e o seu uso, não os outros membros. | Choca com a foto cifrada no cliente (decisão 1): resolve-se com um **avatar de família separado**, opcional (opt-in do membro), pequeno, re-codificado e legível pelo servidor; a foto privada continua cifrada e só do membro. Email completo (não mascarado). O ADR 0085 trata o formato. |
| P-05 ≠ | **O titular dissolve a família sozinho**, sem transferência de titularidade. | Botão na Web com MFA recente; os membros ficam com 30 dias de leitura e exportação (decisão da especificação). |
| P-06 | Gestão **só na Web**; o Desktop lê e remete. | — |
| P-07 | Sem processo isolado para descodificar imagens na primeira versão. | Limites duros, lista de formatos e re-codificação; risco residual registado; reavaliar após fuzzing. |
| P-08 | Retenção como a faturação (hipótese de 10 anos, a confirmar com o contabilista); convites expirados purgados aos 90 dias. | — |
| P-09 | A extensão só escreve ícones depois do T23, com o âmbito estreito `vault.icons.write` e revisão de segurança. | — |
| P-10 | Na Web os passos sem escolha aparecem como informativos. | — |
| P-11 | (sem resposta; vale a recomendação) a aplicação continua só em pt-PT. | Confirmar mais tarde. |
| P-12 ≠ | **Nome e Apelido obrigatórios na criação de conta.** | Registos novos pedem nome e apelido. Contas existentes cujo nome é o email: por confirmar (a especificação recomendava limpar para nulo e pedir o nome no perfil). |
| P-13 | Novo código do Authenticator para **remover membro e dissolver**; convidar e sair não. | — |
| P-14 | Uma conta com Pro Cloud individual pode aceitar o convite, com aviso e sem cancelar automaticamente. | — |
| P-15 ≠ | Ao ligar a opção, o Desktop **vai buscar logo** os logos das credenciais já existentes. | O texto de consentimento tem de dizer isso com clareza (nº de credenciais e que cada site recebe um pedido); descarga com concorrência baixa, limites de tamanho e tempo, botão Cancelar e progresso. |

## Adenda 3: tutorial completo de seis passos no Desktop e na Web (2026-11-24)

Implementa a adenda T1 a T4 (pedido do proprietário de 2026-11-24). Local, sem push, sem migração, nada em produção, dados sintéticos. **Não implementa a descarga de logos** (ponto 4 continua por fazer: a opção só pergunta e guarda a definição), nem o perfil/família (outro trabalho) nem o artigo de Ajuda.

| Tema | Decisão tomada na implementação |
|---|---|
| Passos | Seis, por esta ordem (a do pedido, que difere da §11.3 da especificação): **Proteger o acesso** (kit de recuperação e Authenticator), **Bloqueio e área de transferência**, **Fazer a primeira cópia de segurança**, **Preencher no browser** (extensão), **Mostrar os logos dos sites?** e **Está feito** (resumo). Os dois tempos de segurança ficam **no mesmo ecrã** para caber nos seis passos pedidos (a especificação tinha-os separados); é o único ecrã com duas escolhas. |
| Contrato único (T1) | `design-system/onboarding/guide.pt-PT.json` é a fonte dos títulos, textos, ordem e notas por modo. A Web importa-o (Vite) e o Desktop incorpora-o (`EmbeddedResource`, `WithCulture="false"`: o `pt-PT` no nome seria tomado por cultura de satélite). Só as notas, as ações e o que cada cliente consegue fazer mudam. |
| Modos | Web: demonstração, cofre local, conta genérica, Free, Lifetime Local, Pro Cloud e **Família** (agora distinto de Pro Cloud). Desktop: cofre local e Lifetime Local (os únicos que a aplicação distingue hoje; Free, Pro Cloud e Família não são detetáveis no Desktop). |
| Escolhas | «Agora não» avança sem alterar nada; cada escolha só grava a sua definição: os tempos (Desktop, pelo mesmo caminho de Definições › Segurança, só neste computador) e os logos. A Web mostra os tempos como informativos (bloqueio fixo, o browser não garante limpar a área de transferência). Cópia de segurança e extensão abrem os fluxos existentes (Desktop: página Backups e guia no servidor configurado; Web: guia). |
| Logos | Desligados por omissão, com o aviso de privacidade completo e a nota «por agora só guarda a escolha». **Divergência do pedido:** a definição **não** sincroniza com a conta. O registo de preferências sincronizado depende do [ADR-0085](ADR-0085-formato-dos-registos-de-perfil-e-icones.md) (novo propósito de envelope, tipo de registo e migração), ainda **proposto**. Fica por dispositivo: `config/site-logos.json` no Desktop (`AppDataVaultPaths`) e `localStorage` (`pocketvault.siteicons.v1`) na Web, injetado pelo ponto de entrada (o módulo da página nunca lhe toca). Quando o ADR-0085 for aceite, a leitura passa para o registo `siteIcons.enabled` sem mudar o contrato do guia. |
| Estado «concluído/saltado» | Desktop: `config/onboarding.json` (como antes). Web: `localStorage` `pocketvault.onboarding.v1` com `try/catch`; **não** por conta (seria um registo novo, o mesmo bloqueio do ADR-0085). Esc e «Saltar o tutorial» gravam «saltado»; **bloquear o cofre fecha o tutorial sem gravar resposta** (como já fazia a Web; a §11.1 dizia «equivale a Saltar»), por isso volta no desbloqueio seguinte enquanto estiver pendente. |
| Janela do Desktop | Deixou de ser modal: as ações abrem páginas da janela principal e o tutorial continua por cima; reabrir pelas Definições ativa a janela já aberta. |
| Língua | Só pt-PT (P-11 sem resposta, vale a recomendação); sem texto em inglês. Tratamento por «tu», glossário de 2026-11-17. |

**Por fazer:** interruptor «Mostrar logos dos sites» em Definições (só se vê e muda no tutorial reaberto), ligação ao registo sincronizado (ADR-0085), descarga e consentimento retroativo (§10.5), artigo «Primeiros 10 minutos» e a frase do guia público sobre «assistente de 3 passos» (Ajuda, fora deste trabalho), menção da chave `pocketvault.onboarding.v1` / `pocketvault.siteicons.v1` na política de cookies, verificação humana de acessibilidade (NVDA, Narrador, 200 %).
