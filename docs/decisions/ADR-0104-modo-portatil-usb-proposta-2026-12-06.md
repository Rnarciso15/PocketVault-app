# ADR-0104 — PocketVault Portable como terceiro canal oficial

**Estado:** Aprovado em princípio pelo utilizador (2026-12-06) como terceiro canal oficial; **implementação EXPERIMENTAL no ramo, nada publicado, nada suportado** · **Data:** 2026-12-06 (revisto no mesmo dia) ·
**Relacionadas:** ADR-0003, ADR-0016 (histórica), ADR-0037 (Desktop instalado), ADR-0057 (kit), ADR-0093 (backup externo),
ADR-0101/0102 (Microsoft Store/MSIX) · **Evidência:** [portable-mode-validation-2026-12-06.md](../portable-mode-validation-2026-12-06.md)

> Numeração: 0101–0103 estão em ramos irmãos; confirmar que 0104 está livre ao integrar.

## Contexto

Decisão do utilizador: o **PocketVault Portable é o terceiro canal oficial**, independente do MSI e da Microsoft Store, com a
mesma base de código. O Desktop deixou de ser portátil no ADR-0037. A validação (Fase A) mostrou que o `.exe` arranca de uma
pasta arbitrária sem administrador, que o formato do cofre e o kit são independentes da máquina, mas que **não há maneira
suportada de pôr o cofre ao lado do `.exe`**: a invariante 6 e `AppDataVaultPaths` impõem `%LOCALAPPDATA%\PocketVault` (ou a pasta do
perfil no MSIX) e `LOCALAPPDATA` não é redirecionável (testado). A invariante 6 proíbe dados junto do executável; este canal
contraria-a **deliberadamente**, e por isso precisa de uma exceção delimitada que não toque nos outros canais.

## Decisão proposta

### 1. Arquitetura

**1.1 Um resolver, uma política injetada.** Hoje `AppDataVaultPaths` é estático e lido por ~25 classes. Propõe-se extrair a
política para um contrato mínimo `IPersistentRootPolicy` (`Root`, `LegacyRoot`, `IsRelocated`, `Channel`) com três implementações:
`InstalledRootPolicy` (MSI/Inno: `%LOCALAPPDATA%\PocketVault`), `PackagedRootPolicy` (MSIX, ADR-0102) e `PortableRootPolicy`. A raiz de
composição (`CompositionRoot`/`App.xaml.cs`) escolhe **uma** política no arranque; `AppDataVaultPaths` passa a delegar nela (fachada
estática inicializada uma vez), sem `if (portátil)` espalhado. Regras de armazenamento do MSI/MSIX **ficam byte a byte como estão**
(as suas implementações são o código atual movido, coberto pelos testes existentes de `ResolveRoot`).

**1.2 O canal decide-se por algo não forjável por um utilizador comum.** Alternativas analisadas:

| Mecanismo de decisão | Forjável por utilizador comum? | Veredicto |
|---|---|---|
| Variável de ambiente (`POCKETVAULT_PORTABLE=1`) | Sim, trivial | **Rejeitado** |
| Ficheiro marcador ao lado do `.exe` como **único** critério | Sim: criar um ficheiro vazio converte uma instalação em portátil e redireciona dados | **Rejeitado como critério único** |
| Argumento de linha de comandos | Sim (atalho editado) | Rejeitado |
| **Constante de compilação** `POCKETVAULT_PORTABLE` num perfil de publicação dedicado | Não sem recompilar/substituir o binário (um atacante com escrita na pasta já controla o `.exe` de qualquer forma) | **Escolhido** |
| Assinatura Authenticode/identidade do artefacto | Forte, mas o projeto não tem Authenticode (ADR-0092) | Complemento futuro |
| Hash do artefacto publicado (SHA-256 do ZIP e manifesto dos ficheiros) | Prova integridade do que se descarregou, não decide em runtime | Complemento (distribuição) |

Consequências: **só o binário compilado como Portable contém `PortableRootPolicy` e só ele a escolhe**; os binários MSI/MSIX/Inno são
compilados **sem** essa classe (`#if POCKETVAULT_PORTABLE`), logo nenhuma variável, marcador ou ficheiro os converte. O ramo
condicional fica **num único ponto** (a fábrica de política), não espalhado. Um teste de arquitetura/IL verifica que o assembly
dos canais não-portáteis não referencia `PortableRootPolicy`. Falha de segurança evitada: copiar o marcador para uma instalação
convencional não tem efeito.

