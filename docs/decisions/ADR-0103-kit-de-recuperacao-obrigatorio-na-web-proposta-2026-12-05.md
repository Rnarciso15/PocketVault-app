# ADR-0103 — Kit de recuperação obrigatório na Web (PROPOSTA)

- **Estado:** **Proposto — não aceite.** Nenhum código de produção, rota, formato ou migração foi alterado. A prova de conceito vive isolada em [`experiments/PocketVault.WebRecoveryKitPoc`](../../experiments/PocketVault.WebRecoveryKitPoc/README.md). A aceitação é decisão do proprietário.
- **Data:** 2026-12-05. **Âmbito:** Web alojada (cofre no browser, servidor só com texto cifrado).
- **Numeração:** os números 0101 e 0102 estão tomados no ramo `ramo-interno` (distribuição só pela Store; cofre fora do armazenamento virtualizado). O ramo `ramo-interno` contém ainda um esboço «ADR-0101 — kit Web (proposta)» que **colide** com o do MSIX; este documento (0103, livre em todos os ramos locais à data) **substitui e expande esse esboço**. Sugere-se que, ao integrar, o esboço seja removido ou renomeado para apontar para aqui; nenhuma ADR alheia foi renumerada.
- **Relacionada:** [ADR-0057](ADR-0057-offline-vault-recovery-kit.md) (kit Desktop; §5 deixou a Web/sync para um contrato próprio — é este), [ADR-0064](ADR-0064-account-recovery-and-vault-crypto-isolation.md) (isolamento conta/cofre), [ADR-0100](ADR-0100-partilha-segura-entre-contas-2026-12-03.md) (HKDF/P-256 já usados), `docs/vault-format.md` §«Criação do primeiro cabeçalho Web».

## 1. Contexto e problema

O Desktop passou a exigir um kit de recuperação do cofre em cofres novos. Na Web, quem esquece a password principal **perde os dados**: os «códigos de recuperação» do login são do MFA da conta e, por desenho (ADR-0064), não recuperam o cofre. A criação Web exige hoje apenas uma declaração de perda. O proprietário pretende o kit obrigatório também na Web.

Restrição estrutural: o cabeçalho Web (`vault_headers`) é **de escrita única** e a VEK existe no servidor apenas embrulhada pela chave derivada da password. Qualquer recuperação tem de produzir um novo embrulho da mesma VEK sem que o servidor jamais possa abrir nada.

## 2. Decisão proposta (resumo)

1. **Não alterar o cabeçalho existente nem o formato do cofre.** O kit usa o descriptor **PVKR v1** (ADR-0057) tal como está, guardado numa tabela nova e aditiva (`vault_recovery_kits`).
2. A recuperação não reescreve o cabeçalho: **acrescenta uma geração** numa tabela nova de só-acrescentar (`vault_header_generations`). O cabeçalho ativo é «a geração mais alta, ou a linha legada se não houver». A linha legada nunca muda.
3. Toda a criptografia (gerar kit, embrulhar, desembrulhar, derivar, reembrulhar) ocorre **no browser**. O servidor valida estrutura pública, membership e uma **prova de posse do kit** (assinatura de desafio, ver Emenda 2026-12-05), nunca decifra.
4. Kit **obrigatório** em cofres novos (passo que cobre o ecrã, sem saltar, só «Bloquear e fazer depois»); cofres existentes passam a ter o mesmo passo no próximo desbloqueio. Declaração honesta: o PocketVault verifica a transcrição, não onde o utilizador a guardou.
5. Implantação por **expandir → ligar escritas por interruptor → nunca contrair** depois da primeira recuperação.

## 3. Arquitetura

```
Browser (BrowserCore)                          Servidor (só ciphertext)                 SQL
 password ──Argon2id──► MK ─AES-GCM─► wrap(VEK)  ◄── cabeçalho ativo = max(geração) ── vault_headers (legado, escrita única)
 kit 256 bit ─(PVKR v1 / AES-GCM / PVLT v2)─► descriptor ──► StageKit (Pendente) ──────► vault_recovery_kits
 kit ─HKDF─► token ─SHA-256─► verificador ───► (guardado)                              vault_recovery_kits.auth_verifier
 recuperar: kit → VEK; nova password → novo wrap; token ──► RecoverHeader (CAS) ───────► vault_header_generations (+1)
```

