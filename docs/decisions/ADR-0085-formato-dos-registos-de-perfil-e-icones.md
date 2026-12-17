# ADR-0085 — Formato dos registos de perfil e de ícones (2026-11-12)

Estado: **proposto, aguarda aprovação do proprietário**. Nada disto está implementado nem migrado. É a decisão de formato que o [ADR-0084](ADR-0084-perfil-familia-e-logos-dos-sites-2026-11-12.md) (pontos 1 e 4) e o AGENTS.md exigem antes de qualquer código que acrescente propósitos de envelope ou tipos de registo. Trabalho **pós-RC**, respeita o congelamento do [plano do RC](../release-candidate-plan-2026-11-11.md). Não autoriza migrações em produção, publicação nem cobrança. Especificação de desenho: [perfil-familia-logos-tutorial-2026-11-12.md](../specs/perfil-familia-logos-tutorial-2026-11-12.md) §6 (este ADR é normativo; em caso de divergência vale o ADR).

## Contexto

O ADR-0084 decidiu que a fotografia de perfil do titular fica no servidor, cifrada no cliente, e que os logos dos sites ficam cifrados no cofre. Nenhum dos dois tem hoje onde viver: o formato PVLT v2 conhece 13 propósitos de envelope (`EnvelopePurpose` 1 a 13, o último é `VaultRecoveryKitWrappedKey`) e o servidor só aceita três tipos de registo (`EncryptedVaultRecordType`: `VaultEntry = 1`, `VaultNote = 2`, `VaultDocument = 3`), com `CHECK(record_type IN (1,2,3))` sem nome em `encrypted_vault_records`, `vault_changes` e `vault_sync_snapshot_records`. O Desktop espelha-os em `VaultRecordType` e `SyncRecordType`. A quota soma já todos os envelopes vivos (`GetLogicalUsageAsync`).

A fotografia de perfil da família tem um problema à parte: o titular tem de **ver** a imagem de cada membro (resposta P-04), o que é incompatível com um registo cifrado no cliente. Resolve-se com um objeto separado e **fora do formato E2E**, descrito no [ADR-0086](ADR-0086-modelo-da-familia.md) e delimitado aqui só para que ninguém o confunda com estes registos.

## Decisão

1. **Nenhuma primitiva nova.** PVLT v2, AES-256-GCM com nonce aleatório de 12 bytes e tag de 16, chave = VEK do cofre do utilizador, AAD existente (magic, versão, propósito, algoritmo, Key ID, `schema_version`, Record ID, Vault ID). `schema_version` e `format_version` **não mudam** (mesma razão do [ADR-0010](ADR-0010-additive-vault-security-metadata.md): é entrada autenticada de cada envelope, não um contador de migração). Revisão aleatória `1..2^62` e CAS como nas entradas.
2. **Três propósitos de envelope novos**, aditivos: `VaultProfilePhoto = 14`, `VaultPreferences = 15`, `VaultSiteIcon = 16` (em `CryptoEnvelope.cs` e no espelho JavaScript). Um envelope de um propósito não abre como outro (o propósito está no AAD).
3. **Dois tipos de registo novos**, aditivos:

   | Tipo | Valor | Segmento de rota | Cliente (Desktop) |
   |---|---|---|---|
   | `VaultProfile` (fotografia e preferências) | 4 | `profile` | `VaultRecordType.Profile = 4`, `SyncRecordType.Profile = 4` |
   | `VaultSiteIcon` | 5 | `site-icons` | `VaultRecordType.SiteIcon = 5`, `SyncRecordType.SiteIcon = 5` |

