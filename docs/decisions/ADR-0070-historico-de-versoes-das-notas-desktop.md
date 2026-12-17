# ADR-0070 — Histórico de versões das notas no Desktop (proposta)

Estado: **proposto** em 2026-11-11 (faixa «Desktop 2», `feat/markdown-editor-wpf2-20261111`). **Não implementado.** O número pode ter de mudar na integração se outra faixa tiver usado o mesmo.

## Contexto

O proprietário pediu uma lista de versões anteriores de cada nota, com data e restauro. Isto toca no armazenamento local cifrado (`docs/vault-format.md`, tabela `notes`), por isso exige ADR antes de código. O ADR-0068 aprovou migrar o SQLite para EF Core por fases no futuro: a alteração tem de ser mínima, aditiva e reversível.

## Decisão proposta

1. **Tabela aditiva `note_versions`** `(note_id, version_id, created_utc, envelope)`, criada a pedido com `CREATE TABLE IF NOT EXISTS`, como `notes` e `vault_security`. Nenhuma linha existente muda; `schema_version` do cabeçalho **não** sobe (é dado autenticado de todos os envelopes — ver «Security metadata table» em `vault-format.md`).
2. **Mesmo envelope e mesma chave** das notas (AES-256-GCM com a VEK, mesmo `padding ladder`), com um **propósito novo autenticado** `VaultNoteVersion` e AAD com Vault ID + note ID + version ID, para que uma versão não possa ser lida como nota atual nem transplantada. Não se inventa criptografia: é o formato aceite com outro propósito, como `VaultNote` em relação a `VaultEntry` (ADR-0017).
3. **Quando se cria uma versão:** ao gravar uma nota cujo conteúdo mudou, a revisão anterior é copiada (re-cifrada com o novo propósito) para `note_versions` na mesma transação da gravação. Nunca ao escrever tecla a tecla.
4. **Retenção:** no máximo 50 versões e 90 dias por nota (o que for mais restritivo), aplicada na mesma transação; eliminar a nota elimina as versões.
5. **Restauro:** restaurar uma versão é uma gravação normal (o atual vira versão); não apaga nada.
6. **Backups:** os backups completos cifrados já copiam a base inteira; a tabela entra sem mudança de formato. Um cofre antigo sem a tabela abre e funciona igual (a tabela nasce na primeira gravação).
7. **Reversível:** apagar a tabela devolve o cofre ao estado anterior; nenhum leitor antigo a consulta.
8. **Sync:** fora de âmbito. As versões ficam locais até haver decisão própria (o sync cifra registos por cliente; versões aumentariam a quota).

## Porque não foi implementado nesta faixa

Precisa de: (a) um novo propósito de envelope no Core com testes de recusa cruzada, (b) migração/criação aditiva com **backup cifrado prévio** pelo mecanismo existente e testes com base sintética antiga sem a tabela, (c) atualização de `docs/vault-format.md`, (d) UI de lista/restauro. Em conjunto não cabia com segurança no orçamento desta faixa; ficou priorizado por último pelo proprietário. Nada no código atual depende desta proposta.

## Testes de contrato a escrever primeiro (RED)

- Cofre sintético antigo sem `note_versions` abre, lê e grava notas; a tabela nasce na primeira gravação com alteração.
- Uma versão decifra só com o propósito `VaultNoteVersion` e o par (note ID, version ID) certos; trocar IDs ou propósito falha AEAD.
- Retenção: a 51.ª versão remove a mais antiga; versões com mais de 90 dias são removidas na gravação.
- Restaurar cria uma versão do estado atual e não altera outras notas.
- Backup completo e restauro preservam as versões.

## Custo se estiver errado

Mais espaço no cofre (até 50 cópias cifradas por nota, limitadas a 256 KiB cada) e mais um propósito de envelope a manter na futura migração para EF.
