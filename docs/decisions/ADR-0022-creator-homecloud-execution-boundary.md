# ADR-0022 — Fronteira de execução do HomeCloud

**Estado:** Aceite — 2026-09-17. Superada pelo [ADR-0037](ADR-0037-desktop-instalado-sem-creator.md)
(2026-09-30): o Creator foi removido por inteiro — mantida como história.
**Relacionada:** ADR-0021 (diagnóstico HomeCloud só de leitura)

## Contexto

Os passos 1–3 da ADR-0021 deram ao Creator a capacidade de observar um servidor Windows e de
produzir um `HostingPlan` em simulação. Antes de qualquer alteração real (instalar o IIS, criar um
site, …) é preciso uma fronteira que torne essas alterações explícitas, verificáveis e seguras. Esta
ADR define essa fronteira. **Não introduz nenhuma alteração real ao Windows.**

## Decisões

### 1. Probe → Planner → Execution Plan → Executor

- As sondas (Infrastructure) só leem. O `HostingPlanner` (Application, namespace de planeamento) só
  descreve. Nenhum dos dois conhece a execução — testes arquiteturais inspecionam o IL.
- `ExecutionPlanBuilder.Build(HostingPlan, HostingPlanOptions)` traduz as alterações já previstas
  num `ExecutionPlan` imutável (construtor interno): recusa planos com bloqueios, alterações
  repetidas e ciclos; ordena por dependências; acrescenta a verificação final.
- `HostingExecutor` percorre esse plano e nada mais. Não decide o que instalar. Recusa, antes de
  tocar em qualquer coisa, um plano com operações sem handler, e recusa executar uma operação que
  não pertença ao plano.
- A execução vive em `Application.HomeCloud.Execution`; o namespace de planeamento mantém as regras
  do passo 1 (só `ReadAsync`, sem verbos de escrita).

### 2. Modelo de operações

- `HostingOperationKind` — enum fechado com valores numéricos estáveis e nomes estáveis
  (`homecloud.install-iis`, …). Nada é escolhido por texto.
- `OperationDefinition` (catálogo estático): título, categoria, motivo (no plano), se requer
  administrador, se altera o sistema, automático/manual, interrompível ou não, rollback, política de
  repetição, pré-condições (dependências) e resultado esperado.
- `OperationStatus`: `Planned → Checking → (AlreadySatisfied | Applying → Verifying → Succeeded|Failed)`,
  e `Cancelled`/`Blocked`. O diagnóstico não é um estado de operação: é um `ServerCheck`.
- Operações manuais (instalar o Hosting Bundle, iniciar sessão no Tailscale, certificado, …) nunca
  são aplicadas: o executor só verifica se já estão feitas; se não, ficam `Blocked` com
  `RequiresManualAction`.

### 3. Idempotência — Check → Apply → Verify

- Check satisfeito → `AlreadySatisfied`, sem Apply.
- Check desconhecido → `Failed`; nunca se aplica com base num desconhecido.
- `IHostingOperationHandler.ApplyAsync` exige um `ApplyPermit` que só o executor cria, depois de um
  Check `NotSatisfied`, e que revoga quando o Apply termina.
- Apply concluído (mesmo com exit code 0) só é `Succeeded` depois de o Verify ler o estado real; se
  não confirmar, `Failed` (`VerificationFailed`/`VerificationInconclusive`).
- Uma segunda execução do mesmo plano numa máquina já configurada converge para `AlreadySatisfied`.

### 4. Elevação

- O Creator continua a arrancar sem administrador e nunca é elevado por inteiro.
- Uma operação que requer administrador, num processo sem elevação (ou com elevação desconhecida),
  só pode ser aplicada por `IElevationGateway`: no futuro, um processo auxiliar elevado pelo UAC do
  Windows (sem o contornar), que recebe um `ElevatedOperationRequest` tipado — identificadores e
  `OperationParameters`, sem campos para credenciais ou texto livre — por um canal local, nunca por
  argumentos de linha de comandos. Credenciais nunca são pedidas nem guardadas.
- O Verify corre sempre no processo normal: terminar bem no processo elevado não conclui nada.
- **Nesta versão** a única implementação é `UnavailableElevationGateway`, que falha com
  `ElevationUnavailable` sem pedir UAC, sem iniciar processos e sem tocar no sistema.

### 5. Cancelamento

- Antes de uma operação começar: `Cancelled` de imediato, sem Check.
- Durante o Check (leitura): `Cancelled`.
- O Apply recebe `ApplyCancellation`, cujo `Token` só dispara em pontos seguros. Operações
  `NonInterruptible` (instaladores, commits de configuração) correm inteiras dentro de uma secção
  não interrompível; um handler pode ainda marcar só a sua parte crítica com `NonInterruptible()`.
