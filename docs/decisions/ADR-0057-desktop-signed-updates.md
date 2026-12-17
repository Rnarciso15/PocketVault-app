# ADR-0057 — Atualizações Desktop autenticadas por manifesto assinado offline

**Estado:** Accepted · **Data:** 2026-10-22

## Contexto

O instalador Desktop é distribuído sem assinatura Authenticode. Um hash publicado no mesmo repositório identifica corrupção, mas não autentica o publicador. A aplicação precisa de validar a origem do instalador antes de o executar, mantendo o funcionamento local do cofre independente da rede.

## Decisão

- O cliente consulta apenas o manifesto público de versões estáveis no repositório `Rnarciso15/PocketVault-Downloads`.
- Exceção à invariante de Desktop autónomo: somente `PocketVault.Infrastructure.Updates` pode usar HTTPS para manifesto, assinatura e instalador públicos. Não envia dados do cofre nem implementa sync/API; Core e Application mantêm-se offline, e as regras de fronteira verificam o isolamento do adaptador.
- O manifesto v1 é JSON UTF-8, tem conjunto fechado de propriedades e inclui `schemaVersion`, `keyId`, `version`, `channel`, `architecture`, `packageUrl`, `packageLength`, `sha256` e `releaseNotes`.
- Uma assinatura destacada de 64 bytes usa ECDSA P-256, SHA-256 e codificação P1363. A assinatura cobre os bytes exatos do manifesto. O cliente verifica esses bytes antes de interpretar o JSON, tenta apenas chaves públicas compiladas no cliente e exige que `keyId` corresponda à chave que verificou a assinatura.
- `keyId` é definido como os primeiros 16 bytes de SHA-256 da chave pública SPKI, em hexadecimal minúsculo. A ferramenta de publicação usa a mesma validação estrita do cliente e confere a versão, URL exato, comprimento e SHA-256 do asset.
- A chave privada de publicação fica offline, fora do repositório e fora do CI. Não é criada nem guardada durante esta implementação. A chave pública de produção permanece ausente até o proprietário a incorporar numa alteração aprovada; sem chave fixada, nenhuma atualização é apresentada ou executada.
- O parser rejeita propriedades duplicadas ou desconhecidas, versão SemVer inválida/pré-lançamento, canal diferente de `stable`, arquitetura diferente de `win-x64`, URL fora dos hosts HTTPS aprovados, metadados acima dos limites e conteúdo fora do esquema.
- A transferência e o instalador requerem a escolha explícita «Atualizar agora». O cliente valida comprimento e SHA-256 antes do handoff, e o auxiliar volta a validar a assinatura e o pacote. Falhas de rede ou validação não bloqueiam o cofre nem iniciam processos.
- O downloader, o verificador, o handoff e a limpeza recusam diretórios/ficheiros reparse na raiz AppData, pasta `updates`, pasta de versão e assets conhecidos. Ficheiros parciais são criados em modo create-new para não seguir uma entrada preexistente.
- A versão mínima suportada para receber atualizações é a primeira versão com a chave pública fixada. Versões anteriores exigem uma instalação manual única.
- A rotação publica as chaves atual e seguinte no cliente antes de mudar a chave de assinatura. Revogação exige uma atualização do cliente; não existe mecanismo remoto de substituição de confiança.

## Consequências

- Atualizações dependem do endpoint público, mas o arranque, desbloqueio e uso local do cofre não dependem da Internet.
- A assinatura autenticada é a autoridade; o SHA-256 verifica que o asset corresponde ao manifesto autenticado.
- O repositório e o workflow de publicação nunca recebem a chave privada.
- Perder a chave privada impede publicar atualizações para clientes que confiem apenas nessa chave; comprometer a chave permite assinar pacotes maliciosos. A cerimónia e a cópia de segurança cifrada da chave são documentadas antes de uma release.
- A implementação desta ADR não publica versão, manifesto ou chave de produção. Instalação/upgrade/preservação continuam sujeitos aos ensaios numa VM descartável.

