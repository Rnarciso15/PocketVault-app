# ADR-0023 — HTTPS do HomeCloud com o certificado Tailscale da máquina

**Estado:** Aceite — 2026-09-17
**Relacionadas:** ADR-0021 (diagnóstico só de leitura), ADR-0022 (fronteira de execução)

> **Nota de 2026-10-01 (ADR-0040):** a política de «só tailnet» valia para o servidor do dono. Um serviço aberto a outros utilizadores (ADR-0040, aceite) tem de ser público; a tailnet fica para a administração e para os desktops do dono.
>
> **Nota de 2026-10-01 (ADR-0037):** o Creator foi removido do projeto (ADR-0037, Fase 1), e com ele o HomeCloud do Creator que esta decisão descreve. Mantida como história. O certificado Tailscale e o IIS do G4 continuam a existir, mas já não são geridos por nenhuma aplicação do projeto: o operador faz a manutenção, com `docs/web-g4-update.md` e `docs/web-auth-deployment.md`.

## Contexto

O HomeCloud é servido pelo IIS, só na tailnet (`TailnetOnly`), em HTTPS na porta 8443, num binding
restrito ao endereço Tailscale desta máquina. Até ao passo 5 o certificado era uma decisão pendente
(`CertificatePending`), o que tornava qualquer plano real não executável. Esta ADR regista a decisão e
o modelo de observação que a suporta. **Nenhuma alteração ao Windows é introduzida.**

## Decisão