- Um pedido durante uma secção não interrompível significa: **terminar esta operação de forma
  segura, verificá-la, e não iniciar a seguinte** (`CancellationDeferred = true`). Nenhum processo é
  terminado a meio por causa de um `CancellationToken`.

### 6. Dependências e falhas

- As dependências vêm do catálogo e só contam as presentes no plano. A verificação final depende de
  todas.
- Se uma dependência não ficou concluída, a operação fica `Blocked` (`DependencyNotCompleted`), com
  `BlockedBy` (a dependência direta) e `RootCause` (a causa original). O relatório expõe
  `RootCauses` — as falhas e os passos manuais — separadas das consequências.

### 7. Repetições e rollback

- Repetição automática só para falhas declaradas transitórias pelo handler, até ao máximo da
  definição, sempre voltando ao Check. `ExecuteOperationAsync` permite repetir uma operação do plano
  isoladamente; as dependências são só verificadas.
- Rollback declarado por tipo: `None`, `Automatic` (só o que o Creator criou: pasta, pool, site,
  binding) ou `Manual`. Instalações (IIS, Hosting Bundle, Tailscale) nunca são desfeitas
  automaticamente — outras aplicações podem já depender delas. Nesta versão não há mecanismo de
  rollback; só a declaração.

### 8. Progresso

`IProgress<ExecutionProgress>` (BCL, sem WPF): primeiro a lista inteira em `Planned`, depois cada
transição, com operação N/total e grupo N/total (IIS, Hosting Bundle, Tailscale, HomeCloud, Site
IIS, Verificação). Sem polling.

### 9. Auditoria

`ExecutionAuditEntry` por operação: plano, operação, estado, tipo de erro, bloqueio/causa,
tentativas, exit code, versão detetada (`SanitizedVersion`, só forma de versão), cancelamento
diferido e tempos. **Não tem nenhum campo de texto**: por contrato não cabem palavras-passe, auth
keys, cookies, tokens, URLs de autenticação, stdout/stderr, argumentos ou dados pessoais. Mensagens de
exceções nunca são guardadas. Uma falha a registar não muda o resultado.

### 10. Garantias por testes

Testes arquiteturais (IL) impedem: planeador a chegar à execução ou à infraestrutura; sondas a
chegar à execução; Apply, autorizações e cancelamentos criados fora do executor; operações por nome
(`Enum.Parse`, reflexão, métodos públicos com texto); comandos fora do catálogo; `ProcessStartInfo`
fora do leitor de comandos ou com shell; verbos como `runas`; leitura de PATH/ambiente; literais
cmd/PowerShell; implementações de elevação além do gateway desta versão; campos para segredos no que
atravessa a fronteira. As proteções foram validadas com mutações deliberadas.

## Limitações conhecidas

- ~~Um `HostingPlan` bloqueado não gera plano de execução~~ — resolvido no passo 5 (bloqueios tipados).
- ~~A verificação final é só um contrato~~ — implementada no passo 5 (`HostingGoalVerification`).
- O transporte do processo auxiliar elevado (canal, ACL, arranque via UAC) continua por decidir; o
  passo 5 fechou só as mensagens e a sua validação.

## Consequências

- Nenhuma alteração ao Windows é possível nesta versão: não há handlers reais e o gateway não eleva.
- O fluxo Portátil/USB não muda; as baselines das superfícies Application e Infrastructure
  continuam a proteger.
- A primeira alteração real exige GO explícito.

## Passo 5 — bloqueios tipados, verificação final e protocolo de elevação (2026-09-17)

### Bloqueios tipados

`HostingPlan.Blockers` passa a ser uma lista de `HostingBlocker` (namespace de planeamento). Cada
`HostingBlockerKind` tem uma regra fixa (`HostingBlockerRules`): `Automatic`, `Manual`, `External` ou
`Unknown`, e, quando aplicável, `ResolvedBy` — uma `PlannedChangeKind`. O planeador não conhece
operações de execução; o construtor traduz pela tabela do catálogo. Um bloqueio só se cria com
`HostingBlocker.Of(kind, descrição)`: não há forma de contrariar a regra, e a descrição nunca é lida.

`HostingReadiness` passa a ser `Blocked` sempre que exista um bloqueio não automático.

