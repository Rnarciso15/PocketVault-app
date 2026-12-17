# ADR-0105 — Conta simplificada: MFA opcional, verificação de e-mail primeiro e recuperação por ligação (PROPOSTA)

- **Estado:** **Aceite — decisões D-13, D-01, D-11, D-04 e D-18 do proprietário, 2026-12-08.** As restantes (D-02, D-03, D-05 a D-09, D-12, D-14 a D-17) foram **confirmadas pelo proprietário no chat em 2026-12-08, com as recomendações do plano (secção 4)**. **Condição:** as Fases 2, 3 e 4 só se implementam depois de concluída uma revisão de segurança independente (secção 14); a Fase 1 (kit Desktop) pode avançar já. Nenhum código de produção, configuração, rota, formato ou migração foi alterado.
- **Data:** 2026-12-08. **Âmbito:** registo e recuperação da conta Web (e Desktop quando liga à conta); ecrã do kit de recuperação do Desktop.
- **Numeração:** 0105 é o primeiro número livre em todos os ramos locais à data (0100–0104 existem; 0103 e 0104 são propostas).
- **Entradas:** decisões do proprietário de 2026-12-08 (resumidas na secção 2) e [levantamento do código](../conta-simplificada-levantamento-2026-12-08.md).
- **Relacionada / emenda:** [ADR-0053](ADR-0053-autenticacao-da-conta-web-e-passkeys.md) (TOTP obrigatório — **emenda**, secção 11), [ADR-0064](ADR-0064-account-recovery-and-vault-crypto-isolation.md) (isolamento conta/cofre — **mantido integralmente**), [ADR-0057](ADR-0057-offline-vault-recovery-kit.md) (kit Desktop — formato **inalterado**), [ADR-0065](ADR-0065-entrada-com-passkey-sso-e-google-e-registo-publico.md) (registo público/entrada), [ADR-0103](ADR-0103-kit-de-recuperacao-obrigatorio-na-web-proposta-2026-12-05.md) (kit Web proposto — articulação na secção 10), ADR-0049 (administração — **fora de âmbito, MFA mantém-se obrigatório**).
- **Plano:** [fases de implementação](../conta-simplificada-plano-por-fases-2026-12-08.md), com a lista de decisões pendentes do proprietário.

## 1. Contexto

Criar conta exige hoje três passos antes de usar o produto (dados → Authenticator → password principal), mais um e-mail de verificação que só é enviado depois. Recuperar a conta por e-mail já existe, mas quem perdeu o Authenticator e os códigos não tem caminho automático. No Desktop o kit tem dois passos e uma reescrita integral do código. O proprietário quer simplificar sem enfraquecer a promessa central: **ninguém, nem o servidor, abre o cofre sem a password principal ou o kit**.

O que torna isto seguro de decidir: a fronteira conta/cofre do ADR-0064 já existe e está testada. A conta autoriza o **transporte de texto cifrado**; o cofre abre-se com a password principal ou o kit, no cliente. Este ADR mexe só do lado da conta.

## 2. Decisões do proprietário (entrada)

1. Registo Web com e-mail + password; Authenticator **opcional** (recomendado, ativável depois).
2. Ligação de verificação do e-mail enviada ao registar; **obrigatória antes de usar a Cloud**.
3. Kit de recuperação no Desktop num só ecrã: gerar, guardar ficheiro/imprimir, confirmar com verificação curta; «sem prova de posse removida» (ver D-01 no plano: a leitura adotada aqui é que a confirmação continua a ser uma prova real de que o utilizador tem o código, só mais curta).
4. Recuperar a **conta**: a ligação por e-mail repõe o acesso à conta; o **cofre** continua a exigir o kit ou a password principal.

## 3. Decisão proposta (resumo)

