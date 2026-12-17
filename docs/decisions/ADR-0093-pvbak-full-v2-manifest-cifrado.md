# ADR-0093 — Manifesto cifrado no formato `.pvbak-full` v2

**Estado:** direção técnica aceite; codec, writer/restaurador externos, destino selecionado e agendamento implementados na worktree isolada e validados com testes sintéticos em 2026-11-15. Revisão independente read-only concluída; gates operacionais por destino continuam pendentes.

**Âmbito:** manifesto dos backups completos `.pvbak-full`; não altera o formato do cofre, `.pvdoc`, PVLL/PVCE, `.pvbak` rápido, sync ou extensão.

## Contexto

O `.pvbak-full` v1 grava antes dos membros um manifesto JSON em claro. Esse manifesto contém IDs do cofre e backup, data, schema, nomes e tipos dos membros, tamanhos, IDs de documentos/conteúdos e hashes SHA-256. O ficheiro leva a base SQLite e documentos `.pvdoc`; as respetivas entradas/conteúdos usam os formatos cifrados existentes, mas o container completo não é uma única cifra autenticada.

O v1 permite até 8 MiB de manifesto e 10 001 membros. `CryptoEnvelopeCodec` limita cada ciphertext a 1 MiB. A restauração v1 lê o manifesto antes de preparar a base; só depois abre a base staged com a Master Password. `VaultAccess` expõe a VEK depois do unlock. `EnvelopePurpose.BackupMetadata` já existe, sem estar usado pelo writer.

O proprietário escolheu cifrar o manifesto para os backups externos e, nesta conversa, selecionou a abordagem “cifrar só o manifesto”, com a VEK e os envelopes AES-GCM existentes por blocos. Não pediu cifra integral do container.

## Decisão

### Formato v2

1. O v2 cifra o JSON completo do manifesto em blocos independentes de até `DocumentPolicy.ChunkSize` (1 MiB), usando `ICryptoService`/AES-256-GCM e `CryptoEnvelopeCodec`. O tamanho máximo atual de 8 MiB resulta em, no máximo, oito blocos. Nenhuma primitiva, KDF ou dependência nova é introduzida.
2. Cada envelope usa `EnvelopePurpose.BackupMetadata`, `KeyId = VaultKeyId`, `SchemaVersion` e `VaultId` do cofre, e `RecordId = BackupId`. A chave é a VEK pertencente ao `VaultAccess` da sessão desbloqueada. O contexto só é usado depois de o cofre ser aberto; não se cifra com a Master Password nem se persiste uma nova chave.
3. A AAD adicional é uma codificação binária canónica, versionada e com ordem fixa: etiqueta ASCII `PVBAKFULL/v2/manifest`, `BackupId` em GUID big-endian, índice do bloco, número total de blocos e comprimento total do JSON, com inteiros big-endian. A AAD do envelope acrescenta Purpose, algoritmo, Key ID, schema e Vault ID pelo codec existente. Assim, um bloco movido, repetido, removido, trocado entre backups ou apresentado sob outro contexto falha na autenticação ou nas verificações de enquadramento.
4. O preâmbulo v2 tem 44 bytes e ordem fixa: `PVBAKFULL\0` (10), versão (1 byte = 2), flags reservadas (1 byte = 0), `BackupId` (16 bytes, GUID big-endian), tamanho da base de dados (UInt64 little-endian), tamanho plaintext do manifesto (UInt32 little-endian) e número de blocos do manifesto (UInt32 little-endian). Os três limites numéricos são validados antes de alocar memória.
5. A sequência v2 é: preâmbulo; bytes da base de dados; número declarado de envelopes de manifesto, cada qual precedido por comprimento UInt32 little-endian; membros `.pvdoc` na ordem autenticada do manifesto, cada um precedido pelo comprimento UInt64 little-endian. O manifesto autenticado declara a base como primeiro membro e a sua versão interna é 2. Tamanhos e contagem exterior têm de coincidir com os valores autenticados.
6. A escrita v2 mantém a semântica atual de snapshot e hash à passagem. O writer grava uma versão placeholder do manifesto com hashes de tamanho fixo, escreve os membros e recolhe os respetivos SHA-256, depois recifra e reescreve os blocos do manifesto no mesmo comprimento antes de verificar e promover o ficheiro temporário. A substituição dos envelopes usa nonces novos gerados por `AesGcmCryptoService`. Os buffers plaintext do manifesto/bloco são limpos em `finally`.
7. A restauração v2 valida limites e cabeçalho, prepara primeiro a base staged, obtém uma `VaultAccess` através da credencial legítima usada no fluxo e autentica/interpreta o manifesto antes de preparar os documentos. No fluxo normal, `VaultService.OpenAsync` usa a Master Password; na validação de recovery kit, usa a VEK já validada pelo `RecoveryKitMigrationService`. Ambos conferem `BackupId`, Vault ID, Key ID, schema, comprimento e hash da base, hashes/tamanhos dos membros e a integridade profunda que já precede qualquer promoção. Erro, password/chave errada, autenticação falhada, truncagem ou cancelamento descarta a preparação e não promove dados.

