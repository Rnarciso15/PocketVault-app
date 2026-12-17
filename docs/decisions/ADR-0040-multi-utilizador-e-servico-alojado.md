> **Persistência de quota — 2026-10-24:** create/update de records e reservas usam helper comum para `sp_getapplock`, ownership, expiração e contabilidade. Mantém `DATALENGTH`/bigint dentro da transação SQL; não introduz EF Core nem altera schema nesta refatorização. Evidência e limites em [auditoria](../persistence-audit-2026-10-24.md).

> **Emenda de produto, 2026-10-10:** [ADR-0046](../decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md) prevalece em alojamento e direção: Desktop local cifrado + Web sincronizada; Cloudflare/MonsterASP por escolher; G4/VPN não são requisitos. Preservam-se as invariantes técnicas e gates de segurança. Descrições anteriores de cloud-first ou host obrigatório são históricas.

> **Implementação parcial da Fase B1, 2026-10-24:** a identidade autenticada, membership e `vault_id` são verificadas separadamente pelas rotas Cloud; entitlement server-side é reavaliado por pedido e a composição de runtime não concede direitos. Quota lógica Pro é por conta e sincronizada transacionalmente com reservas de uploads. Estas alterações não abrem registo público nem provam operação comercial. O direito Family/bolsa partilhada, verificação de contacto, revisão independente e gates operacionais continuam pendentes. Ver [relatório B1](../cloud-rights-quota-phase-b1-2026-10-24.md); esta nota não altera formatos, chaves ou criptografia.

# ADR-0040 — Vários utilizadores: o PocketVault passa a ter um serviço alojado

**Estado:** **aceite como direção pelo dono em 2026-10-01; alojamento decidido (G4 em casa atrás de um túnel, contra a recomendação).** **Nada está implementado** e **nada se promete nem se abre a terceiros** antes dos pré-requisitos duros abaixo. As decisões dependentes (alojamento, identificação de contas, modelo comercial, entidade legal) estão em «Decisões ainda abertas». · **Data:** 2026-10-01
**Relacionadas:** ADR-0014, ADR-0023, ADR-0025, ADR-0027, ADR-0030, ADR-0031, ADR-0033, ADR-0036, ADR-0038, ADR-0039
**Altera:**
- ADR-0039: a parte «fora de âmbito: vários users» passa a estar em âmbito; a credencial de dispositivo passa a ser **por conta**; e «via Tailscale» fica só para os desktops do dono (ver decisão 6).
- ADR-0038, decisão 6: «sem conta, sem nuvem» deixa de ser verdade para o serviço alojado (decisão 9).
- ADR-0033: a conta única com TOTP passa a **uma conta por utilizador**.
- ADR-0023 e o `threat-model.md`: a política de «só tailnet» não serve um serviço aberto a pessoas fora da rede do dono.
- `project-context.md`, `AGENTS.md`, `overview.md`, `README.md`: «offline, sem conta, sem nuvem» passa a valer só para o Desktop independente.

**Não altera:** zero-knowledge (o servidor nunca vê a password, a chave nem texto em claro), PVLT, AAD, KDF, nem nenhum envelope. Não há criptografia nova. **Partilha de cofres entre utilizadores continua fora de âmbito** (decisão 2).

## Contexto

O ADR-0039 deixou «vários users» fora de âmbito. O dono decidiu agora que o PocketVault tem **vários utilizadores** e escolheu: **ele aloja o servidor para todos** (um serviço seu), **cofres isolados por utilizador** (sem partilha) e **registo aberto** (qualquer pessoa cria conta).

O que isto muda, sem rodeios: o PocketVault deixa de ser só uma aplicação offline para quem a instala e passa **também** a ser um serviço em que o dono guarda dados cifrados de terceiros. O zero-knowledge atenua o risco (o servidor nunca vê passwords nem texto em claro) mas **não o elimina**: o servidor continua a guardar a conta de cada pessoa, o contacto de verificação, endereços de rede, datas, o número e o tamanho dos registos (o ADR-0014 já regista que o número de entradas é inferível) e backups. É dado pessoal, e quem o guarda tem obrigações.

