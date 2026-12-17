# Modelo de dados

## Identidade e autenticação da conta Web — ADR-0053

- `accounts.email_normalized` e `accounts.password_hash` são ambos nullable apenas para preservar contas TOTP-only anteriores à migração; para identidades modernas ambos estão preenchidos e o email tem índice único filtrado.
- `pending_account_registrations` guarda IDs internos, email normalizado, hash da password e datas de expiração/consumo. Não dá acesso ao cofre nem cria Owner antes do MFA.
- `account_login_challenges` associa um desafio curto de password+TOTP a uma conta, com expiração e consumo único.
- `totp_enrollments.registration_id` liga o QR de inscrição ao registo pendente; `totp_credentials` só é criado na confirmação válida.
- `passkey_credentials` guarda credencial pública e metadados Identity; `webauthn_challenges` guarda o estado da cerimónia, purpose, associação à conta quando for registo, expiração e consumo.

As migrações `20261019_account_credentials` e `20261019_passkey_identity_data` são explícitas e aditivas. Não guardam password em claro nem chave privada do autenticador.

## Cofre local Desktop — SQLite

- `vault_header`: versões de formato/binding, Vault ID, KDF, salt, VEK embrulhada e metadata de criação.
- `entries`: ID opaco, revisão aleatória e envelope `VaultEntry`.
- `notes`: ID opaco, revisão aleatória e envelope `VaultNote`.
- `documents` e ficheiros `.pvdoc`: metadata e conteúdo cifrado por blocos.
- `vault_security`: metadata de segurança autenticada, criada de forma aditiva.
- `migrations`: versões de migração não sensíveis; a linha 3 identifica a estrutura local de sync e não se confunde
  com `schema_version` autenticado.

O payload de uma entrada contém nome, utilizador, password, URL, notas, pasta, etiquetas, favorito e timestamps lógicos.
O SQLite expõe estrutura, contagens, tamanhos, IDs e momentos de escrita, mas não guarda índices plaintext dos campos.

Entradas e notas continuam a ser eliminadas fisicamente no armazenamento local, mas cada CRUD individual pode gravar a
alteração e a intenção na mesma transação quando a migração 3 está ativa. A migração cria `sync_outbox` (envelopes
cifrados e intenções), `sync_cursor` e `sync_tombstones`, depois de backup cifrado prévio; o desbloqueio normal garante
a migração e os batches de entradas criam um intent por item.

Um batch remoto coalescido atualiza ciphertexts ativos ou tombstones e o cursor numa única transação. Não pode tocar
num registo que tenha intent local em `Pending`; esse caso fica guardado para a resolução explícita de conflitos.

## Estado autoritativo — PocketVault Server


- `accounts`, `vaults`, `vault_memberships`, sessões Web e dados de autenticação TOTP;
- `desktop_clients`: instalação explícita, cofre associado, nome, validade/revogação e apenas SHA-256 do bearer;
- `vault_headers`: cabeçalho necessário ao unlock, sem VEK em claro;
- `encrypted_vault_records`: `(VaultId, RecordType, RecordId, Revision, Envelope?, IsDeleted)`;
- `vault_state`: `StoreVersion` atual por cofre;
- `vault_changes`: história ordenada de identidades/revisões/tombstones e, para alterações activas posteriores à
  migração `20261002_change_log_envelopes`, o envelope cifrado histórico;
- `write_idempotency`: resultados operacionais sem envelope;
- `document_contents`: estado e cabeçalho cifrado de cada conteúdo.

Os blocos de documentos ficam fora da pasta do site, identificados apenas por GUIDs e índice validado. O Server não
guarda nome, descrição, tags, password, notas ou conteúdo de documento em claro.

`Revision` faz CAS por registo e é aleatória. `StoreVersion` ordena mutações aceites no cofre e não substitui revisão.
Nenhum dos dois é uma garantia criptográfica anti-rollback.

## Metadata visível

O Server observa conta, Vault ID, tipo e ID opacos, revisão, tombstone, tamanhos, StoreVersion, horários operacionais e
tráfego. Esta exposição é necessária ao protocolo atual e deve ser minimizada; “zero-knowledge” não significa ausência
de metadata.

## TOTP importado

A importação CSV do iCloud continua sem criar campo próprio. O valor `OTPAuth`, quando existe, é acrescentado às notas
sob a etiqueta fixa `TOTP (importado): ` para permitir uma migração futura determinística. Um valor que exceda os
limites é recusado, nunca truncado.


> **Abertura inicial do cofre Web — 2026-10-20:** não adiciona tabelas nem altera o modelo persistido. O cabeçalho cifrado continua em `vault_headers`, associado ao `vault_id`; a rota de inicialização só permite gravar o cabeçalho quando não há dados anteriores para esse cofre e nunca o substitui. A identidade continua em `accounts`/`vault_memberships` e TOTP/passkeys mantêm armazenamento individual existente.