1. **Registo «e-mail primeiro, conta só depois da ligação»:** o pedido guarda um registo pendente (e-mail, hash da password, nome, token só em hash) e responde sempre igual; **a conta é criada quando a ligação é aberta** (secção 5). Sem TOTP no registo.
2. **MFA opcional por conta**, recomendado com lembretes. Passa a haver dois estados explícitos: *sem 2.º fator* e *com 2.º fator* (TOTP e/ou passkey). **Quem tem 2.º fator ativo nunca o perde só por e-mail** (secção 7).
3. **Cloud/sync/extensão continuam a exigir prova duradoura do e-mail** (já é assim); sem prova, a conta funciona só para o que não toca na Cloud.
4. **Recuperação da conta por ligação:** o mecanismo atual de reposição da password é mantido e endurecido (secção 6); passa a existir um caminho de **recuperação do 2.º fator com espera** (secção 7). Nenhuma destas ligações toca no cofre.
5. **Kit Desktop num só ecrã** (secção 9), mesmo formato PVKR1, mesma criptografia, mesma obrigatoriedade.
6. **Nada de criptografia, formato de cofre ou migração destrutiva.** Migrações SQL só aditivas, atrás de interruptores, nunca executadas em produção sem os gates existentes.

## 4. Modelo de ameaças

### 4.1 Ativos e fronteiras

| Ativo | Quem o protege hoje | Depois deste ADR |
|---|---|---|
| Conteúdo do cofre (plaintext) | password principal ou kit, **só no cliente** | **igual** |
| Texto cifrado na Cloud (cabeçalho com KDF, envelopes) | sessão de conta **com TOTP** | sessão de conta, com ou sem 2.º fator |
| Estado da conta (sessões, plano, faturação, e-mail) | password + TOTP | password (+ 2.º fator se ativo) |
| Caixa de e-mail do utilizador | o utilizador/fornecedor | **passa a ser a chave-mestra da conta sem 2.º fator** |

Atacantes considerados: (A) quem adivinha/reutiliza passwords (credential stuffing); (B) quem controla a caixa de e-mail (phishing, SIM/e-mail comprometido, antigo dono do endereço); (C) quem tenta enumerar contas; (D) abuso de e-mail/recursos (spam, DoS da fila e do teto de contas); (E) malware local no Desktop; (F) atacante com acesso ao servidor/base de dados (conta como superfície — o servidor nunca tem a chave do cofre, mas vê a password da conta, ver ADR-0064 §5).

### 4.2 O ponto central: o que o MFA realmente protegia

O texto cifrado do cofre vive na Cloud. Quem obtém sessão de conta **descarrega o cabeçalho e os envelopes** e pode atacar a password principal **offline** (Argon2id 256 MiB/3/4 na Web — caro, mas finito; fraca ⇒ quebrável). Hoje o TOTP obrigatório faz com que roubar a password da conta não baste. Tornar o MFA opcional significa aceitar que **para contas sem 2.º fator, credencial da conta = acesso ao texto cifrado**. Isto é aceitável apenas se:

- a password principal for forte (o produto já impõe mínimo de 12; ver D-12 sobre lista de passwords comuns); 
- o histórico de sessões/e-mails permitir ao dono reagir;
- a interface **disser a verdade** (secção 4.5): sem Authenticator, quem sabe a tua password de conta pode transferir uma cópia cifrada do teu cofre.
- (Agravante do fluxo simples, ADR-0053/0055: a password da conta e a principal podem ser a mesma, e o servidor vê a da conta por HTTPS. Com MFA opcional a reutilização deixa de ser contida pelo TOTP. A cópia deve desaconselhar a reutilização; a recomendação forte de Authenticator abaixo existe por isto.)

### 4.3 Matriz de ameaças e mitigações