Hoje o Web é o servidor **do próprio dono**, numa máquina doméstica (o G4, Windows 11), acessível **só pela tailnet**, com **uma conta** (TOTP, ADR-0033) e um cofre. Nada disso foi desenhado para estranhos.

## Decisão

1. **Dois modos, ambos válidos.** (A) **Desktop independente:** offline, sem conta, sem nuvem — continua e é o que a página pode prometer hoje. (B) **Serviço alojado pelo dono:** contas, sync (ADR-0039), Web. «Sem conta, sem nuvem» só é verdade em (A). O sync é sempre opcional e desligado por omissão.
2. **Cofres isolados por utilizador.** Cada conta tem o seu cofre (e os seus desktops), sem partilha. **Partilha** (família, equipa) precisaria de criptografia nova (chaves por utilizador): ADR de formato, migração e testes de compatibilidade, e fica fora de âmbito.
3. **Registo aberto.** Qualquer pessoa pode criar conta. Isto é a decisão com mais superfície de ataque e abuso, e obriga a (implementar antes de abrir a terceiros): limite de taxa por origem e por conta; verificação de um contacto; quotas por conta (armazenamento, dispositivos, tamanho e número de backups); resistência à enumeração de contas (a mesma resposta para «existe» e «não existe»); bloqueio por tentativas **por conta**, nunca global (hoje o bloqueio de 15 minutos é por conta e há uma só, por isso quem estivesse na rede bloqueava o dono; com várias contas isto não pode ser um vetor entre elas); recuperação e eliminação de conta; suspensão de uma conta abusiva.
4. **Autenticação: uma conta por utilizador**, com TOTP (ADR-0033) como controlo de acesso ao ciphertext, e continua a **não** substituir a password principal do cofre. Como se **identifica** uma conta (e-mail ou nome) e como se verifica está **por decidir** (decisão aberta 2). **Sem a password principal não há recuperação** (zero-knowledge): isto tem de ser dito ao utilizador antes de criar conta.
5. **Isolamento entre utilizadores é uma invariante, não um detalhe.** Toda a leitura e escrita é restrita ao cofre da conta autenticada, verificado no servidor em cada rota (o `404` por falta de pertença já existe); identificadores de cofre e de registo não dão acesso por serem conhecidos; há **testes de isolamento entre contas** (a conta A nunca lê, escreve, lista, apaga nem consome a quota da conta B), incluindo as rotas de documentos, de sync e de backups; nenhum registo, métrica ou mensagem de erro mistura contas. Entra em `security-invariants.md`.
6. **A exposição passa a ser pública, e o alojamento é o G4 em casa, atrás de um túnel (escolha do dono, 2026-10-01).** Utilizadores de fora não estão na tailnet do dono, por isso um registo aberto **não funciona** «só pela tailnet»: isto contradiz a política do ADR-0023 e do `threat-model.md` e a ligação «via Tailscale» do ADR-0039 para estes utilizadores. A tailnet **mantém-se** para o dono (administração, os seus desktops, a rotina de backup). O serviço fica no **PC doméstico Windows 11 (o G4)**, publicado por um **túnel** (sem portas abertas no router), em vez de um alojamento profissional.
   - **Contra a recomendação do assistente**, que era um Linux num VPS ou contentor na UE (ou um Windows Server numa VM na UE). A recomendação mantém-se registada: disponibilidade, energia, rede doméstica, atualizações e segurança física de **dados de terceiros** passam a ser problemas do dono. Esta escolha **tem de ser revista** antes de abrir o registo a quem o dono não conheça e antes de cobrar dinheiro; o ADR-0040 não a trata como definitiva.
   - **Condições mínimas desta opção (M2):** sem portas de entrada abertas no router; uma máquina e uma conta de Windows **dedicadas** ao serviço, separadas dos dispositivos pessoais (segmento de rede próprio sempre que possível); atualizações automáticas do Windows e do runtime; energia (UPS) e arranque automático depois de falhas; **backup fora da casa**, cifrado, com restauro provado; monitorização e alertas; TLS e cabeçalhos de reencaminhamento de confiança configurados deliberadamente (o `threat-model.md` já avisa que um proxy sem configuração deliberada é um risco); limites de taxa e de tamanho no próprio serviço, não só no túnel.
   - **O fornecedor do túnel entra no modelo de ameaça.** Se terminar o TLS, vê o tráfego em claro à passagem (cookies de sessão, códigos TOTP, o ciphertext); a password principal e o texto em claro do cofre continuam fora do alcance dele (zero-knowledge), mas é uma confiança nova, que tem de ser escolhida e declarada. A escolha do túnel (por exemplo o Funnel da Tailscale ou um serviço de terceiros, com propriedades diferentes) é da M2.
   - **O ISP e a casa:** confirmar que o contrato de internet permite alojar um serviço para terceiros, e que o IP não é exposto ao utilizador final.
   - O DPAPI do Web (`DpapiTotpSecretProtector`, `RecoverySecretStore`) **não** precisa de mudar nesta opção, porque o servidor continua a ser Windows; liga os segredos àquela máquina, o que torna **ainda mais importante** o backup dos segredos (já coberto pela rotina do host) e a recuperação do G4 numa máquina nova.