Rotas novas propostas (nenhuma implementada): `GET …/kits` (metadados + descriptor Pendente/Ativo), `POST …/kits/stage`, `POST …/kits/{g}/activate`, `POST …/kits/withdraw-pending`, `POST …/header/recover`. Todas exigem sessão de conta **membro do cofre**, antiforgery, `Cache-Control: no-store` e limites de taxa; a última exige também a prova de posse. Sem rota administrativa, sem caminho de operador.

Estados do kit: **Pendente** (enviado, ainda não confirmado; não autoriza nada) → **Ativo** (confirmado no cliente) → **Substituído** (após rotação/recuperação) ou **Retirado** (migração abandonada). Linhas nunca apagadas.

## 4. Alterações ao formato do cofre

| Camada | Muda? |
|---|---|
| PVHC (contexto do cabeçalho), schema do cabeçalho (fica **1**), PVLT v2, envelopes de entradas/notas/documentos | **Não** |
| PVKR v1 (191 B + AAD 61 B, propósito 13) | **Não** — reutilizado byte a byte |
| VEK | **Não** — a mesma antes e depois (dados não são reescritos) |
| Base de dados do servidor | **Sim, só aditivo**: 2 tabelas novas + 3 gatilhos de proteção + extensão da matriz de grants. Nenhuma coluna/linha existente é tocada |
| Contrato de leitura do cabeçalho | **Sim**: o servidor passa a servir o cabeçalho ativo (geração máxima). Mesmo formato; ver §7 para sync/Desktop |

Como o schema do cabeçalho **não** sobe (ao contrário do Desktop, que passa a 4), leitores existentes continuam a aceitar o cabeçalho servido. Se for aceite, acrescentar a `docs/vault-format.md` uma secção «Kit de recuperação Web (ADR-0103)» (não feito: ADR só proposto).

## 5. Gestão de chaves

- **Chave do kit:** 256 bits de CSPRNG (`crypto.getRandomValues`), apresentada em `PVKR1-XXXX-…` (base32, 52 símbolos). Nunca persistida em lado nenhum (nem `localStorage`/IndexedDB/clipboard/URL).
- **Embrulho:** `AES-256-GCM(VEK)` com a chave do kit, envelope PVLT v2, propósito 13, AAD PVKR (vaultId, vaultKeyId, recoveryId, geração do kit). Não depende do cabeçalho da password: **a recuperação não invalida o kit nem o contrário**.
- **Prova de posse (a parte nova — requer revisão criptográfica):** `token = HKDF-SHA256(ikm = chave do kit, info = "PocketVault/web-kit/auth-token/v1" ‖ vaultId ‖ recoveryId)`; o servidor guarda `verificador = SHA-256("…/auth-verifier/v1" ‖ token)`. Na recuperação o cliente revela o token (TLS); o servidor compara em tempo constante. Propriedades: (i) a base sozinha não autoriza nada (o verificador não é um token válido — testado); (ii) o token não permite obter a chave do kit (HKDF unidirecional, rótulos distintos) nem decifrar a VEK; (iii) o token fica **queimado** — o kit usado passa a Substituído e a recuperação roda o kit; (iv) sem prova, uma sessão de conta não pode substituir o kit ativo nem o cabeçalho. **Nuance face ao ADR-0064 §6** («o kit não é enviado ao servidor»): o kit não é enviado, mas um valor derivado dele é revelado uma vez na recuperação. Ver alternativa B1.
- **Recuperar:** kit → VEK; novo sal; Argon2id(nova password) → novo embrulho com AAD PVHC da nova geração; **verificação local** (a nova password tem de abrir a mesma VEK) **antes** de enviar; novo kit gerado e enviado como Pendente na mesma transação.
- **Revogação:** trocar password/kit **não** revoga cópias antigas nem uma VEK já exposta (mesma limitação do ADR-0057); suspeita de compromisso exige rotação integral da VEK, trabalho próprio.
- **KDF:** inalterado (Argon2id 256 MiB/3/4 na Web; a PoC usa o mínimo permitido 64 MiB/1/1 só por velocidade de teste).