| # | Ameaça | Impacto sem mitigação | Mitigação decidida/proposta |
|---|---|---|---|
| T1 | Credential stuffing contra contas sem 2.º fator | Sessão de conta, transferência do texto cifrado, ataque offline à password principal | Atraso crescente por e-mail (`PasswordFailureDelay`, já existe) + limite por origem (`auth`); bloqueio suave por conta; **aviso por e-mail de login a partir de novo dispositivo/origem** em contas sem MFA (D-09); lembrete de MFA; cópia honesta |
| T2 | **Oráculo de login**: hoje a password errada e a certa-com-TOTP dão ambas «desafio»; sem MFA, a certa dá sessão direta | Distinguir password certa de errada sem 2.º fator | É inerente a qualquer login só com password. Manter: desafio isca para e-mail inexistente/password errada, hash fictício, atraso por e-mail; resposta idêntica para «conta inexistente» e «password errada»; o novo ramo «certa e sem MFA ⇒ sessão» só distingue-se para quem **já** tem a password certa. Sem diferença de forma/tempo mensurável entre inexistente e errada (teste de distribuição, como em `AccountPasswordResetTimingTests`) |
| T3 | Enumeração de contas no **registo** | Saber quem tem conta | `POST /register/request` devolve sempre o mesmo `202` e a mesma página «verifica o e-mail»; o hash da password e o enfileiramento custam o mesmo com e-mail novo ou existente; o envio faz-se pelo worker (como a reposição). Se já existe conta, envia-se aviso («já tens conta; entrar/recuperar») em vez da ligação |
| T4 | Enumeração por **reposição / reenvio / recuperação de 2.º fator** | idem | Mesmo `202` neutro, mesma fila, mesma elegibilidade silenciosa; o limite por endereço descarta em silêncio (já assim); mensagens e cabeçalhos iguais para existente/inexistente/sem prova/limitado |
| T5 | Pré-sequestro no registo (atacante regista o e-mail da vítima com password do atacante) | Conta controlada pelo atacante no e-mail da vítima | A conta **só nasce quando alguém abre a ligação do e-mail**; a ligação não cria sessão. Residual: a vítima abre uma ligação que não pediu → conta com password do atacante (vazia). Mitigações: cópia «se não pediste isto, ignora»; opção D-02 (a ligação pede a password para concluir — só quem a conhece conclui); a reposição por e-mail devolve a conta à vítima; **o MFA que o atacante tenha ativado não cai com a reposição** → por isso o caminho da secção 7 existe |
| T6 | E-mail do utilizador comprometido (atacante B) | Em conta sem 2.º fator: reposição de password ⇒ tomada da conta ⇒ texto cifrado. Em conta com 2.º fator: reposição não basta, e o atacante tenta **remover** o 2.º fator | (a) o e-mail **nunca** abre o cofre (ADR-0064, inalterado); (b) reposição: token de uso único, hash, curto, **todas as sessões/dispositivos/extensões revogados**, aviso ao e-mail, sem sessão criada pelo reset; (c) conta com 2.º fator: a reposição **não** o remove; recuperar o 2.º fator por e-mail exige **espera** (24 h, D-04), aviso ao e-mail atual **e ao anterior** e é **cancelável** a partir de qualquer sessão válida/à ligação de cancelamento; durante a espera o 2.º fator continua a ser exigido; (d) opcional D-05: depois de reposição em conta sem 2.º fator com cofre Cloud, **24 h de espera** antes de servir o texto cifrado ao novo acesso, com aviso |
| T7 | Alteração de e-mail por sessão roubada | Troca do endereço de recuperação | Já exige password atual + (TOTP ou código). Para contas sem 2.º fator: password atual + ligação ao **novo** endereço + **aviso ao antigo com ligação de cancelamento** e espera de 24 h antes de aplicar (D-06). A alteração revoga acessos (já) |
| T8 | Tokens (verificação/reposição/recuperação de 2.º fator) | Reutilização, adivinhação, fuga pela base, fuga por histórico/Referer | 32 bytes de CSPRNG, **só SHA-256 guardado**, comparação por hash na SQL, **uso único** (consumo atómico `Serializable`), expiração (reposição ≤30 min; verificação de registo 24 h D-07; recuperação de 2.º fator 30 min para abrir **mais** a espera, não para a saltar), um token novo invalida os anteriores do mesmo tipo, vai no **fragmento** (nunca no servidor/logs/Referer), é removido do histórico pelo browser, `no-store`, `Referrer-Policy` inalterada; pedidos GET sem efeitos (a página faz POST) para scanners de e-mail não consumirem a ligação |
| T9 | Abuso da fila de e-mail e do teto de contas (DoS, bombardeio de terceiros) | Esgotar quota/vaga, enviar spam a terceiros | Limites por endereço (1 h) e por origem; teto de **registos pendentes** (substitui o teto de contas por verificar), expiração e limpeza; `EmailOutboxQuota` mantém-se; avisos best-effort não bloqueiam revogações; reenvio com arrefecimento |
| T10 | Scanners/antivírus de e-mail abrem a ligação | Consumo do token ou verificação sem humano | O GET só mostra uma página; **a ação é um POST** com antiforgery, disparado por botão ou script sem efeitos laterais antes do clique (a decidir em D-03; hoje o fragmento é processado por script) |
| T11 | Sessões antigas após reposição | Atacante mantém sessão | Já revogadas por `AccountAccessRevocation` (sessões, dispositivos, Desktop, extensão, grants). Manter e testar para o novo caminho de 2.º fator |
| T12 | Mensagens diferentes revelam estado | Enumeração | Texto e códigos HTTP iguais; limites silenciosos; erros genéricos («ligação inválida, expirada ou já usada») |
| T13 | Phishing que imita o e-mail do PocketVault | Roubo de password/token | Ligações só para a origem canónica (`ValidateOrigin`, host `pocketvault.pt`); nunca pedimos a password principal nem o kit por e-mail/web de conta; cópia do e-mail com aviso; SPF/DKIM/DMARC como pré-condição de ligar o envio (gate, não código) |
| T14 | Perda total (sem MFA, sem e-mail, sem kit) | Perda de dados | Inalterado e dito claramente (ADR-0064 §8): conta e cofre são recuperáveis separadamente; só kit/password principal recuperam o cofre |
| T15 | Malware local no Desktop durante o kit | Roubo do código | Fora do âmbito da conta; o ecrã único não envia o código a lado nenhum, não usa o clipboard por omissão, limpa estado ao bloquear (comportamento atual preservado) |
| T16 | Impressão do kit | O código fica na fila de impressão/em impressora de rede/cloud | A impressão é **opt-in explícita** com aviso; sem pré-visualização persistida; sem PDF; recomendação de impressora local; ver D-08 |

