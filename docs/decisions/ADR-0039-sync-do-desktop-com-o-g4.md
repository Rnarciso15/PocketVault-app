> **Emenda de produto, 2026-10-10:** [ADR-0046](../decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md) prevalece em alojamento e direção: Desktop local cifrado + Web sincronizada; Cloudflare/MonsterASP por escolher; G4/VPN não são requisitos. Preservam-se as invariantes técnicas e gates de segurança. Descrições anteriores de cloud-first ou host obrigatório são históricas.

# ADR-0039 — Sync do Desktop com o G4, por um agente separado

**Estado:** **aceite pelo dono em 2026-10-01** (as cinco decisões abertas foram fechadas por ele, ver «Decisões do dono»). **Nada está implementado:** a F0 (esta decisão e as emendas) está feita; F1 a F6 por fazer. · **Data:** 2026-10-01
**Relacionadas:** ADR-0025, ADR-0027, ADR-0028, ADR-0029, ADR-0030, ADR-0031, ADR-0033, ADR-0035, ADR-0036, ADR-0037 (desktop-instalado-sem-creator), ADR-0038
**Altera:**
- ADR-0038, decisão 3 («Desktop e Web são cofres independentes, sem sincronização») e decisão 2 («o Web é mantido, não expandido»: o Web ganha a credencial de dispositivo e a rota de backups). A decisão 4 fica resolvida: **o cofre real do dono vive no G4**.
- ADR-0035, decisão 1 («a API não ganha nenhuma rota»): ganha **uma** rota estreita, só de escrita, para `.pvbak`.
- ADR-0031, ponto 2 («Identidade de dispositivo: ainda não»): passa a haver identificador de dispositivo.
- ADR-0027: a credencial de dispositivo que ele reservava para «uma ADR posterior» é decidida aqui.
- `project-context.md`/`AGENTS.md`: o cofre continua offline; passa a existir **um** processo instalado com código de rede.

**Nota de 2026-10-01:** revisto em parte pelo [ADR-0040](ADR-0040-multi-utilizador-e-servico-alojado.md) (vários utilizadores, serviço alojado, exposição pública).
**Não altera:** zero-knowledge (o servidor nunca vê a password, a chave nem texto em claro), PVLT, AAD, KDF, nem o propósito de nenhum envelope. Não há criptografia nova.

## Contexto

O dono quer que, ao instalar o Desktop, fique instalado também um serviço que, **sempre que haja ligação ao G4**, sincroniza o cofre com o Web **nos dois sentidos** (entradas, notas e documentos) e passa backups para o G4. Decidido por ele: sync completo desde já; ligação **via Tailscale no PC** (o G4 continua fora da internet aberta); o código de rede num **processo separado**; e a mesma conta em **vários desktops**, que têm de carregar sempre a mesma informação.

Já existe e reutiliza-se (verificado no código em 2026-10-01): o log de alterações do servidor com cursor (`GET /api/vaults/{id}/changes?since=N`), CAS por revisão, tombstones, `Idempotency-Key` de 24 h, as rotas de documentos por blocos; o `PocketVault.Sync` de leitura (`SyncChangeReader`), isolado do cofre; e os mesmos bytes PVLT nos dois lados. **Não existe:** credencial de dispositivo, escrita no cliente, fila de pendentes, tombstones locais (o Desktop apaga fisicamente), identificador de dispositivo, retenção de tombstones, resolução de conflitos, instalador MSI, arranque automático e qualquer rota que receba backups.

## Decisão

1. **O G4 é a casa do cofre.** A fonte da verdade é o armazém do Web (ADR-0036); cada Desktop é um cliente dele, que continua a funcionar offline e sincroniza quando pode.
2. **Dois processos, separados pela fronteira de rede.**
   - **`PocketVault.SyncAgent`** (novo) é o **único** código instalado com `System.Net.Http`. Não tem a chave do cofre, não abre o `vault.db` e só transporta **ciphertext**: puxa as alterações para uma caixa de entrada (`%LOCALAPPDATA%\PocketVault\sync\inbox`), empurra a de saída (`…\sync\outbox`) e guarda o cursor `StoreVersion`. Corre com o cofre bloqueado.
   - **O Desktop (`PocketVault.App`) continua sem código de rede.** Só com o cofre **desbloqueado** lê a caixa de entrada, **valida o AEAD** de cada registo remoto, aplica-o pelos serviços de `Application` (`ThrowIfRevoked`, invariante 16) e escreve a caixa de saída. Sem a chave não se valida nem se funde, por isso aplicar é sempre uma ação da app desbloqueada.
   - `NetworkBoundaryTests` mantém-se; passa a ter um teste a provar que o agente não referencia a criptografia do cofre nem lê o `vault.db`.