## 6. Proteção do kit

Apresentado uma vez; reescrita integral obrigatória (comparação em tempo constante + teste de unwrap local); declaração «guardei o código» (declaração ≠ prova, dito na interface); ficheiro `.txt` opcional por descarga explícita com aviso de segredo em claro (a Web não pode impedir cópias nem recusar a pasta de Transferências); sem clipboard automático, sem impressão, sem PDF. Medidas Web específicas: `autocomplete="off"`, campo fora de formulários que gestores de passwords capturem, `no-store`, CSP restritiva inalterada, nenhuma telemetria sobre o ecrã do kit, zerar buffers **por melhor esforço** (JavaScript não garante limpeza de memória nem de strings). **Limites assumidos:** XSS ou extensão maliciosa já comprometem a VEK em memória; captura de ecrã/foto expõe o código; não há prova de onde o utilizador o guarda.

## 7. Isolamento entre conta e cofre

- Sessão de conta + e-mail + MFA + reposição da conta **continuam a não recuperar o cofre** (ADR-0064 §1–2). A única operação que substitui o cabeçalho exige **sessão membro E prova de posse do kit E CAS da geração**; nenhuma das três basta sozinha (testado: base completa + sessão válida + tentativas de adivinhar não recuperam; outra conta recebe `Forbidden`; que a reposição da conta não toca em `vault_*` já é coberto pelas regressões existentes do ADR-0064, não pela PoC).
- Sem escrow, sem chave administrativa, sem recuperação por suporte. O administrador (ADR-0049) não ganha rota nova.
- O utilizador SQL de runtime ganha só `INSERT` nas gerações, `INSERT`+`UPDATE(state)` nos kits e **nenhum** `DELETE` (a matriz de grants e o teste de contrato têm de ser estendidos); os gatilhos do PoC mostram a intenção e dão defesa em profundidade.
- Cofre ↔ conta: kit pertence ao `vault_id`; um descriptor de outro cofre é recusado (`vaultId`/`vaultKeyId`/`recoveryId`/geração conferidos sem decifrar).

## 8. Compatibilidade retroativa

- Cofres existentes: **nada muda** até aderirem. Sem kit → comportamento atual exato (password é o único acesso). Testado: antes/durante/depois da migração aditiva, cabeçalho legado e registos idênticos (hash), desbloqueio e leitura intactos.
- Clientes já em circulação (JS em cache, extensão, **Desktop com sync**): recebem o cabeçalho ativo no mesmo formato; mas qualquer cliente que **compare ou faça cache** do cabeçalho (`ImportAsync`/`Same`, contrato de réplica) pode ver uma geração nova como conflito. **A analisar antes de aceitar** (precondição d). A Web só passa a escrever gerações depois de os clientes suportarem ler gerações.
- O Desktop mantém a recusa de sync em cofres schema 4 (ADR-0057 §5). Este ADR **não** define o kit de um cofre Desktop sincronizado; é pergunta aberta (P3).

## 9. Estratégia de migração

1. **Expandir:** aplicar o DDL aditivo (idempotente na prática; reversível enquanto não houver gerações). Nenhum comportamento muda.
2. Implantar o servidor com leitura do cabeçalho ativo (sem escritas novas) e clientes que leem gerações.
3. Ligar escritas do kit por interruptor (`KitWritesEnabled`). Cofres novos: passo obrigatório. Cofres existentes: passo no próximo desbloqueio (com a password), com a mesma única saída «bloquear e fazer depois» e marca local sem segredos.
4. **Nunca contrair** (apagar tabelas) depois da primeira geração: voltaria a password antiga ativa. Rollback seguro = desligar escritas; a leitura de gerações fica.
5. Cada passo do cliente é idempotente e retomável (§11). Sem migração de produção, sem importação de dados, sem reescrita de registos.

