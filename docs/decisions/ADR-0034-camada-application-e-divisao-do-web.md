# ADR-0034 — Camada Application no Desktop e divisão do Web em Application e Infrastructure

**Estado:** aceite, **implementada** (fases 0 a 5; a fase 4 fica em curso, ver abaixo) · **Data:** 2026-09-26 · **Relacionadas:** ADR-0002, ADR-0009, ADR-0025, ADR-0031, ADR-0033
**Altera:** a regra "três projetos de produção" de `docs/architecture.md` e da secção "Working agreement" do `AGENTS.md`.
**Não altera:** nenhum formato, nenhuma criptografia, nenhum esquema. Não há migração de cofre nem de base de dados.

**Nota de evolução (ADR-0037):** a fronteira de rede aqui descrita protege a implementação
Windows autónoma existente. A afirmação de que `PocketVault.Sync` será sempre o único projeto
Windows com rede não é uma regra para o produto futuro: o Windows Client aprovado será cliente
directo do Server/API. Essa integração exige definir a fronteira de transporte e rever os testes
de boundary antes de adicionar referências de rede.

## Contexto

O Desktop tem `Core` (contratos e funções puras), `Infrastructure` e `App`. Os casos de uso
(`VaultService`, `SessionVaultService`, `VaultSessionManager`, `AutoLockController`,
`CsvVaultImporter`, a lógica de `VaultRestoreService`…) vivem em `Infrastructure`, ao lado do SQLite,
do DPAPI e do Win32, quando `docs/architecture.md` diz que vivem no `Core`. O `ShellViewModel` recebe 22
parâmetros e, quando faltam, faz `new` de tipos concretos de `Infrastructure`. O `PocketVault.Web` é um
`Program.cs` decide política de cookie, segredo de arranque e bloqueios dentro de lambdas.

O `PocketVault.Creator` já estava em camadas (`Application`, `Infrastructure`, `App`) e foi o modelo (foi depois removido, ADR-0037).

## Decisão

1. **Novo projecto `PocketVault.Application`** (Desktop). Contém os casos de uso e as portas que eles
   precisam. Depende só do `Core`. Não tem SQLite, DPAPI, Win32, WPF nem `System.Net.*`.
2. **`PocketVault.Infrastructure` passa a conter só adaptadores** das portas: SQLite, AES-GCM e Argon2id,
   ficheiros do cofre, DPAPI, Win32, monitor de volume. Depende de `Application` e de `Core`.
3. **`PocketVault.App` mantém-se a raiz de composição.** É o único sítio que liga `Application` a
   `Infrastructure`. Continua **sem contentor de injecção** no Desktop: composição manual, mas numa
   classe `CompositionRoot` própria e não em `App.xaml.cs`. Os view models recebem só portas.
4. **`PocketVault.Web` divide-se** em `Web` (host, endpoints, middleware), `Web.Application` (serviços
   de conta e de autorização, portas `IAuthStore`, `ITotpStore`, `IEncryptedRecordStore`,
5. **A fronteira de rede alarga-se.** `Application` junta-se a `Core` e `Infrastructure` na lista
   de assemblies proibidos de referenciar `System.Net.*` (ADR-0031). `PocketVault.Sync` é o único adaptador Desktop
   que fala com a rede; `App` só o referencia na composição do ciclo explícito e não cria pedidos em view models. As
   camadas do Web estão fora desta regra, porque o Web é um servidor.
6. **Migração por strangler**: criar o novo, mover, apontar, apagar o velho, uma fase de cada vez, com a
   suite inteira verde no fim de cada uma. Nenhuma fase muda comportamento observável.
7. **As regras de `docs/architecture.md` que continuam**: sem repositórios por tabela, sem
   unit-of-work genérico, sem envolucros criptográficos genéricos, sem interfaces para funções puras
   determinísticas. Uma porta só existe onde há segurança, persistência, SO, tempo ou aleatoriedade.

## O que não pode mudar durante a movimentação

Invariantes de `docs/security-invariants.md`: o `VaultKey` copiado é zerado num `finally` (15); o lock
revoga e espera antes de libertar chaves (7); a perda de volume bloqueia e zera antes de qualquer
`await` (14, ADR-0016); nada derivado da chave chega à persistência através do `VaultService` (16);
caminhos persistentes a partir de `AppContext.BaseDirectory` (6). Mover um tipo de projecto não pode
alterar a ordem destas operações, e cada movimentação é verificada pelos testes de lock, de zeroing e
de perda de volume já existentes.

## Consequências

- Mais dois projectos no Desktop e dois no Web, e o custo de cada um ter de existir no `slnx`, no
  `web-package-g4.ps1` e nos testes de fronteira.
- Os namespaces dos tipos movidos mudam (`PocketVault.Infrastructure.Vaults` →
  `PocketVault.Application.Vaults`); os testes acompanham-nos.
- `docs/architecture.md`, `docs/overview.md`, `docs/dependencies.md` e o `AGENTS.md` são corrigidos na
  fase final, para descreverem o que o código faz.

## Alternativas rejeitadas

- **Tudo no `Core`:** o `Core` deixaria de ser a camada mais estável, porque passaria a conter
  orquestração que muda com cada funcionalidade.
- **Contentor de DI e MediatR no Desktop:** contraria `docs/architecture.md` e esconde o fluxo das
  operações que têm de ter ordem exacta (lock, zeroing).
- **Só reorganizar pastas:** não impede que a UI referencie `Infrastructure` nem que o host Web fale

## Estado da execução (2026-09-26)

- **Fase 4 fechada:** `VaultRestoreSession` e `VaultDocumentService` repartidos por fase e por assunto (a ordem das operações do restauro não mudou; `CompleteAsync` já chamava passos nomeados); `AppVersion` injetado pelo `ShellDependencies`; `FullBackupRestoreTests` repartido em parciais; 145 `using`s sem uso removidos; língua dos comentários fixada no `AGENTS.md` (português, identificadores em inglês). Os usos de `Application.Current` que restam estão no serviço de diálogos e no controlo de pré-visualização, que são o adaptador WPF e por isso o sítio certo.
- **Atualização 2026-10-02:** a integração Desktop → Server passou a ser composta por ação explícita em
  `CompositionRoot`; por isso `PocketVault.App` referencia `PocketVault.Sync` apenas nesse ponto. A fronteira continua
  a impedir rede em `Core`, `Application`, `Infrastructure` e view models.
