# ADR-0108 — Revisão de segurança da escrita da extensão e ativação do «Guardar password?» (2026-12-13)

Estado: **aceite pelo proprietário (ativação do build `on` autorizada no chat em 2026-12-13); migração por aplicar em produção.** Complementa o [ADR-0088](ADR-0088-permissao-opcional-para-pedido-de-guardar.md) e o [ADR-0090](ADR-0090-escrita-da-extensao-e-decisoes-de-publicacao-2026-11-12.md).

## Contexto

O pedido «Guardar password?» estava dormente: o servidor já tinha o scope `vault.read vault.entries.write`, a migração `20261114000300_ExtensionEntryWrites`, o token de 5 minutos e os gates de configuração, mas o build `on` recusava sem a aprovação da revisão de segurança. Esta revisão foi feita em 2026-12-13 (leitura de código por um revisor independente, mais ensaio em Chrome real) e a ativação foi autorizada.

## Revisão — o que foi verificado

- **Leitura de código (revisor independente):** a password só vive na memória do service worker (TTL 2 min, máx. 8, descartada ao navegar/bloquear/desligar) e no offscreen; não chega à página, à barra, a logs nem a storage; só eventos confiáveis com ativação do utilizador e campo escrito/colado; remetentes validados (`sender.id`, frame de topo, URL exata da barra, `documentId`); sem `externally_connectable`; o servidor só aceita POST/PUT de `entries` com o token estreito (DELETE, notas e documentos recusados), propriedade do cofre verificada duas vezes (a segunda na transação), CSRF/CORS, idempotência com CAS, partição própria de rate limit, TOTP novo por autorização, migração aditiva e reversível que recusa em vez de apagar. 0 achados críticos, 0 altos.
- **Ensaio em Chrome 159 real** (`tests/browser-e2e.mjs --save-prompt-e2e`, servidor sintético): duplicado exato suprimido, falha de procura fecha em falha, cancelar não escreve, falha de escrita comunicada sem persistir, guardar escreve uma entrada cifrada (sem plaintext no estado do servidor), repetição não duplica, entrada guardada decifra e preenche, atualização com segunda confirmação e escrita de revisão. Passou em duas execuções seguidas; uma execução anterior falhou no passo de «Atualizar» por temporização do gate de permanência (intermitente do harness, a vigiar).
- **Testes:** `npm test` da extensão 417/417; `ExtensionVaultEntryHttpTests` 16/16; testes SQL do store de autorização da extensão (incl. CHECK de scope nas três tabelas) em LocalDB descartável, aprovados.

## Defeitos encontrados e corrigidos

1. **Defeito real no Chrome 159:** o browser serializa `background: transparent` como `none`; a verificação de integridade do iframe comparava com o literal e fechava a barra como «adulterada» ao abrir. Agora compara com a serialização do próprio browser e exige a prioridade `important` (testes de regressão).
2. **M1:** o servidor aceitava qualquer revisão enviada pelo token da extensão. Passa a exigir revisão 1 na criação e `esperada + 1` na atualização (teste de regressão).
3. **M3:** uma página podia embutir `bar.html` e reclamar o pedido. Passa a existir um nonce de uso único (devolvido pelo worker, entregue por `postMessage` só ao iframe criado pelo content script); reclamações sem nonce são recusadas sem descartar o pedido.
4. **B6:** `npm run pack` recusa manifestos com permissões de loopback (build `test`).
5. Harness do ensaio: o popup da barra de ferramentas fechava-se entre abrir e anexar, e o separador perdia o foco; reabertura e emulação de foco. O ensaio da barra não era defeito do harness: era o defeito 1.

## Riscos aceites / não corrigidos (decisão do proprietário a rever)

