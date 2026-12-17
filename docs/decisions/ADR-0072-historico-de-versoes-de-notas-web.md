# ADR-0072 — Histórico de versões das notas (proposta)

- Estado: **Proposto** (2026-11-11). Só a política pura e os testes de contrato estão implementados; **nada** do armazenamento.
- Contexto de trabalho: ramo `feat/markdown-editor-web2-20261111` (editor de notas Web 2). O número pode colidir com um ADR da faixa Desktop criado em paralelo; quem fizer o merge renumera o segundo.
- Relaciona-se com: ADR-0017 (notas cifradas em Markdown), ADR-0026 (réplica Web v2 com notas), ADR-0028 (armazém de registos cifrados para Web e sync), ADR-0036 (documentos).

## Contexto

O proprietário pediu, no editor de notas, uma lista de versões anteriores com data e restauro (como no Word/OneDrive). Hoje uma nota é **um** registo cifrado `(note_id, revision, envelope)` com concorrência otimista; guardar substitui o envelope e a versão anterior deixa de existir (no servidor e na cópia local IndexedDB). Não há onde guardar versões sem tocar no armazenamento — e AGENTS.md exige, para qualquer mudança de formato cifrado ou de armazenamento, ADR, migração versionada, backup cifrado prévio, testes de compatibilidade e `docs/vault-format.md`.

## Alternativas consideradas

| Alternativa | Avaliação |
|---|---|
| A. Versões dentro do próprio payload da nota (`history: [...]` no JSON cifrado) | Rejeitada. Muda o formato do payload que o Desktop também lê (validação estrita em `NoteContracts`, `NoteFormatException`); cada gravação reenvia todo o histórico (tamanho cresce até ao limite de 256 KiB); conflitos de sync passam a misturar histórico com conteúdo. |
| B. Versões como **notas comuns** extra (`encryptNote` com outro id) | Rejeitada. Apareceriam na lista de notas, entrariam em pesquisa/exportação e um registo de versão poderia ser apresentado como nota (sem separação de domínio). |
| C. **Novo tipo de registo `note-versions`** no armazém de registos cifrados (ADR-0028), com o **mesmo envelope, AEAD e chave do cofre** já aceites e um rótulo de contexto próprio no AAD | **Escolhida.** Aditiva: não altera registos `notes` existentes; registos novos só existem depois de um cliente que os conheça gravar; clientes antigos ignoram-nos. |
| D. Versões só locais (IndexedDB do browser) | Rejeitada como solução única: perdem-se ao trocar de dispositivo, não entram em backups completos e criariam uma divergência Web/Desktop. Pode ser cache, nunca fonte. |

## Decisão (proposta)

1. **Registo:** `note_versions(version_id, note_id_ref, revision, envelope)` — uma tabela/coleção nova, espelho de `notes`. `note_id_ref` é o identificador da nota em claro **só** se o modelo de ameaça aceitar a ligação (o servidor já vê quantas revisões uma nota tem); alternativa mais privada: guardar `note_id` só dentro do payload cifrado e listar versões por pedido ao cliente (custa decifrar todas as versões do cofre). Decidir na fase de implementação; o contrato de teste suporta ambos.
2. **Cifra:** reutilizar o envelope de registos aceite (o mesmo usado por `encryptNote`/`encryptDocumentMetadata`), com AAD que inclua um **rótulo de tipo distinto** (`note-version`) e o `version_id`, para que um envelope de versão nunca seja aceite como nota nem vice-versa. **Não** se inventa algoritmo, formato de chave ou KDF; o rótulo novo é a única adição e exige revisão de segurança e testes de rejeição cruzada (versão↔nota, versão de outra nota, outro cofre).
3. **Payload (cifrado):** `{ schema: 1, noteId, title, content, createdUtc, sourceRevision }` — Markdown em texto simples, como a nota.
4. **Quando se cria uma versão:** ao **guardar** uma nota cujo conteúdo ou título mudou, guarda-se o estado **anterior** como versão, no máximo uma vez a cada 10 minutos por nota (gravações seguidas juntam-se); restaurar também cria uma versão do estado que é substituído (o restauro é reversível).
5. **Retenção:** por nota, as **50** versões mais recentes **e** nenhuma com mais de **90 dias**; a versão mais recente é sempre mantida, mesmo antiga. A limpeza é feita pelo cliente que grava (apaga as que caem fora), nunca pelo servidor sem chave.
6. **Restauro:** escreve o conteúdo da versão na nota atual como uma gravação normal (mesma concorrência otimista); a versão restaurada não é apagada.
7. **Migração:** aditiva e versionada — cria a tabela/coleção vazia; **nenhum** registo existente é reescrito. Ainda assim, por regra do projeto, corre depois de um backup cifrado completo e com teste de compatibilidade (cliente antigo + base nova; cliente novo + base sem versões).
8. **Backups e sync:** as versões entram nos backups completos e na exportação cifrada; o sync trata-as como registos independentes (sem conflitos de conteúdo: são imutáveis). `docs/vault-format.md` ganha a secção do tipo novo.
9. **Desktop:** o Desktop (SQLite local) precisa da mesma tabela e regra; até lá, o Desktop ignora `note_versions` recebidas por sync e não as apaga.

## O que foi feito neste ramo (e onde parou)

- `src/PocketVault.Web/Client/security/note-version-policy.js`: **política pura** (quando criar uma versão, que versões manter, forma do payload em claro) e `tests/client/note-version-policy.test.js` como **testes de contrato**. Não é chamada por nenhuma interface nem toca em armazenamento.
- **Não feito (exige alterações fora do âmbito seguro desta faixa):** rótulo de contexto no BrowserCore e no Desktop Core, tabela/migração SQL Server e SQLite, endpoints `/api/vaults/{id}/note-versions`, réplica IndexedDB, interface «Versões anteriores» no editor, backups e `docs/vault-format.md`. Nenhum destes passos deve avançar sem aprovação explícita do proprietário e revisão de segurança.

## Consequências

- Positivas: restauro de versões sem mudar o formato das notas; reversível (apagar a coleção nova devolve o estado atual); compatível com clientes antigos.
- Negativas: mais registos e espaço (limitado a 50 × tamanho de nota por nota); metadados novos visíveis ao servidor (número e datas de versões; ver ponto 1); uma superfície criptográfica nova (rótulo de AAD) a rever.