## 10. Recuperação dos cofres existentes (honestidade)

- **Cofre existente sem kit e password já esquecida: irrecuperável.** Não há criptografia que o permita sem escrow, e escrow é proibido (ADR-0064 §7). O kit só protege quem o criar **antes** de esquecer a password.
- Cofre existente com password conhecida: desbloqueia normalmente, cria o kit, e a partir daí é recuperável.
- Cofre com kit e password esquecida: recuperação no ecrã de desbloqueio (código + nova password), com novo kit imediato. Cópias de segurança anteriores ao kit continuam a abrir só com a password antiga.

## 11. Riscos de segurança

| Risco | Mitigação / estado |
|---|---|
| Token de prova revelado ao servidor na recuperação | Derivado e independente da chave de embrulho; queimado após uso; kit rodado. **Precisa de revisão criptográfica** (alternativa B1 evita-o) |
| Servidor malicioso entrega cabeçalho de geração antiga/alheia (rollback/substituição) | O cliente só abre se o AEAD autenticar; pode degradar para a geração antiga (password antiga ainda válida). Sem estado externo de confiança não se previne; documentar |
| Sessão de conta roubada torna-se destruição (substituir kit/cabeçalho por lixo) | Substituir kit ativo e cabeçalho exigem prova do kit; Pendentes nunca autorizam; histórico de linhas nunca apagado |
| Exposição do código (foto, ficheiro, extensão, XSS) | Avisos, reescrita, sem clipboard/URL/storage, CSP; limites do JavaScript assumidos |
| Utilizador declara sem guardar | Declaração ≠ prova; texto honesto |
| Enumeração/abuso das rotas de kit | Limites de taxa, `no-store`, respostas sem distinguir causas, antiforgery |
| Bug de implementação JS ≠ C# no PVKR | Vetores de interoperabilidade comuns obrigatórios (precondição b) |
| Cache/telemetria/logs a capturar corpos | Teste de fuga contra os endpoints reais e logs reais (precondição g) |

## 12. Riscos de perda de dados e rollback

- **Perda por kit mal guardado/perdido:** inerente; o kit é opcional como único meio apenas quando o utilizador mantém a password. Sem kit nem password, perda definitiva.
- **Perda por bug na recuperação:** mitigada por verificação local antes do envio, transação única (cabeçalho + kit), CAS, linhas nunca apagadas (a geração anterior continua disponível), e a VEK não muda (registos não são reescritos).
- **Interrupção:** cada ponto (antes de enviar; falha a meio de cada transação; Pendente abandonado; recuperação concluída sem confirmar o novo kit) deixa o cofre abrível com a password do estado anterior ou nova; o passo obrigatório regressa e recria o kit (testado).
- **Rollback:** antes de qualquer geração → apagar as 2 tabelas aditivas devolve exatamente o estado legado (testado, hash do cabeçalho idêntico). Depois → **desligar escritas** (leitura de gerações mantida); apagar tabelas é recusado. Reverter uma geração má = inserir geração nova que copia o embrulho anterior (nunca UPDATE/DELETE).

## 13. Alternativas consideradas

- **A. Reescrever o cabeçalho no lugar** (UPDATE com CAS): simples, mas destrói a escrita única, perde o embrulho antigo (sem rollback) e torna uma sessão roubada capaz de bricar o cofre. Rejeitada.
- **B. Subir o schema do cabeçalho para 4 como no Desktop:** quebraria leitores atuais da Web/extensão/sync e obrigaria a reembrulhar o cabeçalho de todos os cofres. Rejeitada para a Web.
- **B1. Sem prova de posse** (sessão + CAS apenas): evita revelar qualquer valor derivado do kit (cumpre à letra ADR-0064 §6) mas uma sessão roubada pode bricar o cofre com um cabeçalho inválido; mitigável só por reversão por operador. **Alternativa legítima se o proprietário preferir pureza a robustez.**
- **C. Escrow no servidor / suporte:** proibido (ADR-0064 §7).
- **D. Recuperação social (Shamir) ou por passkey (PRF):** boas extensões futuras; dependem de ADR criptográfico e de suporte de plataforma; não substituem o kit.
- **E. Segunda «password de recuperação» humana:** secreto de baixa entropia; rejeitada.
- **F. Estado atual (só declaração):** mantém-se como fallback se este ADR não for aceite.
- **G. Rotação integral da VEK em cada recuperação:** revogaria exposição passada, mas reescreve todos os registos (risco/peso elevados); fica como trabalho próprio.