- **M2:** o build `on` pede o scope de escrita em todos os inícios de sessão, mesmo a quem nunca ativa a opção, e o servidor limita então todos os tokens a 5 minutos (novo TOTP de 5 em 5 minutos). É coerente com o ADR-0090 (token curto), mas penaliza o autofill. Alternativa por decidir: pedir o scope só ao ativar a opção, com tokens de leitura de 30 min separados.
- **M1 parcial:** não há orçamento de escritas por token; o teto é 30/min por conta e origem. Um token roubado (5 min) pode ainda sobrescrever entradas com lixo cifrado dentro desse teto.
- **B1:** duas janelas a iniciar sessão em simultâneo podem criar duas entradas; com várias entradas do mesmo utilizador no host só se oferece «Guardar» (nova). Subdomínio exato não casa com o domínio base.
- **B2:** em instâncias/aliases da Web PocketVault com origem diferente da configurada, o campo de desbloqueio pode ser tratado como login.
- **B3/B5:** a procura de duplicados percorre o cofre uma entrada por pedido (limite de leitura de 30/min); o token é resolvido na base antes do limitador.
- **B4:** foco provocado por script satisfaz a verificação de permanência (a visibilidade IOv2 continua exigida).
- **B7:** qualquer site HTTPS consegue detetar a extensão (recurso acessível), já aceite no ADR-0088.
- **B8:** pequenas assimetrias OAuth sem exploração hoje (código não consumido em falha PKCE; consentimento sem vincular a sessão).
- O IntersectionObserver v2 contra `transform`/`filter` aplicados por antepassados da página **não foi verificado** em browser real, nem o Edge (o ensaio falha no popup da barra de ferramentas antes da barra).
- Não verificado: Up/Down da migração numa base real além dos testes SQL descartáveis; ensaio contra o servidor real; fluxo completo guardar → Desktop/Web.

## Ativação e operação

- Extensão: o pacote da loja é construído com `POCKETVAULT_SAVE_PROMPT=on` e `POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED=true` **apenas na linha de comando do build**; nunca em ficheiros do repositório.
- Servidor (por fazer pelo proprietário, nada foi aplicado): (1) backup completo e prova de restauro; (2) aplicar a migração `20261114000300_ExtensionEntryWrites` pelo caminho operacional com os gates existentes; (3) configurar `PocketVault__ExtensionAuth__Scopes__1=vault.read vault.entries.write`, `EntryWritesEnabled=true`, `EntryWriteSecurityReviewApproved=true` e `Vault:WritesEnabled`; (4) só então publicar o pacote da loja. Sem estes passos o pacote `on` pede o scope e o servidor recusa-o.

## Adenda 2026-12-13 — cartão flutuante

A barra horizontal passou a **cartão flutuante** no canto superior direito (iframe `chrome-extension://`, nonce e gate anti-clickjacking mantidos): uma só ação principal (Guardar ou Atualizar) e as restantes (Agora não, Guardar como nova password, Editar, Nunca para este site, Fechar) num menu «⋯» (`role=menu`/`menuitem`). Estados: a guardar, sucesso (só depois da resposta do worker; fecha em 2,5 s) e erro com «Tentar novamente». A repetição mantém a password só em memória no worker (máx. 3 tentativas, no TTL de 2 min) e procura antes de escrever, para não duplicar uma escrita que tenha chegado ao servidor sem resposta; em conflito de revisão a repetição também falha (só PUT, nunca cria outra entrada). Ensaio em Chrome 159: PASS (menu, falha com repetição, guardar, duplicado, atualização). Não verificado: aspeto visual por captura, nem Edge.

## Adenda 2026-12-16 — pesquisa em todo o cofre no popup

- Nova pesquisa iniciada pelo utilizador no popup (`SEARCH_CREDENTIALS`, só ao submeter): o worker percorre as páginas do cofre e o offscreen decifra cada entrada e compara o texto com nome, utilizador e host. Só volta nome, utilizador e host (máx. 30), nunca a password nem as notas; nada é guardado e a pesquisa não sai da extensão.
- Copiar a password de um resultado (`COPY_SEARCH_PASSWORD`) usa o mesmo ciclo preparar/confirmar/cancelar, prazo de 5 s e permissão `clipboardWrite` da cópia normal, mas sem exigir que o site da entrada seja o do separador: é uma ação explícita do utilizador sobre o seu próprio cofre. Preencher continua limitado ao site aberto; o menu embutido nos campos não aceita estas mensagens.
- Limites existentes mantêm-se (páginas, bytes, prazo, cofre bloqueado e geração).