4. **Identificadores fixos no tipo 4.** O tipo 4 só admite dois `recordId`, constantes publicadas por este ADR (valores a fixar na implementação, GUIDs gerados uma vez e escritos nos vetores): `ProfilePhotoRecordId` (propósito 14) e `PreferencesRecordId` (propósito 15). O servidor recusa qualquer outro `recordId` no tipo 4 (`400 invalid-record`), o que limita o tipo a dois registos por cofre e faz com que dois dispositivos a criarem a fotografia concorram pelo **mesmo** registo (CAS, sem duplicados). Um identificador fixo não enfraquece a ligação: o Vault ID está no AAD.
5. **Ícones com `recordId` aleatório.** Um GUID aleatório por ícone. Um identificador derivado do domínio (por exemplo UUIDv5) é **proibido**: permitiria ao servidor testar domínios por dicionário. O domínio só existe dentro do ciphertext. Dois dispositivos podem criar ícones para o mesmo domínio; o cliente fica com o de `fetchedUtc` mais recente e apaga o outro. Máximo de **500** ícones vivos por cofre (`409 site-icon-limit`).
6. **Plaintext de cada registo** (JSON UTF-8, antes de cifrar; membros desconhecidos são ignorados na leitura e **preservados** na escrita, ler-modificar-escrever):

   Fotografia (propósito 14): `{ "v": 1, "mime": "image/jpeg", "width": 256, "height": 256, "data": "<JPEG Base64>", "updatedUtc": "<ISO 8601>", "pad": "<enchimento>" }`

   Preferências (propósito 15): `{ "v": 1, "siteIcons": { "enabled": false, "decidedUtc": null }, "webOnboarding": { "state": "pending|completed|skipped", "atUtc": null, "guideVersion": 1 }, "pad": "<enchimento>" }`. Ausência do registo = valores por omissão (logos desligados, tutorial pendente).

   Ícone (propósito 16): `{ "v": 1, "host": "<host normalizado>", "mime": "image/png", "size": 64, "data": "<PNG Base64>", "fetchedUtc": "<ISO 8601>", "source": "desktop|extension", "pad": "<enchimento>" }`

   O consentimento **por dispositivo** para a descarga de logos (ADR-0087) **não** vai neste registo: é um marcador local por dispositivo (a preferência sincronizada diz «ligado», o dispositivo decide se já consentiu).
7. **Limites** (o servidor valida forma, tamanho, tipo e contagem; não interpreta o plaintext):

   | Registo | Imagem (bytes) | Enchimento do JSON | Envelope máximo | Número por cofre |
   |---|---|---|---|---|
   | Fotografia | ≤ 65 536 (JPEG 256×256) | múltiplos de 32 KiB, até 96 KiB | 96 KiB + 128 | 1 |
   | Preferências | — | 1 024, 2 048 ou 4 096 bytes | 4 KiB + 128 | 1 |
   | Ícone | ≤ 16 384 (PNG 64×64) | 4, 8, 16 ou 24 KiB | 24 KiB + 128 | 500 vivos (pior caso ≈ 12 MB) |

   Envelope acima do limite do tipo ⇒ `413 envelope-too-large`. Os registos novos contam para a quota pela soma existente, sem código novo.
8. **Imagem de entrada tratada como hostil** (igual em Web e Desktop): ficheiro ≤ 5 MiB; JPEG e PNG confirmados por bytes mágicos; dimensões lidas do cabeçalho (IHDR/SOF) **antes** de descodificar, ≤ 4 096 px; primeiro frame apenas; recorte quadrado e redução para 256×256; recodificação JPEG (qualidade 0,85 → 0,75 → 0,60, recusa se ainda exceder 65 536 bytes), o que elimina EXIF, GPS, perfis e conteúdo ativo. O original nunca sai do dispositivo.
9. **O avatar de família está fora deste formato.** É uma imagem pequena (JPEG 128×128, ≤ 16 384 bytes) que o membro **escolhe** partilhar com o titular, guardada em tabela própria e **legível pelo servidor** (ADR-0086). Não usa envelope, não usa os propósitos 14 a 16 e não entra no cofre nem no sync. A fotografia privada (propósito 14) continua cifrada no cliente e só do membro.

## Compatibilidade e migração