### 4.4 O que «MFA opcional» significa em cada superfície

| Superfície | Com 2.º fator | Sem 2.º fator |
|---|---|---|
| Login Web | password + TOTP/código/passkey (como hoje) | password ⇒ sessão (+ aviso de novo dispositivo, D-09) |
| Associação Desktop (PKCE, âmbito `account.profile account.device`) | password + 2.º fator | password; âmbito inalterado (nunca cofre/sync/licenças) |
| Extensão (grants) | inalterado | inalterado, mas depende de sessão de conta |
| Alterar e-mail | password + TOTP/código (como hoje) | password + ligação ao novo + aviso ao antigo + espera 24 h (D-06) |
| Gerar códigos de recuperação | exige TOTP (como hoje) | não aplicável |
| Desativar o 2.º fator | password + 2.º fator atual (ou código); **notifica** | não aplicável |
| Faturação/alteração de plano | como hoje | como hoje; D-10: exigir 2.º fator para Família/partilha? |
| Administração (ADR-0049) | **MFA obrigatório — inalterado** | n/a (não existe sem MFA) |

### 4.5 Honestidade da interface

O registo e as definições devem dizer, em linguagem simples: *«Sem Authenticator, quem souber a password da tua conta ou controlar o teu e-mail pode descarregar uma cópia cifrada do teu cofre. Continuará cifrada: só a tua password principal ou o kit a abrem. Um Authenticator torna isto muito mais difícil — recomendamos que o ativas.»* Sem alarmismo, sem prometer mais do que a arquitetura garante. O banner de recomendação pode ser dispensado, não escondido para sempre (reaparece de forma discreta nas definições de segurança).

## 5. Registo (e-mail primeiro)