7. **Obrigações de operador, pré-requisitos duros antes de **qualquer** utilizador externo** (o assistente não é advogado: confirmar com quem de direito):
   - termos de serviço e política de privacidade; entidade responsável e contacto;
   - RGPD: base legal, registo de tratamento, direitos dos titulares (acesso, retificação, eliminação), prazo e processo de eliminação (incluindo backups), notificação de violações de dados dentro de 72 horas;
   - retenção, eliminação de contas inativas e política de abuso;
   - backups de dados de terceiros **e restauro provado** (o backup gate do ADR-0036, agora para todos os cofres), com a cópia fora do servidor cifrada;
   - monitorização, resposta a incidentes e um interruptor para suspender contas ou o registo;
   - **revisão de segurança independente do serviço** (não só do cliente) e teste de intrusão, antes de abrir o registo;
   - suporte, e a declaração honesta do que **não** se garante (disponibilidade, recuperação de password).
8. **Modelo comercial** (grátis, pago, quotas) está por decidir (decisão aberta 4); faturação e pagamentos ficam fora de âmbito até haver decisão.
9. **Comunicação pública (revê o ADR-0038, decisão 6).** A afirmação «offline, sem conta, sem nuvem» só se faz para o Desktop independente. Se a página mencionar o serviço, diz que os **dados cifrados ficam em servidores do operador**, o que é e o que não é visto pelo servidor, e **não promete disponibilidade nem recuperação**. **Nada do serviço se anuncia** antes dos pré-requisitos da decisão 7. Continua a valer: nunca publicar a stack nem a infraestrutura.
10. **Ordem das fases (revê o ADR-0039).** O modelo de contas vem **antes** da credencial de dispositivo, porque esta passa a ser por conta e por dispositivo.
    - **M0** — decisões e documentação (esta e as abertas abaixo);
    - **M1** — modelo de contas e isolamento no Web (várias contas, TOTP por conta, quotas, testes de isolamento entre contas);
    - **M2** — exposição pública e endurecimento (alojamento, TLS, proxy, limites, monitorização);
    - **M3** — obrigações legais e operacionais (decisão 7), incluindo o backup gate para todos os cofres;
    - só então o ADR-0039: F1 (credencial de dispositivo, rota de `.pvbak`), F2 a F6;
    - **nenhum utilizador externo antes de M1, M2 e M3**. Até lá o serviço continua a ser só do dono.

## Decisões ainda abertas (o dono decide)

1. ~~Onde se aloja~~ — **decidido (2026-10-01): o G4 em casa, atrás de um túnel**, contra a recomendação do assistente e sujeito a revisão antes de abrir a desconhecidos ou de cobrar (decisão 6). Fica por escolher o fornecedor do túnel (M2).
2. **Como se identifica e verifica uma conta** (e-mail? nome?), e se o contacto de verificação é um dado pessoal que o serviço aceita guardar.
3. **Entidade legal e jurisdição**: quem é o responsável pelo tratamento (pessoa singular ou empresa), em que idiomas se publicam os termos e a privacidade.
4. **Modelo comercial e quotas** (grátis, pago, limites por conta).
5. **Eliminação de contas inativas** e prazo de retenção de backups de contas eliminadas.
6. **Moderação de abuso**: quem decide suspender, com que critério e com que aviso.