O HTTPS do HomeCloud usa o **certificado emitido pelo Tailscale para o nome `*.ts.net` da própria
máquina** (Let's Encrypt, via `tailscale cert`), mantendo `TailnetOnly` e a porta 8443.

### Porquê o certificado Tailscale

- É confiável pelos browsers e sistemas operativos sem instalar nada nos clientes.
- O nome `máquina.host.tailnet.example` só resolve dentro da tailnet (MagicDNS): o certificado não exige
  expor o servidor à Internet nem abrir portas.
- A emissão e a validação de domínio são feitas pelo Tailscale; o servidor não precisa de DNS público
  nem de desafios HTTP abertos.

### Porquê não self-signed

- Cada cliente teria de confiar manualmente no certificado, ou os utilizadores seriam treinados a
  ignorar avisos de segurança — exatamente o comportamento que um cofre de palavras-passe não pode
  encorajar.
- Não há revogação nem renovação com significado. O diagnóstico trata um certificado com o nome certo
  mas sem cadeia confiável como `Invalid`.

### Porquê não uma CA própria nesta fase

- Exigiria distribuir e proteger uma raiz em todos os dispositivos, gerir a sua chave, revogação e
  rotação — uma superfície de ataque e de operação desproporcionada para o HomeCloud.
- Uma raiz privada instalada nos clientes pode emitir para qualquer nome: um comprometimento teria
  impacto muito para além do HomeCloud.

## Relação entre nome Tailscale, certificado e IIS

1. O Tailscale reporta o nome DNS da máquina (`Self.DNSName`) e, em `CertDomains`, os nomes para os
   quais a tailnet emite certificados. Sem HTTPS ativo na tailnet (MagicDNS + HTTPS Certificates na
   consola), não há certificado possível: bloqueio **manual** `TailscaleHttpsNotEnabled`.
2. O nome esperado é o `DNSName` normalizado (minúsculas, sem ponto final), só se terminar em `.ts.net`.
3. O certificado tem de estar em `LocalMachine\My`, ter esse nome **exato** nos SAN (sem curingas nem
   nome comum), chave associada, EKU de autenticação de servidor, cadeia confiável (verificada sem
   downloads e sem revogação online) e estar dentro da validade.
4. O site `PocketVault` do IIS tem **só** um binding `https` em `endereço-Tailscale:8443:nome`, com
   `certificateHash` = impressão digital desse certificado, loja `My` e `sslFlags = 0` (binding por IP).
   Qualquer outro binding (HTTP, `*`, `0.0.0.0`, `::`, LAN, Internet, outra porta, outro endereço) é
   `SiteHasForeignBinding` — revisão **manual**.
5. O HTTP.sys tem de ter o registo SSL para `endereço-Tailscale:8443` com a mesma impressão digital.

## Renovação

- Os certificados Tailscale duram 90 dias. O diagnóstico usa uma janela de renovação de 30 dias:
  `ExpiringSoon` continua utilizável mas gera `CertificateExpiringSoon` → `ProvisionCertificate`
  (automático); `Expired` nunca é utilizável.
- Renovar significa obter um novo certificado (nova impressão digital) e atualizar o binding: o
  binding antigo passa a `HttpsBindingCertificateMismatch` → `AddHttpsBinding` (automático, porque o
  binding é o do próprio HomeCloud).
- `tailscale cert --min-validity` permite pedir um certificado com validade mínima; a Let's Encrypt
  tem limites de pedidos, por isso a política de repetição do provisionamento é curta e espaçada.

## Tratamento da chave privada

- **Diagnóstico:** nunca lê a chave. Só metadados públicos (impressão digital, nomes, validade, EKU,
  cadeia) e se o Windows associa uma chave ao certificado. Testes arquiteturais impedem acessos a chave
  privada, exportações, importações, escrita na loja e abertura da loja que não seja `ReadOnly |
  OpenExistingOnly`; os modelos não têm campos para bytes, certificados, PEM ou PFX.
- **Provisionamento (passo futuro):** a chave existe inevitavelmente fora do Creator durante a emissão.
  Ver os conflitos abaixo.

## Fronteira entre provisionamento do certificado e configuração do binding

- `ProvisionCertificate` (categoria Tailscale, automático, administrador, não interrompível, rollback
  manual) só garante um certificado válido em `LocalMachine\My`. Depende do Tailscale instalado,
  serviço a correr, sessão iniciada e HTTPS ativo na tailnet.
- `AddHttpsBinding` (categoria Site IIS) só associa o certificado já existente ao site. Depende do
  site e do certificado. O binding **nunca** é planeado sem uma estratégia de certificado válida
  (HTTPS da tailnet ativo e estado do certificado conhecido).
- Cadeia de dependências no catálogo, sem dependências artificiais:
  `Tailscale pronto → ProvisionCertificate → AddHttpsBinding` e
  `IIS → CreateApplicationPool → CreateSite → AddHttpsBinding`, com `CreateDeploymentFolder → CreateSite`.
  O application pool não depende do certificado.
- Um application pool ou site que **existe mas diverge** nunca é alterado automaticamente: o Creator
  não sabe se o criou. Resulta em `ReviewIisConfiguration` (manual).

## Observabilidade (passo 6)

| Objeto | Fonte, só leitura | Sem administrador |
|---|---|---|
| Pasta | `GetFileAttributes` (existe, pasta, ficheiro, junção) | sim |
| Application pool e site | `inetsrv\config\applicationHost.config`, XML sem DTD, com herança resolvida | **não** → `Unknown` (acesso negado) |
| Registo SSL | `HttpQueryServiceConfiguration` (HTTP.sys), consulta exata por endereço Tailscale e porta | sim |
| Certificado | `X509Store(LocalMachine\My)` `ReadOnly \| OpenExistingOnly`, só certificados `*.ts.net` | sim |
| HTTPS na tailnet | `CertDomains` de `tailscale status --json --peers=false` | sim |

A verificação final (`HostingGoalVerification`) volta a observar tudo isto e dá `Satisfied` para um
plano completo (pasta, pool, site, certificado e binding) só pelo estado observado; um objeto que
existe mas diverge dá `NotSatisfied`; o que não se consegue observar dá `Unknown`.

## Conflitos com o modelo atual — documentados, não resolvidos

Estes pontos contrariam o modelo existente e **precisam de decisão antes do provisionamento real**:

1. **A chave privada sai do Tailscale em ficheiro ou stdout.** `tailscale cert` escreve o certificado e
   a chave em PEM (`DOMAIN.crt`/`DOMAIN.key`, ou `-` para stdout). O leitor de comandos atual captura o
   stdout em memória — usá-lo com `-` poria a chave num `CommandOutput`, o que viola a regra de nunca
   transportar segredos. O provisionamento terá de correr só no processo auxiliar elevado, escrever os
   PEM numa pasta temporária com ACL restrita a SYSTEM/Administradores, importar para
   `LocalMachine\My` com chave persistida na máquina e apagar os PEM — um fluxo que ainda não existe.
2. **Importação para a loja.** O IIS/HTTP.sys só usa certificados da loja; o PEM tem de ser convertido e
   importado (e a cadeia intermédia colocada em `LocalMachine\CA`, sem o que a verificação offline dá
   `Invalid`). É uma escrita na loja que exige administrador.
3. **Renovação periódica.** Nem o Tailscale nem o IIS renovam o binding sozinhos. Sem uma tarefa
   agendada elevada (configuração persistente — ainda não prevista) ou sem o utilizador voltar a correr
   o Creator, o certificado expira. Decisão pendente: tarefa agendada vs. renovação manual assistida.
4. **Verificação da configuração do IIS exige administrador.** `applicationHost.config` só é legível
   por administradores; a ADR-0022 diz que o Verify corre no processo normal. Sem elevação, pool, site
   e binding ficam `Unknown` e a verificação final nunca dá `Satisfied`. Decisão pendente: verificação
   de leitura dentro do processo elevado, Creator elevado só para a área HomeCloud, ou aceitar
   `Unknown` até lá. Não foi inventada nenhuma solução.
5. **Transparência de certificados.** Certificados Let's Encrypt são publicados em logs públicos de
   Certificate Transparency: o nome da máquina e o nome da tailnet (`máquina.host.tailnet.example`) ficam
   públicos. Não expõe o servidor, mas é informação a comunicar ao utilizador.
6. **`tailscale cert --serve-demo`** serve na porta 443 de todas as interfaces: nunca pode ser usado.
7. **HTTPS da tailnet** é uma definição da consola do Tailscale (administrador da tailnet), fora do
   servidor: fica como passo manual.

## Limitações ainda existentes

- Sem provisionamento real, sem importação, sem escrita no IIS: tudo isto é passo futuro com GO.
- A pasta é verificada quanto à existência e tipo; as ACL da pasta ainda não estão definidas nem
  verificadas.
- Configuração partilhada do IIS (`redirection.config`) não é suportada (`Unknown`).
- `physicalPath` com variáveis de ambiente (`%SystemDrive%`) é tratado como divergente (revisão
  manual), para não expandir variáveis de ambiente.
- Bindings SNI (`sslFlags = 1`) e lojas diferentes de `My` (por exemplo `WebHosting`) são divergências.
