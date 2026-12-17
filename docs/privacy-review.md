# Revisão de privacidade — 2026-10-04

Esta revisão descreve comportamento técnico atual; não constitui parecer jurídico nem declara conformidade RGPD para distribuição pública. O alcance é o MVP académico com uma conta Owner inicial e Server ainda não autorizado para escritas Production.

## Minimização e localização dos dados

| Área | Dados persistidos | Proteção/limite |
|---|---|---|
| Desktop | ciphertext do cofre, cabeçalho, outbox/cursor/tombstones e credencial Desktop no envelope privado | caminhos persistentes sob `%LOCALAPPDATA%\PocketVault`, resolvidos por `AppDataVaultPaths`; password, MK, VEK, plaintext e bearer não entram em configuração ou logs |
| Documentos | blocos e cabeçalho cifrados; IDs, tamanhos, número de blocos e datas operacionais | fora da raiz pública; nome, tipo, descrição e ligações ficam no envelope cifrado |
| Backups | base, documentos e cópia cifrada independente | mesma exposição criptográfica do cofre; retenção operacional ainda requer decisão por ambiente |

O Server vê metadata operacional inevitável: conta, `VaultId`, IDs, tipo de registo, revisão, tamanho, cursor, tombstone e tráfego. Isto não é apresentado como zero-knowledge absoluto. O threat model enumera também o leak de tamanho e timestamps de documentos.

## Logs e diagnósticos

Logs de Production são desligados por omissão e só admitem eventos/coarse outcomes permitidos. Não podem conter password, bearer, chave, recovery material, clipboard, plaintext, envelope inteiro ou exceção com conteúdo sensível. Testes usam apenas credenciais sintéticas. Crash dumps, bases runtime, backups e logs não entram no repositório.

## Exportação e eliminação

Exportar um documento cria plaintext fora do cofre apenas após confirmação explícita; abrir fora materializa uma cópia temporária e tenta limpá-la, informando quando fica pendente. Uma exportação CSV/importação de terceiros é igualmente plaintext que pertence ao utilizador e não recebe promessa de apagamento seguro.

O MVP permite eliminar registos e documentos, mas **não** implementa ainda exportação integral de conta/cofre, eliminação de conta, política de retenção para backups/tombstones nem fluxo de pedido do titular. Por isso nenhuma interface deve afirmar esses direitos como concluídos.

## Retenção e decisão antes de distribuição pública

Sessões, credenciais revogadas, tombstones, change log, backups e uploads abortados têm papéis técnicos distintos. Uploads abandonados podem ser limpos pelo Server com idade configurada; isto não define retenção de conta nem de backup. Antes de dados reais ou distribuição pública é obrigatório decidir e documentar: responsável/tratamento, base legal, prazos por categoria, processo de exportação/eliminação, destinatários/subprocessadores, resposta a incidente e evidência do restauro. A decisão deve ser revista para a jurisdição e deployment efetivos.