```
Browser                    Servidor                                       Fila/SMTP
 e-mail, password, nome ──► POST /api/auth/register/request   ── 202 neutro sempre
                             · valida nome, regras de convite/académico/bootstrap (como hoje)
                             · hash da password (custo igual)
                             · registo pendente + token(hash) ou "aviso de conta existente"  ──► worker ──► e-mail
 (utilizador abre a ligação  /account/verify-email#register=…)
 POST /api/auth/register/verify {token} ─► consome token (Serializable), cria conta ATIVA
                             com prova duradoura do e-mail, SEM sessão  ── 204
 login normal (password [+ 2.º fator])  → cria a password principal do cofre (como hoje)
```

- **Sem sessão na ligação** (evita sessão em dispositivo errado/scanner). A página convida a entrar.
- Verificação de e-mail e criação da conta são **o mesmo ato**: não existem contas «por verificar» novas (a pool de contas por verificar e o seu teto passam a ser **registos pendentes**; contas antigas por verificar continuam a ser limpas pelo mecanismo existente).
- Convite beta/académico/bootstrap Owner: as regras de elegibilidade mantêm-se e são aplicadas no pedido **e** revalidadas na criação (corrida de tetos já tratada em `ApplyEmailTokenOnceAsync`).
- E-mail já com conta: nada é criado; envia-se um aviso («já existe conta com este endereço; entra ou recupera a password»). A resposta HTTP e a sua forma são idênticas.
- Reenvio: para endereço com pedido pendente, novo token invalida o anterior; arrefecimento de 1 min; limite por endereço/hora.
- Se o envio de e-mail estiver desligado (`Email__DeliveryEnabled=false`), o pedido **falha de forma visível e neutra** («não conseguimos enviar o e-mail agora»), nunca cria conta sem prova.
- Alternativa registada (não proposta): criar a conta imediatamente com sessão e bloquear só a Cloud. Rejeitada por reabrir o oráculo de enumeração (sessão só para e-mails novos) e por deixar contas por verificar a ocupar endereços (pré-sequestro mais fácil).

## 6. Recuperar a conta (ligação por e-mail)

Mantém o desenho atual (secção 4 do levantamento) com estas mudanças:

1. **Mensagem do fluxo:** «A ligação repõe o acesso à conta. Não recupera o teu cofre.» O cofre abre-se com a password principal ou o kit — texto fixo na página e no e-mail.
2. Elegibilidade mantém **prova duradoura atual** do e-mail (ADR-0064 §3).
3. A reposição **muda a password da conta**, **revoga tudo** (como hoje), **não cria sessão**, avisa o e-mail. Em contas com 2.º fator, **o 2.º fator continua exigido** no login seguinte.
4. Se a password principal do cofre era igual à da conta, a nova password de conta **não** muda a do cofre (ficam diferentes); a cópia diz-o.
5. Em contas sem 2.º fator com cofre Cloud, aviso reforçado e (D-05) período de espera para servir texto cifrado ao novo acesso.

## 7. Recuperar o 2.º fator por e-mail (novo, só contas com 2.º fator)

Problema: o utilizador perdeu o Authenticator **e** os 8 códigos. O proprietário quer que o e-mail comprometido «não possa remover o MFA ativo sem passo extra».

1. Pedido autenticado só pela **password da conta** (desafio já existente) + ligação enviada ao e-mail com prova duradoura. A resposta é neutra como em T4.
2. Ao abrir a ligação, o pedido fica **agendado** (24 h, D-04): aviso imediato ao e-mail atual e ao anterior (se alterado nos últimos 30 dias), com ligação de **cancelar**; qualquer sessão válida, ou um login com 2.º fator, mostra o pedido e deixa cancelar. Enquanto esperam, o 2.º fator continua obrigatório.
3. No fim da espera, e **só se não foi cancelado e a prova do e-mail continua atual**, remove-se o 2.º fator e revogam-se todos os acessos; o próximo login é só com password e a interface propõe reativar o Authenticator (novos códigos).
4. Tudo em estado novo e aditivo (`account_second_factor_resets`, Fase 4 do plano); linhas nunca apagadas (auditoria); concluir/cancelar atómico.
5. Nunca toca no cofre (ADR-0064, regressão SQL igual à da reposição).

