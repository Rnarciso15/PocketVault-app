# ADR-0024 — Verificação através da fronteira privilegiada e a pasta do HomeCloud

**Estado:** Aceite — 2026-09-17
**Relacionadas:** ADR-0022 (fronteira de execução), ADR-0023 (HTTPS e observabilidade)
**Altera:** a regra da ADR-0022 de que o Verify corre sempre no processo normal.

> **Nota de 2026-10-01 (ADR-0037):** o Creator foi removido do projeto (ADR-0037, Fase 1), incluindo o helper elevado `PocketVault.Creator.Elevated` que esta decisão descreve. Mantida como história.

## Contexto

`CreateDeploymentFolder` é a primeira operação que pode alterar o Windows. A pasta que guarda os
dados do HomeCloud tem de nascer com permissões restritivas — e essas permissões são, por definição,
ilegíveis para o processo normal do Creator. A ADR-0023 já tinha registado o mesmo problema no
`applicationHost.config` do IIS.

## Decisões

### 1. A ACL da pasta

`C:\HomeCloud\PocketVault` é criada com esta lista de controlo de acesso, e só com ela:

| Identidade | SID | Direitos | Herança | Propagação | Tipo |
|---|---|---|---|---|---|
| SYSTEM | `S-1-5-18` | `FullControl` (`0x1F01FF`) | `ContainerInherit \| ObjectInherit` (3) | `None` (0) | Allow |
| BUILTIN\Administrators | `S-1-5-32-544` | `FullControl` (`0x1F01FF`) | `ContainerInherit \| ObjectInherit` (3) | `None` (0) | Allow |

- **Herança protegida e não preservada:** `SetAccessRuleProtection(isProtected: true, preserveInheritance: false)`.
  A pasta não herda nada da pasta-mãe, e nenhuma entrada herdada é aceite.
- **Dono:** `BUILTIN\Administrators`. O processo normal não é dono e, por isso, também não pode ler
  nem reescrever as permissões.
- **Sem `Everyone` (`S-1-1-0`), sem `Authenticated Users` (`S-1-5-11`)**, e sem nenhuma entrada de
  negação.
- **Sem a identidade do application pool.** Entra quando o pool for configurado e se souber que
  direitos são mesmo precisos — decisão de outro passo.
- **Só SIDs conhecidos**, nunca nomes, que são traduzidos conforme a língua do Windows.
- A pasta-mãe (`C:\HomeCloud`) é criada, se faltar, com as permissões que herdar. A pasta protegida é
  a do HomeCloud. A ACL da pasta-mãe é uma decisão pendente.

A avaliação é pura (`DeploymentFolderAcl.Evaluate`): qualquer entrada a mais, a menos, herdada, de
negação, outro dono ou herança ativa dá `Unexpected`; sem conseguir ler dá `Unknown`.

### 2. Verificação através da fronteira privilegiada (altera a ADR-0022)

A regra passa a ser:

`Check normal → Apply elevado → Verify privilegiado só onde é estritamente necessário → confirmação do processo normal sempre que possível`

- O processo elevado **não declara sucesso**. Depois de escrever, **observa** e devolve o estado
  observado (`ElevatedObservation`: o que está no caminho e se as permissões são as previstas).
- Quem decide continua a ser o executor, no processo normal: o Verify combina o que ele próprio
  consegue ver — é uma pasta real, não é junção, é o caminho previsto — com a observação privilegiada
  desta tentativa, usada só para a propriedade que o processo normal não consegue ler.
- Se as duas leituras discordarem, ou se nenhuma conseguir confirmar, não há sucesso.
- O protocolo recusa uma resposta «concluída» sem observação (`MissingObservation`).
- **Não se enfraquece a ACL para a verificação ser possível.** Foi por isso que a regra mudou.

### 3. O helper elevado

Um executável próprio, `PocketVault.Creator.Elevated.exe`, ao lado do Creator:

- **Não é um executor privilegiado genérico.** A lista do que aceita tem uma entrada:
  `CreateDeploymentFolder`. Qualquer outra operação é recusada antes de tocar no sistema
  (`OperationNotPermitted`).
- Só entende o protocolo tipado da ADR-0022, e valida-o antes de fazer o que quer que seja.
- **Não aceita** comandos, scripts, argumentos de shell, executáveis, PowerShell, `cmd.exe`, caminhos
  em texto livre nem operações escolhidas por nome. O destino sai dos `OperationParameters`
  validados do plano.
