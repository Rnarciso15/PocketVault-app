# ADR-0021: Creator HomeCloud — área adicional, só leitura e simulação

Status: Accepted (2026-09-16). Superada pelo
[ADR-0037](ADR-0037-desktop-instalado-sem-creator.md) (2026-09-30): o Creator foi removido por
inteiro — mantida como história.

## Context

Historical note: the cited offline/portable product definition was superseded by ADR-0037. This decision remains about Creator diagnostics and does not define current product architecture.

O utilizador tem agora um servidor doméstico dedicado: Windows 11 Pro, IIS, Tailscale, ligado
24/7, acessível apenas pela sua tailnet. A intenção a prazo é que o PocketVault Creator, copiado
para esse servidor, possa também preparar, publicar e manter um PocketVault alojado ali, acessível
só através do Tailscale.

À data desta decisão, isto parecia chocar com regras de produto então vigentes, e ficou registado
antes de haver código. A direção de produto foi entretanto atualizada pela ADR-0037:

- As regras atuais de armazenamento local do Windows Client e do Creator continuam aplicáveis, mas a antiga descrição do produto como offline/portátil foi supersedida pelo ADR-0037.
- A ADR-0006 e a ADR-0009 definem o Creator como uma ferramenta que só escreve numa pen USB
  escolhida explicitamente, não deixa nada no computador e não precisa de administrador.
- `docs/future-sync-and-web.md` preserva uma proposta histórica e já não define a direção atual;
  ADR-0037 é a referência oficial para os clientes e o Server.
- À data desta decisão ainda não existia PocketVault Web; o Server/Web existe atualmente, mas esta
  ADR continua a limitar-se às funções de diagnóstico e simulação do Creator.

## Decisão

### O HomeCloud é uma área adicional do Creator

O Creator passa a ter duas áreas: **PocketVault Portátil** (tudo o que existe hoje) e
**PocketVault HomeCloud**. O HomeCloud não substitui, não reutiliza e não altera o fluxo da pen:

- o fluxo Portátil/USB mantém exatamente o comportamento atual — validação USB-only, verificação da
  distribuição assinada, staging, atualização/reparação, self-update;
- o HomeCloud tem contratos próprios (`PocketVault.Creator.Application.HomeCloud`) e não passa pelo
  `CreatorDestinationValidator` nem pelo `StagedInstallationWriter`;
- um teste de regressão fixa a superfície pública do fluxo Portátil e as dependências entre as duas
  áreas.

### Nesta fase é exclusivamente leitura e simulação (dry-run)

O HomeCloud pode **ler** o estado do computador e **descrever** um plano. Não pode escrever nada:

- não cria pastas, sites, application pools, bindings, certificados, regras de firewall nem
  serviços; não instala software; não altera o Tailscale nem a tailnet;
- não existe, nesta fase, nenhuma interface ou implementação capaz de aplicar um plano. O
  `HostingPlan` é só dados e declara-se sempre como simulação;
- ler o Registo, o estado de serviços e a saída estruturada de ferramentas locais é deteção, não
  persistência, e não conta como uso do Registo no sentido de `AGENTS.md`.

Qualquer escrita no servidor numa fase futura exige uma ADR nova e um GO explícito.

### O plano nunca propõe exposição fora da tailnet

- Acesso pretendido: **só através do Tailscale** (`TailnetOnly`).
- Binding candidato: **HTTPS na porta 8443**, e só num endereço Tailscale concreto do próprio
  servidor (IPv4 em <tailnet-ip>/10 ou IPv6 em fd7a:115c:a1e0::/48). Nunca `*`, `0.0.0.0`, `::`, um
  nome vazio ou um endereço de LAN/Internet. O tipo do binding recusa estes valores à construção;
  sem endereço Tailscale não é proposto binding nenhum.
- O certificado HTTPS é um **requisito com decisão pendente**: o plano descreve a necessidade, não
  escolhe nem cria certificados.
- A porta 8443 é uma proposta; ocupada, bloqueia o plano em vez de ser trocada em silêncio.

### Estar atrás do Tailscale não torna uma aplicação segura

O plano de alojamento não diz nada sobre o que é alojado. Uma futura aplicação Web continua a
precisar de autenticação e de um modelo de segurança próprios, e o seu desenho — incluindo a
relação com `docs/future-sync-and-web.md` — é uma decisão separada. Não se expõe o SQLite nem o
cofre atual através de uma API.

### O que o diagnóstico nunca guarda nem mostra

Palavras-passe, VEK, DeviceSecret, material de recuperação, segredos TOTP, chaves ou tokens do
Tailscale, e a lista de outros dispositivos (peers) da tailnet. Os modelos de dados do diagnóstico
não têm campos para estes valores.

## Consequências

- O Creator ganha código que só lê o sistema; as regras de portabilidade da aplicação PocketVault
  continuam iguais.
- O diagnóstico completo do IIS pode exigir administrador. Sem ele, o resultado é «desconhecido —
  requer administrador», nunca «ausente».
- Enquanto o certificado for uma decisão pendente, nenhum plano pode ser dado como pronto.

## Incrementos

1. Contratos, planeador puro e testes (sem Windows nem WPF). **Feito.**
2. Adaptadores de leitura: sistema operativo, privilégios, espaço, portas, execução de comandos
   com timeout. **Feito — ver «Passo 2» abaixo.**
3. Deteção do IIS e do ASP.NET Core Hosting Bundle. **Feito — ver «Passo 3» abaixo.**
4. Deteção do Tailscale (serviço e `status --json`, com peers ignorados). **Feito no passo 3.**
5. Área HomeCloud na interface, com resultados progressivos e plano em simulação.
6. Publicação e verificação só de leitura no servidor.