Passkeys: contam como 2.º fator para efeitos de «tem 2.º fator». Remover a última passkey/TOTP é uma operação de **desativar o 2.º fator** (password + 2.º fator atual, com aviso).

## 8. Verificação do e-mail antes da Cloud

- A regra de Cloud não muda de código: `CloudAccessAuthorization`/middleware já exigem prova atual. Muda a **jornada**: após a ligação do registo a prova existe; em contas antigas, o banner «verifica o e-mail» usa `POST /email/verification/resend` (já existe).
- Alteração de e-mail passa a **retirar** a prova até nova verificação? Hoje o novo endereço fica provado ao confirmar. Mantém-se.
- Contas antigas com `email_verified` sem prova duradoura continuam a ser tratadas como sem prova (ADR-0064).

## 9. Kit de recuperação do Desktop — um só ecrã

Mesmo formato (PVKR1), mesma criptografia, mesma obrigatoriedade para cofres novos, mesmo «Bloquear e fazer depois». Muda apenas a apresentação e a prova:

```
┌ Kit de recuperação ─────────────────────────────────────────────┐
│ Sem conta nem servidor que te devolva a password. Guarda isto:  │
│                                                                 │
│   PVKR1-XXXX-XXXX-XXXX-…      [Guardar ficheiro…] [Imprimir…]   │
│                                                                 │
│ Para confirmar, escreve os grupos 3, 7 e 11:  [____] [____] [__]│
│ ☐ Guardei o código num local à minha escolha (declaração tua)   │
│                          [Concluir]   [Gerar outro]  [Mais tarde]│
└─────────────────────────────────────────────────────────────────┘
```

- O código é gerado ao abrir o ecrã (a password principal já está na sessão, não se pede outra vez quando o cofre acabou de ser criado/está desbloqueado; mantém-se o pedido da password atual se o kit for **renovado**, para confirmar intenção).
- **Verificação curta que continua a ser prova de posse:** o utilizador transcreve 3 grupos escolhidos aleatoriamente (CSPRNG, posições novas a cada tentativa) do código; comparação em tempo constante; **ao concluir, a ativação continua a exigir o mesmo percurso criptográfico de hoje** (`ConfirmPreparationAsync` com verificação do kit pelo cofre). A verificação completa continua disponível em «Verificar kit» (`VerifyActiveKitAsync`) e é sugerida mais tarde. Detalhe e alternativas: D-01/D-11 do plano.
- **Guardar ficheiro:** como hoje, com leitura de volta.
- **Imprimir (novo, opt-in):** documento simples gerado em memória, só texto, com aviso; usar o diálogo de impressão do Windows; sem PDF, sem pré-visualização guardada; sem clipboard automático. Risco T16 aceite apenas com aviso e decisão D-08.
- Declaração «guardei» mantém-se (declaração ≠ prova; dito na interface).
- O ecrã nunca envia o código à rede; estado sensível limpo ao bloquear/concluir (comportamento atual).

## 10. Articulação com ADR-0103 (kit na Web) e com o kit do Desktop

- O ecrã único é um **padrão de UX**, reutilizável na Web; **não altera** o descritor PVKR v1 nem a prova de posse do servidor do ADR-0103.
- ADR-0103 exige reescrita integral; este ADR propõe verificação por grupos no Desktop. Para não haver dois critérios, a decisão D-01/D-11 deve fixar **um** critério para ambas as plataformas ou registar a diferença como intencional (Desktop: ficheiro relido + grupos; Web: sem ficheiro garantido ⇒ manter integral).
- O ADR-0103 continua **Proposto**; este ADR não o aceita nem o bloqueia. As sessões de conta sem 2.º fator tornam o kit Web **mais** importante (o texto cifrado fica exposto a mais caminhos), mas a decisão de o tornar obrigatório continua a ser do proprietário.

## 11. Emendas (aplicadas como notas de emenda em 2026-12-08, sem alterar código; planos e Família foram eliminados em 2026-12-02, pelo que «Cloud paga/Família» se lê «Cloud», D-10 sem imposição no arranque)