- **Servidor (SQL Server, ADR-0076):** uma migration EF tipada altera o `CHECK(record_type IN (1,2,3))` das três tabelas para `IN (1,2,3,4,5)`. Como estes `CHECK` **não têm nome** no baseline congelado, a migration localiza-os por `sys.check_constraints` e recria-os com nome (`CK_encrypted_vault_records_type` e equivalentes) por `migrationBuilder.Sql`, a exceção admitida pelo ADR-0068 #2; o contrato (`SqlServerSchemaContract`) passa a exigir os `CHECK` com nome. Atualiza-se também a prontidão, o preflight e a matriz de privilégios (sem privilégios novos). **Backup verificado antes de `--migrate-schema`**; nenhuma migração de produção sem autorização expressa. Esta migration não depende de nenhuma tabela de billing.
- **Desktop (SQLite):** migração local **5** (identificador na tabela `migrations`, a confirmar contra o estado real na implementação; **não** é o `schema_version` autenticado) cria `profile_records (record_id, revision, envelope)` e `site_icons (record_id, revision, envelope)`, com a forma verificada depois do `CREATE TABLE IF NOT EXISTS` (como na migração 3). Corre só depois de um `.pvbak` pré-migração validado (`IPreMigrationBackupService`), numa transação; não toca em `vault_header`, entradas, notas, documentos nem kit de recuperação. O `.pvbak` copia a base inteira, pelo que passa a incluir as tabelas novas; `StagedVaultIntegrity` e o restauro têm de as reconhecer. A ativação do kit de recuperação (schema 4) só aceita cofres sem tabelas locais de sync; a ordem entre esta migração, a de sync e o kit tem de ficar provada por teste.
- **Cliente anterior (N-1):** não conhece os tipos 4 e 5. O servidor só os entrega em `/changes` e nos snapshots a clientes que declarem capacidade suficiente no cabeçalho `X-PV-Client-Capability`; para os restantes, salta-os e avança o cursor. O cabeçalho existe em `ClientCapability.cs` (declaração do cliente, **modo observação**, sem recusa) e o código cita um «ADR-0063» **que não existe** em `docs/decisions`. Este ADR formaliza: (a) o valor `2` significa «conhece os tipos de registo 4 e 5»; (b) é uma declaração do cliente, não prova de segurança, e serve só para **não enviar** tipos que o cliente não sabe guardar; (c) um cliente sem declaração válida (`Effective = 0`) recebe apenas os tipos 1 a 3. O binário N-1 declara `1`, pelo que nunca recebe 4 ou 5.
- **Experiência obrigatória antes da migração local:** confirmar, com dados sintéticos e binário N-1 real, se um cofre migrado por N abre em N-1 (as tabelas extra são ignoradas?). Se N-1 as recusar, a migração 5 fica atrás de um aviso explícito de «esta versão não pode ser aberta por versões anteriores», e a decisão volta ao proprietário.
- `/vault-local` (IndexedDB v1) e `/vault-demo` **não** recebem fotografia nem ícones nesta fase (mostram monogramas), para não mexer na versão técnica do IndexedDB.

## Testes de compatibilidade obrigatórios

1. **Vetores fixos** por propósito 14, 15 e 16 (chave, nonce, AAD, plaintext, ciphertext) verificados em C# e em JavaScript; envelope de propósito X não abre como Y; transplante entre cofres e entre registos falha.
2. **Migration EF:** `EfSchemaMigrationCompatibilityTests` (base nova = base migrada; `CHECK` com nome; divergência recusada; preflight com o novo identificador).
3. **Migração local 5:** backup obrigatório antes; falha a meio reverte; cofre migrado abre; `.pvbak` novo restaura; cofre migrado por N aberto por N-1 (resultado da experiência acima).
4. **Sync:** cliente sem capacidade não recebe tipos 4/5 e avança o cursor; cliente com capacidade recebe; o servidor recusa `recordId` fora dos dois fixos no tipo 4, o 501.º ícone e envelopes acima do limite.
5. **Pipeline de imagem:** bytes mágicos falsos, PNG com IHDR gigante, JPEG com EXIF/GPS (saída sem metadados), ficheiro truncado, animado, > 5 MiB, resultado > 64 KiB após três qualidades; corpus partilhado C#/JS e no `tools/PocketVault.FuzzHarness`.
6. Dados sintéticos apenas; saídas de teste sem segredos, domínios reais nem imagens pessoais.