## Alternativas rejeitadas

- Confiar apenas no SHA-256 publicado junto do instalador: o canal controla ambos e não autentica o publicador.
- Guardar a chave privada em segredo de CI: aumenta a superfície de comprometimento e contraria a aprovação offline.
- Usar a chave de licença, do cofre ou do Windows: mistura fronteiras de confiança e rotação independentes.
- Fazer a atualização silenciosamente ou sem confirmação: retira ao utilizador o controlo do encerramento e da execução do instalador.

## Atualização de implementação — 2026-10-24

O helper tem de ser uma cópia single-file fora da pasta de instalação antes de o cliente principal sair. O cliente cria um evento local de readiness e só encerra depois de o helper abrir o handle do processo pai; o helper obtém e valida o caminho executável do pai enquanto mantém esse handle, aguarda a saída e usa o diretório instalado como destino Inno. Isto evita depender do helper na pasta que `CloseApplications=yes` substitui e evita escolher o destino com base no diretório temporário. O payload de publicação aplica `PublishSingleFile` e `IncludeNativeLibrariesForSelfExtract`; auxiliares órfãos são removidos com validação de caminhos no arranque seguinte.

Configuração de chave vazia é estado válido sem confiança; chave incompleta/malformada também produz key ring vazio, sem exceção de arranque. Continua a falhar fechada para atualizações: não adiciona chave nem autoriza tráfego/conteúdo sem confiança.

Validação atualizada em 2026-10-24: restore/build Release passaram (0 avisos/erros); Unit passou 1322/1322. O teste de symlink conta como PASS no xUnit, mas reporta `SKIP INTERNO` e não exerce reparse quando o runner não tem privilégio; não foi um skip contabilizado pela framework. Regressões P2/P3 passaram 22/22; testes focados de assinatura/manifesto/download/chaves passaram 18/18, com a mesma limitação explícita do teste symlink; Integration passou 354, com 4 skips opt-in de clipboard (3 min 11 s). Política de distribuição, parser, recusa de destino E2E nested-TEMP e build do servidor (0 avisos/erros, sem NuGet) passaram. A espera do helper está limitada a dez minutos, devolve falha específica e nunca mata o processo pai nem inicia Inno antes da saída natural; operações críticas não recebem cancelamento do updater. Callback de encerramento mantém a dispatcher WPF e a composição também encaminha de forma defensiva. Limpeza do helper/version directory é não recursiva e limitada a caminhos autorizados vazios. A revisão independente read-only confirmou as correções e não encontrou defeito de implementação adicional; `git diff --check` foi repetido após documentação. Sem VM, Inno, relançamento e reabertura do cofre sintético não foram executados; estado `IMPLEMENTATION VERIFIED — RELEASE BLOCKED BY E2E`.

O teste de preparação usou bytes públicos deliberadamente inválidos apenas para confirmar as transformações da cópia temporária; nenhuma chave foi criada. Get-VM está sem permissão e Sandbox não está instalada; não há VM usável. O EXE auxiliar publicado, Inno, update/relançamento e reabertura do cofre sintético não foram executados. Resultado: `IMPLEMENTATION VERIFIED — RELEASE BLOCKED BY E2E`. Feed distribuível continua GitHub e key ring vazio; nenhuma assinatura de produção, publicação ou instalação host foi feita. Ver relatório e [procedimento VM](../testing/DESKTOP_AUTO_UPDATE_VM_PROCEDURE.md).

### Resultado de hardening e gate de release — 2026-10-24

O prazo de espera do helper de 10 minutos é um limite fail-closed exclusivamente da atualização: timeout classificado, sem iniciar Inno/relançamento e sem terminar/cancelar o processo principal. O cleanup P3 é limitado a artefactos normais, vazios, canónicos e pertencentes à tentativa. Regressões Unit e Integration passaram conforme `docs/testing/DESKTOP_AUTO_UPDATE_REPORT.md`. A execução real do instalador em VM continua por validar, pelo que a implementação não recebe estado de release aprovado.