3. **Emparelhar um Desktop adota o cofre do G4** (o Web manda). O mesmo cofre, a mesma conta, em vários desktops.
   - O Desktop passa a usar o **cabeçalho do cofre do G4** (mesmo salt, mesmos parâmetros do KDF, mesma chave embrulhada) e **todos** os registos que o G4 tem. Desbloqueia-se com a **password principal do cofre do G4**; os registos só abrem com ela.
   - O cofre local que lá estivesse é **substituído**, mas nunca perdido: antes disso faz-se um `.pvbak` cifrado do cofre local, que fica guardado e verificado. Registos que só existam no local **não** sobem sozinhos: passam por uma importação explícita, depois de emparelhar (decifrar com a password antiga, voltar a cifrar com a chave do G4), com a lista de duplicados do importador que já existe.
   - Nunca se arbitra por relógio do cliente.
4. **Credencial de dispositivo própria** (cumpre o ADR-0027): emparelhada por um código de uso único gerado no Web (já autenticado por TOTP), por conta e por cofre, **revogável**, com validade e rotação, limitada às rotas de sync e de backup. Guardada no Desktop com DPAPI do utilizador. **Nunca** se reutiliza o cookie nem o TOTP do browser. Cada desktop tem a sua, para se poder revogar um sem os outros; o identificador de dispositivo serve para revogar e auditar, nunca para arbitrar escritas.
5. **Conflitos nunca se resolvem em silêncio.** Sem *last-write-wins*. Uma escrita recusada por CAS (409) é um conflito: guardam-se as duas versões, cifradas, até o utilizador escolher («manter as minhas», «usar as do servidor» ou «guardar as duas»), como o Web já faz.
6. **Apagar deixa rasto.** Migração **aditiva e versionada** do `vault.db` (a `schema_version` **não** sobe, porque entra nos AAD) com: tombstones locais, fila de pendentes, identificador de dispositivo e estado de conflitos. Antes dela, backup cifrado prévio; depois, testes de compatibilidade nos dois sentidos e `docs/vault-format.md` atualizado.
7. **O que não sincroniza:** `vault_security` (envelopes de chaves, TOTP local, definições), que não tem equivalente no Web. O cabeçalho do cofre no Web é escrito uma vez e nunca substituído (ADR-0036 decisão 3).
8. **Mudar a password principal fica bloqueada enquanto o sync estiver ligado**, em todos os desktops e no Web, com um aviso claro. Razão: o cabeçalho do G4 é escrito uma vez e uma mudança deixava os desktops com cabeçalhos diferentes. Voltar a permitir exige um ADR próprio (re-embrulho e reemparelhamento de todos os clientes).
9. **Documentos** passam a ser o terceiro tipo do sync (`SyncRecordType` ganha `Document`; hoje o leitor rejeita-o), com o `PvDocFormat` como oráculo de formato. Os envios e descargas de documentos grandes (até 250 MB) **retomam por blocos** depois de uma interrupção e **pausam em ligação com tráfego medido**.
10. **Backups para o G4: uma rota nova, só de escrita, estreita e auditável**, para `.pvbak`.
    - Autenticada pela credencial de dispositivo; tamanho máximo; limite de taxa; só ciphertext, opaco para o servidor; guardada numa pasta **fora do site**, como os documentos; com SHA-256, tamanho, dispositivo e data registados e **listada no manifesto** da rotina de backup do host (ADR-0035); retenção por dispositivo.
    - Sem rota de leitura, listagem ou apagamento pela API: só o operador, no host. O servidor não abre nem interpreta o ficheiro.
    - **Nunca** `.pvbak-full` em segundo plano (precisa do cofre desbloqueado). O backup enviado é um `.pvbak` do cofre local, que não precisa de chave.
11. **O sync nunca liga sozinho.** Vem desligado; liga-se na app (emparelhar) e o arranque do agente é um atalho em `shell:startup` criado pelo **instalador** (o programa não escreve no Registo). Depende do MSI (ADR-0037, Fase 3), que **ainda não existe**.
12. **Pré-requisito duro:** o G4 só aceita escritas do Desktop depois de o **backup gate do ADR-0036** estar cumprido (restauro completo provado num sítio limpo) e `Vault:WritesEnabled` ligada em produção. Hoje **não** está. O sync **não substitui backups**: uma eliminação ou um erro propagam-se (ADR-0031).