| Bloqueio | ResolvedBy | Resolução |
|---|---|---|
| IisNotInstalled | InstallIis | Automatic |
| IisComponentsMissing | InstallIisComponents | Automatic |
| IisServicesNotRunning | StartIisServices | Automatic |
| TailscaleNotInstalled | InstallTailscale | Automatic |
| TailscaleServiceMissing | InstallTailscale | Automatic |
| TailscaleServiceNotRunning | StartTailscaleService | Automatic |
| HostingBundleMissing | InstallHostingBundle | Manual |
| HostingBundleNotIntegrated | RepairHostingBundle | Manual |
| TailscaleNotSignedIn | SignInToTailscale | Manual |
| CertificatePending | ProvisionCertificate | Manual |
| UnsupportedArchitecture, TailscaleWithoutAddress, PortInUse, PortReserved, InsufficientDiskSpace | — | External |
| ArchitectureUnknown, IisStateUnknown, HostingBundleStateUnknown, TailscaleStateUnknown, PortStateUnknown, DiskSpaceUnknown | — | Unknown |

Instalar o Tailscale e iniciar o seu serviço passam a ser operações automáticas (administrador; a
instalação não é interrompível e o seu rollback é manual). Iniciar sessão continua manual.

### Regras do `ExecutionPlanBuilder`

1. `Unknown` → recusa (`UnknownCondition`). Uma condição desconhecida nunca leva a uma escrita.
2. `External` → recusa (`ExternalBlocker`).
3. `Manual` → recusa (`ManualBlocker`), mesmo que a alteração manual esteja no plano.
4. `Automatic` → aceite só se a alteração resolutora estiver no plano (senão `ResolvingOperationMissing`)
   e for, no catálogo, automática e com alteração ao sistema (senão `InconsistentPlan`).
5. Plano bloqueado sem bloqueios não automáticos → `InconsistentPlan`.
6. Todos os bloqueios são avaliados; a recusa indica o motivo mais grave e os bloqueios desse motivo.

Cada `PlannedOperation` indica que bloqueios `Resolves`; o `ExecutionPlan.Goal` junta os bloqueios a
resolver e as operações cujo resultado o diagnóstico ainda não consegue observar.

**Consequência assumida:** enquanto a estratégia do certificado estiver por decidir, o
`CertificatePending` (manual) faz com que nenhum plano vindo do diagnóstico real seja executável.

### Verificação final

`HostingGoalVerification` (handler de `VerifyHosting`) volta a ler o servidor pelas sondas
(`ServerDiagnosis`), volta a planear com as mesmas opções e decide pelo estado observado:
bloqueio prometido ainda presente → `NotSatisfied`; condição desconhecida no diagnóstico ou operação
sem resultado observável → `Unknown`; só depois `Satisfied`. `Unknown` falha a verificação.
`ExecutionOutcome.Completed` exige a verificação final concluída; uma execução parcial
(`ExecuteOperationAsync`) termina, no máximo, em `NotVerified`.

### Protocolo de elevação

`ElevatedOperationRequest` (versão, correlação, plano, operação, tentativa, parâmetros tipados) e
`ElevatedOperationResponse` (versão, correlação, operação, resultado, exit code, tipo de erro,
transitório). `ElevationProtocol.ValidateRequest` recusa versão, correlação ou plano em falta,
operação inexistente ou não elevável (manual, sem alteração, sem administrador), tentativa fora de
1–5, caminho que não seja local e limpo (sem UNC, `..`, variáveis ou metacaracteres), nomes fora de
`[A-Za-z0-9 ._-]`, porta, binding fora da tailnet ou noutra porta, versão .NET e espaço inválidos.
`ValidateResponse` recusa versão, correlação ou operação diferentes, valores indefinidos e resultados
incoerentes. O executor valida o pedido antes de o enviar e a resposta ao recebê-la; qualquer violação
é `ElevationProtocolViolation`, nunca sucesso. Não há transporte, UAC nem IPC: continua a só existir o
`UnavailableElevationGateway`.

## Passo 6 — nota

A estratégia HTTPS e a observabilidade dos objetos do HomeCloud (pasta, application pool, site,
binding e certificado) têm decisão própria: ver ADR-0023. O `CertificatePending` (21) foi retirado e
não é reutilizado. A verificação final passa também a recusar objetos em que o plano mexeu e que
ficaram com outro bloqueio conhecido (`ExecutionGoal.Subjects`).

## Passo 7 — nota

A regra «o Verify corre sempre no processo normal» foi alterada pela ADR-0024: quando a propriedade
alterada só é legível com privilégios, o lado privilegiado devolve o estado observado e o executor
decide com as duas leituras. O processo elevado nunca declara sucesso.