## Consequências e riscos

- **É a maior mudança do projeto.** Passa de uma app pessoal a um serviço com utilizadores, e o risco muda de natureza: uma falha de isolamento ou uma fuga de dados passa a afetar terceiros, com consequências legais, não só técnicas.
- **O zero-knowledge protege o conteúdo, não os metadados.** A conta, o contacto, a rede e o volume de uso são dados pessoais e entram na análise de privacidade.
- **«Registo aberto» + máquina doméstica = má combinação** (o dono escolheu-a mesmo assim). Disponibilidade, atualizações, energia, rede doméstica e segurança física deixam de ser só um problema do dono, e o fornecedor do túnel passa a ser um terceiro de confiança. A decisão 6 fixa as condições mínimas e obriga a rever a escolha antes de abrir a desconhecidos ou de cobrar.
- **Honestidade na página.** Quem foi atraído por «sem nuvem» tem de perceber que o serviço guarda dados cifrados fora do seu computador.
- **Dependência do trabalho existente:** o backup gate do ADR-0036 ainda **não** está cumprido, e a revisão de segurança de 2026-09-29 tem achados por fechar (`docs/security-review-20260929.md`). Ambos são pré-requisitos.
- **A conta única atual (ADR-0033) e o bloqueio global de TOTP** têm de ser reescritos para várias contas (M1), sem permitir que uma conta bloqueie as outras.

## Alternativas rejeitadas

- **Cada utilizador com o seu servidor:** mantinha «sem nuvem» e a responsabilidade legal no utilizador, mas o dono escolheu ser ele a alojar.
- **Convite do operador em vez de registo aberto:** muito menor superfície, mas o dono escolheu registo aberto. Fica registado que **um convite seria bastante mais seguro como primeira fase**; pode abrir-se o registo mais tarde sem refazer o modelo.
- **Cofres partilhados (família, equipa):** exige criptografia nova; fora de âmbito.
- **Alojamento profissional (Linux num VPS/contentor na UE, ou Windows Server numa VM):** é a recomendação do assistente; o dono preferiu manter o G4 em casa atrás de um túnel (decisão 6). Continua a ser a alternativa a que se volta se a revisão exigir.

## Emenda — contas comerciais e gates de abertura — 2026-10-22

- A separação Account, Vault e VaultMembership mantém-se. Uma account pode existir sem vault ou pertencer explicitamente a um ou mais vaults; a criação de account, a sessão e o conhecimento de IDs não criam membership nem concedem direitos Cloud.
- O proprietário confirmou que o registo público permanece fechado até haver verificação de contacto aprovada. Email verificado é a direção futura para confirmar contacto e recuperar apenas a account. A escolha do fornecedor/canal, política de privacidade, limites e operação é gate anterior à integração e à abertura; TOTP/MFA permanece e email nunca recupera password mestra, chaves ou conteúdo.
- A primeira entrega é fundação backend e testes sintéticos, sem UI nova, registo comercial público, cobrança ou acesso Cloud automático. A autenticação da account não substitui a autorização server-side por membership de cada VaultId. O bootstrap inicial Owner permanece apenas como fluxo fechado de provisionamento e não é reutilizado como registo de clientes.
- Cancelar renovação mantém direitos até ao fim do período pago. Depois, foi confirmada uma janela provisória de 30 dias de leitura/exportação apenas pela Web; sync, escrita e extensão ficam bloqueados no termo. Dados não são apagados automaticamente e ficam até pedido explícito de eliminação como regra provisória. A política final de retenção, cópias de segurança e eliminação é obrigatória antes da faturação.
- A validação da ADR-0040 continua a exigir isolamento entre contas em rotas de registos, documentos, sync, snapshots, réplica, Desktop e extensão; limites por origem/account; revisão de segurança e gates legais/operacionais. Esta emenda não declara qualquer destes comportamentos implementado ou validado.