## Decisões do dono (2026-10-01)

1. **Backups para o G4:** uma rota nova só de escrita, para `.pvbak`, estreita e auditável → decisão 10.
2. **Mudança de password com sync ligado:** bloquear na v1 → decisão 8.
3. **Quem manda no primeiro emparelhamento:** o Web, porque a mesma conta pode estar em vários desktops e todos devem carregar a mesma informação → decisão 3.
4. **Documentos grandes:** retomar blocos e pausar em ligação medida → decisão 9.
5. **Onde vive o cofre real:** no G4 → decisão 1.

## Vários utilizadores: agora em âmbito, no ADR-0040

Este ADR foi escrito a pensar em **vários desktops da mesma conta**. O dono decidiu a seguir que há **vários utilizadores**, com um serviço alojado por ele, cofres isolados e registo aberto: ver o [ADR-0040](ADR-0040-multi-utilizador-e-servico-alojado.md). Consequências para este ADR:

- a credencial de dispositivo (decisão 4) é **por conta e por dispositivo**, e o modelo de contas (fase M1 do ADR-0040) vem **antes** da F1 daqui;
- «via Tailscale» (decisão do dono sobre a ligação) vale **só para os desktops do dono**; para utilizadores de fora o serviço é público, por isso não pode ser só tailnet: o G4 em casa é publicado por um túnel (ADR-0040, decisão 6);
- «o G4 manda» passa a ser «**o servidor manda**»: o servidor do utilizador, isolado dos outros;
- a rota de `.pvbak` tem **quotas por conta** e o isolamento entre contas é testado nela;
- **nenhum utilizador externo** antes de M1, M2 e M3 do ADR-0040.

## Consequências e riscos

- **Modelo de confiança «honesto mas curioso» (ADR-0030/0031) mantém-se:** um servidor malicioso pode omitir, repetir ou reverter registos, e um cliente desatualizado pode ressuscitar eliminações. Por isso o sync não é um backup, e a rota de `.pvbak` e a rotina do host existem.
- **O cofre real passa a ter uma única casa (o G4)**, outra vez com o risco do ADR-0036: um defeito no caminho de escrita é perda de dados. O backup gate é obrigatório antes de ligar.
- **Superfície nova na rede:** a credencial de dispositivo é o segredo mais sensível do agente; revogação e rotação desde o primeiro dia; limite de taxa e registos próprios (sem conteúdo) nas rotas de sync, porque `Origin`/antiforgery não se aplicam a clientes que não são browsers.
- **Emparelhar substitui o cofre local** (com backup prévio): é uma ação destrutiva e tem de pedir confirmação explícita, mostrando o que será substituído.
- **Instância única do `vault.db`:** por isso o agente nunca o abre; só a app desbloqueada escreve nele.
- **Dimensão:** a maior alteração desde o Web. Entrega-se em fases independentes (F0 a F6 em `docs/roadmap.md`), com o sync desligado entre elas.
- **Comunicação pública (ADR-0038, decisão 6):** a página **não promete sync**; é para o G4 do dono.

## Fases

F0 decisões (feita) · F1 servidor: credencial de dispositivo e rota de `.pvbak`, atrás de `Vault:WritesEnabled` e do backup gate · F2 migração aditiva do `vault.db` · F3 `PocketVault.SyncAgent` · F4 aplicar, fundir e emparelhar no Desktop · F5 instalação (MSI) · F6 documentação e guia de operação do G4.

## Alternativas rejeitadas

- **Rede dentro da app Desktop:** mais simples de distribuir, mas obriga a relaxar `NetworkBoundaryTests` e a pôr código de rede no executável do cofre.
- **Agente que escreve no `vault.db`:** quebraria a instância única e a invariante 16 (nenhum valor derivado da chave chega à persistência depois da revogação) e não consegue validar o AEAD sem a chave.
- **Expor o G4 à internet:** muda o modelo de ameaça e contraria a política de só tailnet.
- **Desktop ou «o mais recente» a mandar no primeiro emparelhamento:** com vários desktops da mesma conta, divergiriam; e «o mais recente» exigia confiar em relógios de clientes.
- **Só backups, sem sync:** era a recomendação inicial, mas o dono escolheu o sync completo.