| Documento | Emenda |
|---|---|
| ADR-0053 §3 e §7 | «O TOTP é o MFA obrigatório de inscrição e o segundo fator do login» → «TOTP/passkey são 2.º fator **opcional** (recomendado); contas com 2.º fator mantêm-no obrigatório no login». §7 («sem recuperação autónoma de MFA») → recuperação com espera (secção 7 deste ADR) |
| ADR-0064 | Nenhuma alteração de regra. Acrescentar em «Estado observado»: MFA opcional, reposição não remove 2.º fator, recuperação do 2.º fator com espera, ligação «repõe a conta, não o cofre». §3 «códigos de recuperação de MFA» passa a ser opcional |
| ADR-0065 | Registo público em três passos → pedido + ligação + login; «TOTP primeiro» removido; «conta só Google» sem alteração |
| ADR-0061/0062 | Associação Desktop deixa de pressupor TOTP (continua a pedir 2.º fator **se existir**); assistente continua a apontar para o kit |
| ADR-0057 | Adenda: ecrã único + impressão; formato e requisitos inalterados |
| ADR-0078/0091 | Tetos: «contas por verificar» passa a «registos pendentes» (valores a rever) |
| `docs/vault-format.md` | Nenhuma alteração (formato intacto) |
| `docs/security-invariants.md` | Acrescentar: «e-mail nunca abre o cofre nem remove 2.º fator ativo sem espera; tokens só em hash, uso único» (se aceite) |

## 12. Alternativas consideradas

1. **MFA obrigatório mantido, registo só reordenado** (e-mail primeiro, TOTP depois do e-mail mas ainda no registo). Segurança máxima, menos simplificação; mantém o atrito de 3 passos. Opção de recuo se o proprietário rejeitar D-13.
2. **MFA opcional para Free/Lifetime, obrigatório com Cloud paga/Família.** Equilibra risco e atrito: o texto cifrado fica protegido quando existe sync pago. Aumenta complexidade de produto e de testes (transições de plano); registada como D-10 no plano.
3. **Conta criada logo, com sessão, e Cloud bloqueada até verificar** (rejeitada na secção 5).
4. **Recuperação do 2.º fator só por suporte humano** (sem fluxo): mais segura contra E-mail comprometido, péssima para o utilizador; rejeitada pelo objetivo de simplificação.
5. **Recuperar o 2.º fator imediatamente por e-mail** (sem espera): rejeitada: reduz o 2.º fator a «o e-mail», contradiz a decisão (4) do proprietário e a lista de ameaças T6.
6. **Escrow/«recuperação de cofre» por e-mail**: **proibida** (ADR-0064 §7).

## 13. Consequências

- **Positivas:** menos passos; menos desistências; segredo TOTP deixa de passar pelo registo; recuperação de conta mais completa; o utilizador compreende a diferença entre conta e cofre.
- **Negativas/aceites:** contas sem 2.º fator ficam com o e-mail como ponto único de falha; superfície nova (registos pendentes, recuperação do 2.º fator com espera); mais e-mails transacionais (reposição já existia); a regra «TOTP obrigatório» deixa de ser um invariante mensurável.
- **Neutras:** cofre, criptografia, formato PVKR1, `vault_headers`, sync e Desktop local inalterados.

## 14. Validação exigida antes de aceitar/implementar

1. Revisão de segurança independente do secção 4, 6 e 7 (**especialmente** T2, T5, T6).
2. Teste temporal de distribuição do pedido de registo (existente vs novo) e do login (inexistente vs errada), como em `AccountPasswordResetTimingTests`.
3. Regressão SQL «cofre intacto» para o registo e para a recuperação do 2.º fator (comparar `vault_headers`, envelopes, registos).
4. Lista de testes por fase no plano. Nada de rollout sem SPF/DKIM/DMARC verificados e SMTP validado (gates do proprietário).

## 15. Não faz parte deste ADR

Alterar criptografia, KDF, formato do cofre, OPAQUE, partilha (ADR-0100), faturação, ADR-0049 (administração), login Google/SSO (só emenda de texto), ativação de produção, migrações SQL em produção, envio real de e-mail. Nada foi publicado.