## Alternativas consideradas

| Alternativa | Porque não |
|---|---|
| Fotografia e ícones em armazenamento próprio por conta (tabela/ficheiros), fora do cofre | Abre um segundo canal, uma segunda chave e uma segunda contabilidade de quota; perde-se o sync, o backup e a eliminação já existentes |
| Ícone dentro do payload de cada entrada | Incha as entradas, duplica o mesmo ícone por credencial e apagar logos reescreve credenciais |
| `recordId` do ícone derivado do domínio | O servidor testaria domínios por dicionário |
| `recordId` aleatório também para fotografia e preferências | Dois dispositivos criariam dois registos; o fixo dá um só registo por CAS |
| Um novo `schema_version` do cofre | Mexe em dados autenticados de cada envelope sem necessidade; contraria o ADR-0010 |
| Fotografia partilhada como registo legível (para o titular da família ver) | Quebra o princípio «o servidor só guarda bytes opacos»; tratado à parte (avatar de família, ADR-0086) |

## Consequências

- Duas migrações de formato (servidor e Desktop) e um gate N-1 explícito antes de a fatia 1 do plano poder tocar em dados.
- O servidor passa a conhecer **quantos** ícones existem e quando são criados (não os domínios): resíduo aceite e registado no STRIDE (A16).
- A formalização do cabeçalho de capacidade passa a ser um contrato real (hoje só observado); se se provar pouco fiável, os tipos 4/5 podem chegar a clientes antigos (mitigação: a experiência N-1 e o salto de cursor).
- Mexer em `vault-format.md` e `data-model.md` só acontece **quando este ADR for aceite e implementado**; esses documentos descrevem o formato em vigor e não devem antecipar uma proposta.

## Custo se estiver errado

- **Tipos e propósitos mal escolhidos:** reverter exige outra migração versionada; os valores 14 a 16 e 4/5 ficam reservados mesmo que a funcionalidade seja retirada.
- **Cliente antigo falha o sync ao receber 4/5:** perda de disponibilidade do sync, não de dados; reduz-se com a experiência N-1 e o cabeçalho de capacidade.
- **Parser de imagem no processo do cofre (Desktop):** superfície de ataque nova (WPF/WIC); mitigada por limites, lista de formatos e recodificação, com risco residual registado (P-07: sem processo isolado na primeira versão; reavaliar após fuzzing).
- **Enchimento em degraus** esconde pouco; o tamanho do envelope continua a dar uma ordem de grandeza ao servidor. Aceite.

## Relações

[ADR-0084](ADR-0084-perfil-familia-e-logos-dos-sites-2026-11-12.md) (decisões de origem), [ADR-0086](ADR-0086-modelo-da-familia.md) (avatar de família, fora deste formato), [ADR-0087](ADR-0087-excecao-de-rede-dos-logos.md) (origem dos ícones), [ADR-0010](ADR-0010-additive-vault-security-metadata.md), [ADR-0039](ADR-0039-migracao-local-de-sync-e-outbox.md), [ADR-0076](ADR-0076-migrations-ef-sql-server-e-leases-de-upload.md), [ADR-0068](ADR-0068-decisoes-do-proprietario-g5-2026-11-11.md), [vault-format.md](../vault-format.md).

## Adenda 2026-11-24 — avatar de família: formato final

O ponto 9 (avatar de família «sem descodificar, validado por estrutura») fica substituído: o servidor **re-codifica** sempre a imagem (JPEG até 128 px e 16 384 bytes, sem metadata) com o processador partilhado do [ADR-0094](ADR-0094-fotografia-de-perfil-partilhada.md); ver [ADR-0086](ADR-0086-modelo-da-familia.md), adenda de 2026-11-24 (R-24). Nenhum formato de registo cifrado do cofre muda.
