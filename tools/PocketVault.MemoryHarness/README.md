# PocketVault Memory Harness

Mede onde vai a memória do Desktop do PocketVault, com a janela real. Deliberadamente
fora de `PocketVault.slnx`, como o harness de performance (por isso o CI não o compila:
ao mexer em `ShellViewModel`, `ShellDependencies` ou `CompositionRoot`, compilar à mão).

Resultados e interpretação em
[`docs/performance/memory-desktop-2026-11-12.md`](../../docs/performance/memory-desktop-2026-11-12.md)
(e, mais antigo, [`docs/memory-analysis-20260909.md`](../../docs/memory-analysis-20260909.md)).

## Como corre

O grafo de objetos vem de `CompositionRoot.Compose` (a mesma composição de `App.OnStartup`;
a App declara `InternalsVisibleTo("PocketVault.MemoryHarness")`), com a `MainWindow` real, os
dicionários de recursos de `App.xaml` e um ícone de tabuleiro. Um grafo mais pequeno
responderia a outra pergunta.

```powershell
dotnet build tools\PocketVault.MemoryHarness -c Release -m:1

# corrida completa: cria o cofre sintético, mede tudo, apaga o perfil no fim
dotnet tools\PocketVault.MemoryHarness\bin\Release\net10.0-windows\PocketVault.MemoryHarness.dll --entries 300 --cycles 10

# baseline limpa: criar o cofre custa duas derivações Argon2id, e um processo que já
# correu Argon2id não tem baseline «sem UI» limpa. Semear numa corrida, medir noutra.
... --entries 300 --cycles 1 --keep        # imprime o id do perfil
... --reuse <id> --cycles 10               # apagar a pasta do perfil à mão depois
```

| Argumento | Efeito |
|---|---|
| `--entries N` | Entradas sintéticas a criar (omissão: 300) |
| `--cycles N` | Ciclos unlock → navegar tudo → lock (omissão: 10) |
| `--keep` | Não apaga o perfil sintético no fim (imprime o id) |
| `--reuse <id>` | Reutiliza o perfil `--keep` de uma corrida anterior (id = GUID sem hífenes); implica manter |

## Garantia de perfil isolado

Antes de qualquer acesso a `AppDataVaultPaths` (o resolver lê a variável uma só vez), o harness
define `POCKETVAULT_TEST_PROFILE_ROOT` para `%TEMP%\PocketVault-TestProfiles\<GUID>` (o formato
que o próprio resolver exige) e **recusa arrancar** (código de saída 2, sem abrir nenhum cofre)
se a raiz resolvida não for exatamente essa pasta, não estiver debaixo do temp, ou estiver dentro
de `%LOCALAPPDATA%\PocketVault`. O cofre, os backups e a configuração vivem nessa pasta; no fim
é apagada (salvo `--keep`/`--reuse`), tal como a pasta temporária de abertura externa de documentos
(`%TEMP%\PocketVault-<hash>`) se foi esta corrida a criá-la.

Só usa dados sintéticos. Nunca lê um cofre real nem procura unidades removíveis. Não faz pedidos
de rede: `App.OnStartup` não corre, logo não há verificação de atualizações nem sincronização.
Não imprime campos de entradas, passwords, nem conteúdo cifrado.

## Limites

- Não executa `App.OnStartup`: sem atualizações, `SingleInstanceGuard`, temporizador de bloqueio
  automático, reparação de integração Windows nem ponte de diagnóstico. O ícone do tabuleiro é
  recriado no harness; os recursos de `App.xaml` são repetidos à mão (têm de acompanhar o ficheiro).
- **Já não conta derivações Argon2id** (o antigo `CountingKeyDerivation`): `CompositionRoot.Compose`
  não aceita outro `IKeyDerivationService`, e mudar o produto para o permitir não era objetivo.
- O pico de memória durante a derivação **não** é amostrado; só o antes e o depois.
- As coleções forçadas — incluindo compactação da LOH — são um **instrumento de medição** e
  existem só aqui. Nenhuma delas é sugerida para a aplicação.
- O caminho do worktree pode ser longo; os dados do harness ficam em `%TEMP%`, curto, de propósito.