**1.3 Raiz portátil explicitamente validada, sem letra fixa.** A raiz é `<pasta do .exe>\PocketVaultData`. O marcador
`pocketvault.portable` (texto, versão de formato, sem segredos) é **confirmação** e não decisão: o binário Portable recusa arrancar sem ele
e, com o marcador, valida: (a) caminho completo e não UNC por omissão; (b) nenhum reparse point/junction entre o `.exe` e a raiz
(generalização do `RejectReparsePoint` já usado nos perfis de teste, ADR de testes); (c) `EnsureUnderRoot` com comparação
ordinal insensível a maiúsculas; (d) sistema de ficheiros NTFS ou exFAT (FAT32 recusado para cofres/documentos); (e) volume gravável.
Nenhum ficheiro grava caminho absoluto; o ponteiro de backup externo não é persistido no modo portátil (escolha por sessão) e a
base `vault.db` não contém caminhos (testado com troca de letra).

**1.4 Sem duplicação.** As ~25 classes que chamam `AppDataVaultPaths.ResolveUnderRoot` não mudam. O que muda: a fábrica de política, a
supressão por composição de serviços indisponíveis (ver §3.2) e a UI.

### 2. Distribuição

- **ZIP x64 self-contained**, sem runtime prévio, sem administrador, sem instalador dedicado: extrair e executar. Self-contained mede
  **172 MB (285 ficheiros)**; framework-dependent mede 18 MB mas exige .NET 10 Desktop Runtime no anfitrião (não aceitável como padrão).
- **Single-file vs pasta:** manter **pasta** (ADR-0003). Single-file de uma app WPF self-contained extrai bibliotecas nativas para um
  diretório temporário do anfitrião (vestígio e superfície de ataque no `%TEMP%`) e dificulta a auditoria; **não foi medido** nesta
  ronda. Reavaliar apenas com `IncludeNativeLibrariesForSelfExtract=false` e prova de que nada é extraído.