## 14. Porque é que a escrita única do cabeçalho é uma restrição

1. **O servidor não pode distinguir um cabeçalho válido de lixo**: só quem tem a VEK produz um embrulho que autentica. Logo, um endpoint que substitua `wrapped_vault_key` com base apenas na sessão dá a qualquer sessão (ou bug) o poder de **destruir** o acesso ao cofre. A escrita única é a proteção que impede isso hoje.
2. **Rollback e forense:** o embrulho original é a única cópia que permite recuperar de um erro; sobrescrevê-lo apaga-a.
3. **Contrato de réplica:** o transporte trata o cabeçalho como imutável (`AlreadyPresent`/`Conflict`); mutá-lo muda a semântica de conflito dos clientes.
4. **ADR-0057:** «não reutilizar inicialização write-once como atualização». 
Por isso a proposta **não relaxa** a regra: o cabeçalho legado fica imutável (gatilho), as alterações entram como gerações novas de só-acrescentar e a autorização é separada da sessão (prova de posse + CAS).

## 15. Prova de conceito e resultados

Projeto: `experiments/PocketVault.WebRecoveryKitPoc` (fora de `PocketVault.slnx`; LocalDB descartável; dados sintéticos; reutiliza o código real de Core/Infrastructure: PVKR v1, PVLT v2, AES-GCM, Argon2id). `dotnet test experiments/PocketVault.WebRecoveryKitPoc -c Release -m:1` → **12/12 aprovados** (~1,8 min). Cobertura:

1. Servidor com a **base completa + sessão válida** não recupera nada; verificador ≠ token; valores públicos não decifram registos; outra conta recusada.
2. Sessão sozinha não substitui kit ativo (precisa da prova); rotação com prova aceite.
3. Recuperação funciona: nova password abre as mesmas entradas, password antiga deixa de abrir, kit antigo queimado, novo kit Pendente→Ativo, linha legada e registos **idênticos** (hash).
4. Recuperar duas vezes seguidas; código errado não altera nada; duas recuperações concorrentes → exatamente uma vence.
5. **Cofres existentes** abrem antes/durante/depois da migração aditiva; sem kit, recuperação recusa sem efeitos.
6. Escrita única do cabeçalho legado e só-acrescentar das gerações impostas pela base.
7. Interrupção em 6 pontos + retoma; migração reversível até à primeira recuperação; depois só o interruptor.
8. **Sem fuga:** em pedidos, respostas, registo do servidor e na base, não aparecem a VEK, a chave/código do kit (várias codificações) nem as passwords; o token só viaja no pedido de recuperação e nunca é guardado. (Os testes foram verificados por mutação: registar o token ou omitir a prova faz-os falhar.)