### Compatibilidade e rollout

- O leitor conserva suporte a v1. Backups históricos não são reescritos nem apagados; o restauro v1 continua a usar o parser atual.
- Depois da implementação e gates, a criação para destino explicitamente escolhido pelo utilizador produz `.pvbak-full` v2. Os backups completos internos atuais em `AppDataVaultPaths` continuam em v1; estender v2 a esses destinos exige decisão própria. A seleção explícita do tipo de destino, e não uma comparação heurística de caminhos, escolhe o formato.
- O backup pré-atualização exigido antes da ativação do writer v2 é criado e verificado com a versão corrente. Os dados do cofre preservam a cifragem existente; o manifesto v1 continua em claro e essa cópia não deve ser descrita como confidencialidade integral de metadata nem colocada num destino externo.
- Nenhum backup externo manual ou automático é escrito em v1 depois da decisão do proprietário. O caminho de código v2 e o restore foram implementados e validados localmente; a declaração de suporte operacional continua dependente da cópia pré-atualização e do ensaio de promoção no destino físico. Backups históricos v1 permanecem restauráveis, mas a sua metadata não é retroativamente cifrada.
- Não há migração in-place dos ficheiros existentes nem alteração de schema do cofre. Se a implementação futura alterar persistência, limites, contexto autenticado ou representação descrita aqui, exige revisão deste ADR, testes de compatibilidade e nova versão de formato; não se reinterpretam bytes v1.

## Alternativas consideradas

- **Cifrar apenas o manifesto v2 por envelopes AES-GCM da VEK — escolhido.** Satisfaz a escolha do proprietário, reutiliza os limites criptográficos e o padrão de blocos já usados por `.pvdoc`, e permite validar/abrir a base existente antes de decifrar o índice.
- **Cifrar todo o container com um envelope de fluxo.** Não escolhido: excede a escolha explícita, exigiria outra camada de framing e um desenho de cifragem em fluxo para ficheiros até 64 GiB, e tornaria mais ampla a alteração ao restore.
- **Limitar o manifesto a 1 MiB para caber num envelope.** Rejeitado: reduziria o limite suportado atual de 8 MiB/10 001 membros e não satisfaz a compatibilidade pedida.
- **Password de backup independente.** Rejeitada nesta decisão: cria uma credencial/UX de recuperação adicional não escolhida pelo proprietário e uma derivação/chave nova.

## Limites de confidencialidade

Os valores cifrados são os da cópia do manifesto v2: data do backup, schema, nomes/tipos, IDs de documento/conteúdo, hashes e lista de membros. Cópias equivalentes fora do manifesto podem continuar visíveis. O preâmbulo expõe o Backup ID, tamanho da base, tamanho do JSON e número de blocos. O ficheiro também expõe o seu tamanho total, tamanhos/contagem dos documentos nos respetivos enquadramentos e metadados internos já expostos pelos formatos existentes: o SQLite revela schema, linhas/revisões e IDs opacos; os envelopes `.pvdoc` expõem Vault ID e Content ID no contexto PVLT. Esta decisão não esconde esses valores, não cifra o container inteiro, não prova integridade do sistema de ficheiros e não fornece defesa anti-rollback contra a substituição do backup inteiro por uma cópia antiga válida.

Os hashes dos membros ficam dentro do manifesto autenticado, pelo que a alteração isolada de um membro é detetada. A restauração só promove depois da validação existente. Erros não devem expor JSON, nomes ou conteúdo em logs/exceções.

## Impacto no código e testes necessários

Pontos a alterar para concluir a implementação:

- `PvBakFullFormat`: despacho v1/v2, framing com limites prévios, serialização/encriptação em blocos, autenticação da AAD e compatibilidade de leitura;
- `FullBackupService`/`FullBackupWriter` e o writer de destino escolhido pelo utilizador: manter v1 interno; v2 externo, key de sessão, placeholder/rewrite de comprimento fixo, verificação autenticada do v2 e retenção segura;
- `VaultRestoreService`, `VaultRestoreSession` e `VaultRestoreCoordinator`: staged database → obter `VaultAccess` (Master Password ou recovery kit) → decifrar manifesto → staged documents; manter barreira antes da promoção e aceitar o caminho escolhido explicitamente;
- testes unitários de codec e integração `FullBackupRestoreTests`/`RestoreIntegrityTests`, incluindo qualquer fixture de backup persistida.

Antes de disponibilizar escrita v2, validar com dados sintéticos:

1. roundtrip v2 vazio, com documentos e no limite de 8 MiB; blocos 1 MiB, último parcial e limites antes de alocação;
2. v1 legado continua a restaurar e writer v2 restaura numa instalação limpa;
3. password errada, envelope/manifesto alterado, contexto errado, Backup ID/índice/blocos duplicados/reordenados, truncagem, comprimento divergente, membro/hash alterado e bytes extra são recusados sem promoção;
4. cancelamento/falha de escrita limpa preparação e temporários; `VaultAccess` revogado impede continuar com a chave;
5. restauro por Master Password e validação/restauro por recovery kit; restauro profundo e preservação do cofre ativo mantêm os gates atuais;
6. cobertura de format-version e limites sem chamar APIs externas nem usar cofres reais.