- Manifesto com `requireAdministrator`; `WinExe`, portanto sem consola nem janela.
- Faz um pedido e termina. Não é serviço, não fica à escuta, não persiste nada.

### 4. Transporte e UAC

- O Creator normal cria um named pipe local com nome aleatório
  (`pv-homecloud-<32 hex>`, formato validado dos dois lados) e `PipeOptions.CurrentUserOnly`: o
  Windows recusa ligações de outro utilizador.
- Arranca o helper com `UseShellExecute = true` e `Verb = "runas"` — é o UAC do Windows a pedir
  autorização à pessoa. **Não é contornado.** O único argumento da linha de comandos é o nome do
  canal.
- Uma mensagem em cada sentido, em JSON dos tipos do protocolo, com dimensão máxima de 64 KiB. O
  stdout e o stderr não fazem parte do protocolo.
- **Sem credenciais**: nada é pedido, guardado ou transportado.
- Recusa no UAC → `ElevationDeclined`. Helper em falta → `ElevationUnavailable`. Sem resposta válida
  → `ElevationProtocolViolation`. Em nenhum caso há sucesso.
- O canal vive só o pedido; o gateway espera pelo fim do helper, com limite.

### 5. `Check → Apply → Verify` da pasta

- **Check** (processo normal) distingue: inexistente (única situação que autoriza criar), pasta com as
  permissões previstas (satisfeita), pasta com outras permissões, ficheiro, junção, acesso negado e
  desconhecido. Tudo o que não é «inexistente» ou «correta» dá desconhecido — e desconhecido nunca escreve.
- Uma pasta existente com outras permissões **não é corrigida**: é o bloqueio manual
  `DeploymentFolderAclMismatch` → `ReviewDeploymentFolder`.
- **Apply** (privilegiado): observa outra vez imediatamente antes de escrever (TOCTOU); se já existe
  seja o que for, aborta com `TargetChanged` sem «corrigir». Cria a pasta já com a ACL aprovada
  (`FileSystemAclExtensions.CreateDirectory`), numa só operação: a pasta nunca chega a existir com
  permissões herdadas. Não cria mais nada lá dentro.
- Um ficheiro, uma junção ou outro objeto no destino **nunca** são removidos nem substituídos.
- **Verify**: pasta real, não junção, caminho previsto, ACL exata e herança protegida.

### 6. Rollback

Automático **apenas** com prova: foi criada nesta tentativa, continua a ser uma pasta (não ficheiro
nem junção), no mesmo caminho, e está vazia. Só então é apagada, **nunca recursivamente**
(`Directory.Delete(path, recursive: false)`, fixado por teste). Sem prova — conteúdo a mais, objeto
trocado, leitura impossível — não se apaga nada e o resultado é `ManualRollbackRequired`.

### 7. Garantias por testes

- A única escrita em todo o HomeCloud é a desta pasta, e só dentro de `WindowsPrivilegedFolderOperations`;
  o `Process.Start` com `runas` só existe no lançador do UAC. Ambas verificadas por inspeção do IL.
- Concorrência: pasta, ficheiro ou junção a aparecer entre o Check e o Apply; objeto trocado antes do
  Verify; conteúdo a aparecer antes do rollback.
- Helper: só a operação da lista, pedido inválido recusado antes do handler, versão e correlação
  erradas recusadas, nada escolhido por texto, sem shell, sem persistência, sem credenciais, e
  «helper concluído» sem Verify não dá `Succeeded`.

## Consequências

- Sem elevação, o Creator continua a não conseguir ler as permissões: uma pasta existente fica
  `Unknown` e o plano não é executável enquanto isso não for resolvido por uma observação
  privilegiada. É o preço de não enfraquecer a ACL.
- O mesmo mecanismo serve o IIS no futuro: a leitura do `applicationHost.config` pode passar pela
  fronteira privilegiada, em vez de se exigir um Creator elevado por inteiro.
- O helper ainda não vai na publicação do Creator, nem é assinado. Antes de sair da máquina de
  desenvolvimento, tem de ser incluído no publish e assinado com a cadeia do Creator.

## Limitações conhecidas

- A ACL da pasta-mãe `C:\HomeCloud` não é definida nem verificada.
- Não há rollback fora da tentativa: uma pasta criada com sucesso não é removida por ninguém.
- O helper autentica a contraparte pelo canal (mesmo utilizador) e pelo protocolo, mas não verifica a
  assinatura do processo que o invocou; com assinatura do executável, esse passo torna-se possível.