**Limites da PoC (não provados):** não é código de produção nem JavaScript (a interoperabilidade C#↔JS do PVKR e do token não foi testada); sem HTTP, antiforgery, CSP, UI, sync/Desktop, nem SQL Server real de produção; esquema espelho mínimo do real; Argon2id nos mínimos; segurança do HKDF-token não revista por terceiros; os testes de fuga cobrem o código da PoC, não os endpoints futuros.

## 16. Precondições para aceitar e implementar

(a) Decisão do proprietário sobre prova de posse vs B1 e a nuance do ADR-0064 §6. (b) Vetores C#↔JS comuns para PVKR e token. (c) Revisão criptográfica independente do token. (d) Análise do contrato de réplica/sync e do Desktop sincronizado face a gerações. (e) Estender `SqlServerRuntimeGrantMatrix`/contrato de esquema. (f) UX/acessibilidade e textos PT-PT/EN equivalentes ao Desktop. (g) Testes de fuga contra endpoints e logs reais; (h) migração só com backup/restauro validado e autorização explícita; (i) atualizar `docs/vault-format.md`, ADR-0057 §5 e ADR-0064 (nota). Sem estas, a Web mantém a declaração obrigatória atual.

## 17. Perguntas em aberto para o proprietário

**Orientação do proprietário, 2026-12-05:** P1 respondida — seguir a **prova de posse** (não a B1). O ADR continua **Proposto**: a aceitação depende das precondições do §16 (em especial revisão criptográfica do token e vetores C#↔JS).

P1 (respondida). ~~Prova de posse (recomendada) ou B1?~~ P2. O passo é mesmo bloqueante para cofres **existentes** no próximo desbloqueio, ou só aviso persistente numa primeira fase? P3. Kit para cofres Desktop sincronizados: ADR próprio? P4. Rotação integral da VEK na recuperação: agora ou fase posterior?


## Emenda de revisão — 2026-12-05 (prevalece sobre §3, §5 e §11 onde divergir)

**Prova de posse por desafio-resposta, não por token estático.** O token HKDF e o `auth_verifier` descritos acima foram **substituídos**. Do kit deriva-se (HKDF-SHA256, rótulos `PocketVault/web-kit/proof-seed/v1` e `proof-scalar/v1`, rejeição de escalares fora de `0 < d < n`) um par ECDSA P-256; o servidor guarda **só a chave pública** (65 B) e verifica uma assinatura de uso único sobre (ação, desafio, cofre, geração do cabeçalho, kit ativo, hash do cabeçalho novo, hash do kit novo). Nada reutilizável viaja; a nuance face ao ADR-0064 §6 desaparece: nem o kit nem um valor derivado equivalente a segredo são enviados.

**Endurecimento após segunda análise por IA (não é auditoria independente):**
- Passo-acima (MFA recente) obrigatório para ativar o **primeiro** kit; cookie de sessão roubado não o tem.
- Prova de posse da chave nova na ativação; o cliente compara a chave pública guardada com a derivada do código reintroduzido.
- Janela de maturação do kit (recomendado 86 400 s) antes de poder recuperar; rotação com prova do kit anterior herda a maturidade; `RevokeImmatureKit` pelo titular.
- Marca de geração máxima persistida no cliente (anti-regressão do cabeçalho); limite de 8 desafios ativos por (conta, cofre); *deadlock* 1205 mapeado para `Conflict`.

**Resultados (PoC local, LocalDB descartável):** 36 testes C# e 6 JS a passar, incluindo vetores comuns C#↔JS, cenários de sync (Desktop online/offline, regressão de geração, clientes antigos, edições concorrentes, sessão comprometida), ataques (cookie roubado, atacante com passo-acima, repetição, reutilização, concorrência) e Argon2id de produção (256 MiB/3/4). Relatório: `docs/web-recovery-kit-review-2026-12-05.md`.

**Riscos residuais:** R1 — a password antiga continua válida na linha legada imutável até rotação da VEK (P4); servidores podem regredir o cabeçalho para clientes sem marca persistida; mesma chave usada em AES e como IKM do HKDF (PVKR v1 congelado); derivação da chave pública no browser só verificada em Chromium (Firefox/Safari por verificar; alternativa `@noble/curves` exigiria dependência justificada); a PoC não cobre endpoints, UI, CSP, CSRF, limite de taxa nem o `PocketVault.Sync` real.

**Requisito pendente e bloqueante:** revisão criptográfica **profissional independente** (pedido preparado em `docs/web-recovery-kit-independent-review-request-2026-12-05.md`). A análise feita é por IA e não a substitui; a arquitetura **não** está validada definitivamente. O ADR mantém-se **Proposto**.