Nota sobre serviços Windows: o passo 2 usará `ServiceController` apenas se estiver disponível no
runtime já publicado. Se exigir o pacote `System.ServiceProcess.ServiceController`, o pacote não é
adicionado sem nova decisão; a alternativa mínima avaliada primeiro é `advapi32`
(`OpenSCManager`/`QueryServiceStatusEx`), no padrão de P/Invoke já usado pelo Creator.

## Passo 2 — adaptadores de leitura (2026-09-17)

Os adaptadores vivem em `PocketVault.Creator.Infrastructure/HomeCloud` e implementam as interfaces
de `PocketVault.Creator.Application/HomeCloud`. Ainda não estão ligados à interface.

- **Serviços Windows:** o `ServiceController` não faz parte do runtime do .NET 10 (só existe o
  pacote NuGet), por isso não foi usado. `WindowsServiceStateReader` usa `advapi32` com
  `SC_MANAGER_CONNECT` e `SERVICE_QUERY_STATUS` — direitos que não permitem iniciar, parar,
  configurar nem enumerar serviços. Serviço inexistente é `NotInstalled`; acesso recusado é
  `Unknown` com `AccessDenied`.
- **Comandos externos:** só os do catálogo fechado `ReadOnlyCommands` (construtor interno), por
  caminho absoluto na pasta de sistema — nunca pelo PATH, nunca por shell. Tempo limite obrigatório
  (máx. 2 min), stdin fechado, stdout/stderr lidos em paralelo com teto, e terminação da árvore de
  processos em timeout, excesso de output ou cancelamento, com espera final limitada. Nada é
  registado em log. Entrada atual: `netsh interface ipv4|ipv6 show excludedportrange protocol=tcp`.
- **Portas:** ocupada pela tabela TCP do Windows (`GetActiveTcpListeners`, sem sockets); reservada
  pelas «excluded port ranges» (Hyper-V/WSL). Uma porta reservada bloqueia o plano como uma ocupada;
  só é livre quando as leituras o confirmam.
- **Porque é desconhecido:** `ProbeIssue` (`AccessDenied`, `NotFound`, `Unavailable`, `TimedOut`,
  `InvalidOutput`, `NotSupported`, `Failed`) acompanha os factos. Nunca contém texto de exceções
  nem output de comandos.
- **Leituras síncronas do Windows** correm com tempo limite; uma leitura encravada é abandonada e
  dá «desconhecido».
- **Garantia por testes:** a inspeção do IL dos adaptadores falha perante chamadas de escrita
  (ficheiros, registo em escrita, sockets, serviços, arranque de processos fora do leitor de
  comandos); as funções nativas e os direitos de acesso estão fixados; a superfície pública da
  infraestrutura do fluxo Portátil foi fixada antes deste passo.
- `InternalsVisibleTo` para os projetos de teste, para simular falhas do Windows através das
  interfaces internas dos adaptadores.

## Passo 3 — IIS, Hosting Bundle e Tailscale (2026-09-17)

Continua só de leitura e sem administrador. Cada pré-requisito dá um resultado explícito
(`ComponentAvailability`: `Usable`, `NotInstalled`, `Partial`, `Unknown`), e o desconhecido guarda
a sua razão (`ProbeIssue`).

- **IIS** (`WindowsIisProbe`): `HKLMSOFTWAREMicrosoftInetStp` (versão) e `InetStpComponents`
  (valores DWORD), mais os serviços `W3SVC` e `WAS`. Componentes mínimos: `CoreWebEngine`, `W3SVC` e
  `ProcessModel`. Sem a chave e sem o serviço é «não instalado»; chave sem serviço, ou serviço sem
  chave, nunca é «não instalado». Não se usa DISM, `Win32_OptionalFeature` nem
  `applicationHost.config` (exigem administrador ou um pacote novo).
- **Hosting Bundle** (`WindowsHostingBundleProbe`), em três peças: o ficheiro do ANCM V2 em
  `%ProgramFiles%IISAsp.Net Core ModuleV2` (e a sua versão); a integração no IIS pelo esquema
  `inetsrvconfigschemaaspnetcore_schema_v2.xml`, que só existe se o IIS estava presente quando o
  bundle foi instalado; e os runtimes .NET e ASP.NET Core pelas pastas `shared…` na localização
  registada pelo instalador. Compatível só com as três peças e runtimes estáveis da versão pedida
  (`HostingPlanOptions.DotNetMajorVersion`, 10 por omissão).
  *Limitação:* o registo definitivo do módulo (`globalModules`) só é legível por administradores; o
  esquema é o melhor indicador sem elevação.
- **Tailscale** (`WindowsTailscaleProbe`): serviço `Tailscale` e `%ProgramFiles%Tailscale	ailscale.exe`.
  Só com o serviço a correr é executado `tailscale status --json --peers=false` (entrada nova do
  catálogo; com `--peers=false` o serviço não envia os outros dispositivos). Do JSON leem-se apenas
  `BackendState`, `Self.DNSName` e `Self.TailscaleIPs` (filtrados pelas gamas do Tailscale). Serviço
  existente sem estado da ligação lido bloqueia o plano.
- **Planeador:** novas alterações previstas `StartIisServices` e `RepairHostingBundle`; continua a
  descrever, nunca a aplicar.
- **Garantias:** a inspeção de IL passa a permitir só `File.GetAttributes` e `Directory.GetDirectories`
  (consultas); o catálogo de comandos continua fechado e testado, agora com a lista de subcomandos e
  flags do Tailscale proibidos.

## Passo 4 — fronteira de execução (2026-09-17)

A preparação da execução dos planos tem decisão própria: ver ADR-0022. Continua a não haver nenhuma
alteração real ao Windows.