- **Atualização manual segura:** transferir ZIP novo, verificar o SHA-256 publicado (comando documentado), fechar o PocketVault, substituir a
  pasta da aplicação **mantendo `PocketVaultData`** (a pasta de dados fica separada da pasta do programa, `app\` vs `PocketVaultData\`, para
  a substituição nunca tocar nos dados). O atualizador automático (ADR-0057 de updates) fica **desligado** no canal por assumir instalação.
  Antes de abrir um cofre com schema novo, a app já faz backup cifrado pré-migração (invariante 9).
- Authenticode e publicação **não decididos** aqui.

### 3. Segurança

**3.1 Criptografia inalterada.** Argon2id (256 MiB/3/4), AES-GCM, envelopes e PVKR não mudam; **não se reduzem parâmetros** para acelerar em
suportes lentos (invariante 4/18). Sem nova criptografia.

**3.2 Mapa completo de DPAPI e comportamento portátil sem DPAPI.** (`ProtectedData`, `CurrentUser`; inventário por pesquisa no código.)

| Local | Para quê | No portátil |
|---|---|---|
| `WindowsDpapiDesktopAccountCredentialStore` (`config\desktop-account.bin`) | ID de dispositivo + token de acesso da conta Cloud (com `ExpiresUtc`; a duração do token é definida pelo servidor, **não verificada** aqui) | **Não registado na composição.** Sem conta Cloud no portátil v1 |
| `WindowsDpapiDesktopActivationStore` (`config\desktop-activation.bin`) | Ativação do Desktop | **Não registado.** (O cofre local não exige ativação) |
| `WindowsDpapiDeviceSecretStore` (`device-secrets\*.bin`) | Segredo por cofre; **não ligado** na composição atual | Permanece desligado |
| Web (`DpapiTotpSecretProtector`, comando de administração) | Servidor | Fora do âmbito (não está no Desktop) |

Nunca se substitui DPAPI por armazenar chaves em claro nem por um cifrador caseiro. Para ter Cloud no portátil seria preciso ADR
próprio (token só em memória, novo login por sessão, nunca em disco). O cofre abre com palavra-passe mestra ou **kit**.

**3.3 Recuperação entre computadores.** O PVKR cifra a VEK com uma chave aleatória de 256 bits guardada fora do computador pelo
utilizador; não há identidade de máquina. A recuperação ponta a ponta noutro computador **não foi testada** (sem segundo equipamento).

**3.4 Sistemas de ficheiros e caminhos.** NTFS: ACLs e `FlushFileBuffers` fiáveis, aceite. exFAT: sem ACL (a proteção em disco depende só da
cifragem), aceite com aviso. **FAT32: recusado** (limite de 4 GiB por ficheiro quando os documentos/cofre crescerem, sem ACL, resiliência fraca). A
raiz rejeita reparse points e caminhos fora da raiz; nomes de ficheiros vêm de GUIDs, nunca de texto do utilizador. Não validado em
exFAT/FAT32 com SQLite.

**3.5 Integridade perante remoção inesperada.** Mantém-se `journal_mode=DELETE` + `synchronous=FULL` (sem WAL em suporte removível: o WAL
cria ficheiros companheiros, e o ADR-0102 já registou que ficheiros companheiros do SQLite se partem quando separados). O fsync efetivo
depende do controlador/política do Windows («Remoção rápida» vs «Melhor desempenho»). **Testado (processo morto, não remoção física):**
25/25 ciclos `integrity_check=ok`, sem escrita confirmada perdida, `-journal` residual 3 vezes e recuperado. **Não testado:** remoção
física, VHD removível (exige administrador, não usado), pen real (inexistente). A proposta acrescenta: arranque deteta `-journal`
residual e executa a abertura normal do SQLite (rollback) antes de qualquer outra operação, e o resultado fica registado sem dados.

**3.6 Nunca abrir silenciosamente um cofre vazio.** Hoje `IsVaultDatabaseMissing` leva ao onboarding. No portátil, a criação de um cofre
novo exige confirmação explícita e só ocorre se a pasta `PocketVaultData` **não existir de todo**. Na primeira criação grava-se um
sentinela mínimo (`vault.sentinel`, ID do cofre e hora, sem segredos). Se o sentinela existir e `data\vault.db` faltar, ou a unidade
estiver indisponível/só de leitura/cheia, mostra-se **«Cofre indisponível»** (sem onboarding, sem escrita) e oferece-se tentar de novo
ou restaurar de cópia. Teste de regressão: raiz presente sem base ⇒ nunca cria cofre novo sem ação do utilizador.

**3.7 Perda do volume com sessão aberta.** Recolocar, só neste canal, o mecanismo do ADR-0016: `WM_DEVICECHANGE` e sondagem da raiz
bloqueiam o cofre e zeram a VEK imediatamente (invariantes 15/16), sem esperar pelo *drain*. Não elimina cópias que já estejam em
memória do anfitrião nem promete evitar corrupção.

**3.8 Computadores desconhecidos.** Portabilidade não neutraliza keyloggers, malware, memória, clipboard, AV, Prefetch/MUI/Recentes.
Medido: o Windows escreveu o caminho do `.exe` em chaves MUI do `HKCU`. Documentar; não prometer «zero vestígios». Desligar no portátil:
abertura externa de documentos (decifra para `%TEMP%` do anfitrião), integração Windows (atalhos/arranque) e ClipboardGuard.

### 4. UX (para a Fase B, a desenhar com o design system)

Indicação discreta do canal (selo «Portátil» + unidade/volume na barra de estado, sem caminho completo); avisos distintos para
armazenamento indisponível, cheio, só de leitura e FAT32; ao bloquear/sair, aviso «Podes retirar a pen» só **depois** de a sessão fechar e o
SQLite libertar o ficheiro; texto sobre computadores não fiáveis; recomendação, no primeiro uso e nas Definições, de cópia cifrada
`.pvbak-full` v2 **num dispositivo independente da pen** (uma cópia na mesma pen não é cópia). Textos pt-PT, CSP estrita, acessibilidade.

### 5. Desempenho

Método (a executar só com dispositivos reais, nunca inventar): cronometrar separadamente arranque a frio, **Argon2id/CPU** (~1,0 s,
independente do suporte), abertura SQLite, latência de commit (**17 ms em NVMe medido hoje**; ≈20 ms numa pen Kingston medida em
passado, não repetida), backup, importação e CPU/memória (pico ≥256 MiB do KDF), em NVMe, USB 2.0, USB 3.x e SSD externo. Sem reduzir
parâmetros; se necessário, mitigação por menos commits (lote), não por KDF. Medido hoje: apenas NVMe (via `subst`, não USB).

### 6. Plano futuro (não executar, depende da aprovação)

Categoria «PocketVault Portable» no Centro de Ajuda (PT-PT/EN), vídeos reais, linha na tabela comparativa do site com ligação aos
artigos, ZIP + SHA-256 e verificação, tudo **só depois** de implementação e testes e **sem** afirmar suporte antes.

## Alternativas arquiteturais (resumo)

| Alternativa | Porque não |
|---|---|
| Modo por marcador/variável em todas as builds | Enfraquece a invariante 6 em MSI/MSIX; forjável |
| Redirecionar `LOCALAPPDATA` por launcher | Não funciona (testado) |
| Reutilizar `POCKETVAULT_TEST_PROFILE_ROOT` | Mecanismo de testes; fronteiras misturadas |
| Junction de `%LOCALAPPDATA%\PocketVault` para a pen | Escreve no anfitrião; cofre órfão sem a pen |
| Binário único com política escolhida por assinatura | Sem Authenticode hoje; melhor futuro |
| Framework-dependent por omissão | Exige runtime e muitas vezes administrador |
| Manter DPAPI | Segredos não abrem noutro computador |

## Riscos

Forja do canal (mitigada por compilação); perda de dados por remoção física (por validar); cópias na mesma pen; confusão com o
instalado (separar nome/selo e raízes); computador hostil; FAT32; manutenção de dois ramos de composição (limitada a uma fábrica);
sobreposição de numeração de ADRs.

## Consequências

Alteração controlada da invariante 6 («exceção do canal Portable», com remissão para este ADR); ADR-0016 volta a aplicar-se **só** a este
canal. Sem alteração de formato nem de schema: não exige migração; exige testes de política, de recusa sem marcador/com MSIX/FAT32,
de ausência de DPAPI/Registry/temporários externos, de cofre indisponível, de remoção simulada e de recuperação com o kit.

## Verificação (honesta)

**Executado:** publicação self-contained/framework-dependent; arranque sem administrador; diferença de Registry; letra trocada; 25 mortes
de processo; medições NVMe (unlock ~1 s, 17 ms/commit); redefinição de `LOCALAPPDATA` (sem efeito). **Não executado:** hardware USB,
remoção física, exFAT/FAT32, outro computador/utilizador, Prefetch/Jump Lists, single-file, kit entre computadores, desempenho USB,
suites de testes da solução.

## Não decide

Publicação, Authenticode, nome comercial, funcionalidades Cloud no portátil, implementação (aguarda aprovação).

## Implementação experimental (2026-12-06, ramo `ramo-interno`)

Escopo desta ronda: núcleo mínimo, sem publicar, sem tocar nos canais MSI/MSIX (build normal da solução: 0 erros, testes de caminhos 9/9).

| Item | Estado |
|---|---|
| Constante `POCKETVAULT_PORTABLE` por `-p:PocketVaultPortable=true` (saídas `obj-portable`/`bin-portable`) | Feito. `PortableRootPolicy` está no Core **só** no build portátil (verificado: 0 ocorrências no `PocketVault.Core.dll` normal, 1 no portátil) |
| Raiz `PocketVaultData` ao lado do `.exe`, marcador, recusa em MSIX, UNC/relativo, reparse point, só NTFS, escrita provada | Feito; 8 testes unitários (build portátil) |
| Sem DPAPI: credencial/ativação só em memória; sem atualizador/integração Windows; temporários de documentos sob a raiz portátil (não `%TEMP%`) | Feito |
| Sentinela `vault.sentinel`: cofre desaparecido ⇒ «indisponível», nunca onboarding | Feito (testado na app publicada) |
| Perda do volume: sondagem de 2 s, bloqueio e aviso | Feito; aviso observado com a base removida. **Bloqueio com sessão desbloqueada não testado** (sem automação de UI) |
| Kit de recuperação recusa gravar na mesma unidade da pen | Feito (compilado; não exercitado na UI) |
| ZIP self-contained (74,1 MB) + `.sha256` + `LEIA-ME` + `Update-PocketVaultPortable.ps1` (`scripts/portable/`) | Feito; **não publicado** |
| Atualização: SHA-256 adulterado recusado, app aberta recusada, `PocketVaultData` preservada (hash da base idêntico), ficheiros antigos removidos | Testado com cofre sintético |
| exFAT, FAT32, hardware USB, remoção física, segundo computador/VM, kit entre computadores, desempenho USB, dumps/pagefile/hibernação/Recentes | **Não executado** |

**Pretendido para o futuro (não executado):** na página de transferências do site oficial o utilizador escolhe entre **MSI, Microsoft Store e Portátil**; o portátil oferece o ZIP, o SHA-256 e as instruções de verificação do `LEIA-ME`. Só depois de os critérios de §Verificação estarem cumpridos e com aprovação explícita; o site não foi alterado.