O gate operacional também exige backup pré-atualização validado, escrita em temporário no destino, promoção confirmada no sistema de ficheiros alvo e atualização de `docs/vault-format.md`. OneDrive, rede, USB e atomicidade de rename requerem validação da implementação no volume em questão; este ADR não os declara equivalentes.

## Baseline da fase de decisão — 2026-11-14 (histórico)

Implementação parcial do codec em `PvBakFullFormat`: preâmbulo v2 de 44 bytes, validação dos limites antes de alocar buffers guiados pelo ficheiro, framing de envelopes AES-GCM por blocos, AAD canónica conforme esta ADR, verificação do contexto após autenticação, limpeza dos buffers plaintext, reescrita de comprimento fixo com envelopes recifrados e leitor/escritor v1 preservados. O teste sintético `PvBakFullFormatTests` passou **51/51** em Release com `-m:1`. Estes testes não cobrem writer externo, restore normal/recovery, promoção, integração WPF nem revisão de segurança. A escrita externa permanece indisponível.

Validação read-only da estrutura e dos limites no código, mais testes sintéticos já existentes:

- `dotnet test tests/PocketVault.UnitTests/PocketVault.UnitTests.csproj --configuration Release --filter FullyQualifiedName~PvDocFormatTests -m:1` — **36/36 aprovados**. Confirma o padrão AEAD por bloco e AAD de `.pvdoc`, não a nova serialização de manifesto.
- `dotnet test tests/PocketVault.IntegrationTests/PocketVault.IntegrationTests.csproj --configuration Release --filter "FullyQualifiedName~FullBackupRestoreTests|FullyQualifiedName~RestoreIntegrityTests" -m:1` — **62/62 aprovados**. Confirma o baseline de backup/restauro v1 e os gates de integridade, não v2.
- As duas execuções compilaram os projetos dependentes em Release com `-m:1`. Não foi executado build/test da solução inteira.

Não se afirma que a escrita/restauro externos, a cifra em produção, a promoção ou os gates operacionais passaram testes runtime. O plano de validação acima é obrigatório antes de ativar o writer v2.

## Plano faseado

O plano de implementação e os gates operacionais estão em backup externo v2 (a integração com o assistente inicial do PR #23 não entrou no `master`, ver nota de integração abaixo). A adenda de 2026-11-15 regista o estado atual.

## Adenda de implementação e validação — 2026-11-15

O código desta worktree conclui o codec e integra criação/restauro `.pvbak-full` v2 em destinos escolhidos, preservando writer interno e leitor histórico v1. O manifesto v2 é autenticado/cifrado com a VEK; o restauro preparado valida antes da promoção. O agendador agrupa alterações confirmadas por 5 minutos, mantém estado pendente sem bloquear o cofre e conserva 5 gerações verificadas.

Validação sintética local: `PvBakFullFormatTests` 51/51; filtros de restauro externo 62/62 na execução focada; suite integral final `dotnet test PocketVault.slnx --configuration Release --no-build -m:1` passou com 4.112 aprovados, 10 ignorados e zero falhas. Build Release sequencial sem avisos/erros. O destino exercitado foi diretório temporário NTFS local; isto não prova rename/promoção em USB, exFAT, rede ou OneDrive. Não foi criado backup de cofre real para satisfazer a cópia pré-atualização operacional.

Ficam pendentes o gate operacional para cada destino que se queira suportar: gerar e restaurar a cópia pré-atualização com a versão corrente e ensaiar promoção no volume de destino. A revisão independente read-only de código identificou o callback local sem limite; foi corrigido e reavaliado sem outros findings concretos. Os testes não declaram compatibilidade geral, proteção contra rollback do container completo, autenticação online operacional nem aprovação de release. Ver plano e [EVD-2026-053](../academic/evidence-index.md).

## Nota de integração — 2026-11-17

Refeito sobre o `master` a partir do PR #23 (ramo `ramo-interno`, tip `c483fdc7`). Por decisão do proprietário, o assistente inicial e a loja DPAPI da conta do `master` (ADR-0062) prevalecem: o passo de restauro externo dentro do assistente (`InitialSetupViewModel`, `IExternalBackupFilePicker`) **não** foi integrado. O botão manual, o destino externo, o agendador de 5 minutos e o restauro v2 pelo ecrã de Backups estão integrados. Este ADR foi renumerado (era ADR-0084 no PR; esse número pertence no `master` ao perfil/família/logos). A revisão de segurança desta integração conferiu: AAD canónica e ligada a `BackupId`/bloco/total/comprimento, nonces novos por `AesGcmCryptoService` em cada recifra, limites validados antes de alocar, VEK só depois de a base staged abrir, e leitor v1 preservado. Não há migração in-place nem alteração de schema do cofre; por isso o backup cifrado prévio e a migração versionada não se aplicam ao formato do cofre, apenas à regra «nunca escrever v1 em destino externo».
