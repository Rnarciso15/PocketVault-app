# Validação do MSIX em VM Hyper-V dedicada — preparação (2026-12-06)

Estado: **scripts preparados, nada executado** (o utilizador atual não é administrador nem pertence a «Hyper-V Administrators»; `Get-VM` é negado; Windows Sandbox não instalado). Nenhum teste em VM foi feito; Submissão continua NO-GO até estes testes.

Scripts em `tools/vm/`: `01-host-check.ps1` (só leitura, sem admin), `02-create-vm.ps1` (admin), `03-guest-prepare.ps1` (dentro da VM), `04-validate-scenarios.ps1` (dentro da VM). Dados sempre sintéticos; nenhuma pasta nem área de transferência partilhada com o anfitrião; nunca tocar na instalação nem no cofre reais.

## Operações que exigem administrador / intervenção manual (lista exata)

1. **Administrador no anfitrião** (uma vez): `Enable-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-All` **só se** `01-host-check.ps1` indicar Hyper-V em falta (neste PC `vmms` já corre e o hipervisor está presente: provavelmente não é necessário) + reinício.
2. **Administrador no anfitrião:** `Add-LocalGroupMember -Group 'Hyper-V Administrators' -Member $env:USERNAME`, terminar sessão e voltar a entrar (para as sessões seguintes não precisarem de elevação).
3. **Manual (utilizador):** descarregar o ISO do Windows 11 (avaliação Enterprise ou ISO licenciado) para um caminho sem dados pessoais; confirmar ≥ 80 GB livres e ≥ 6 GB de RAM.
4. **Admin/Hyper-V Administrators:** `tools/vm/02-create-vm.ps1 -IsoPath <iso>` (VM geração 2, TPM, Secure Boot, rede NAT «Default Switch», sem integração de ficheiros).
5. **Manual na consola da VM:** instalar o Windows com **conta local** (não usar conta Microsoft pessoal); atualizar; instalar o Windows SDK (signtool + App Certification Kit) ou copiar `signtool.exe`; copiar o `.msix` e o `.sha256` para `C:\pvtest` (cópia por disco virtual/ISO, não por pasta partilhada).
6. **Admin na VM:** ativar «Instalar aplicações de qualquer origem»/modo de programador (Definições → Privacidade e segurança → Para programadores); correr `03-guest-prepare.ps1` (cria certificado de **teste** com Subject = Publisher do manifesto, confia-o em `LocalMachine\TrustedPeople`, assina uma cópia do pacote). O certificado só vale na VM e **não** substitui a assinatura da Store.
7. **Admin no anfitrião, em cada ponto crítico:** `Checkpoint-VM -VMName PocketVault-Test -SnapshotName <nome>`; restauro com `Restore-VMCheckpoint`.

## Checkpoints e cenários

| Checkpoint | Cenário (antes de o executar) | Verificação |
|---|---|---|
| `00-so-instalado` | — | VM limpa |
| `01-pronto-para-sideload` | — | cert. de teste confiado; pacote assinado |
| `02-antes-instalacao` | Instalação limpa (`-Scenario Install`) | arranca; raiz `%USERPROFILE%\PocketVault`; legado `%LOCALAPPDATA%\PocketVault` intacto (`Paths`) |
| `03-com-cofre-sintetico` | Criar cofre com credenciais sintéticas (manual) | cofre criado na raiz empacotada |
| `04-antes-update` | Atualização 0.5.4.0 → versão superior de teste (`Update`) | cofre e definições preservados |
| `05-antes-desinstalar` | Desinstalar/reinstalar (`Uninstall`, depois `Install`) | hashes dos ficheiros do cofre idênticos; reabre com a password sintética |
| `06-antes-reboot` | Reiniciar a VM | DPAPI/segredos locais continuam a abrir após o reinício |
| `07-migracao-msi` | Instalar o MSI anterior, criar cofre sintético em `%LOCALAPPDATA%\PocketVault`, depois instalar o MSIX | cópia (não movimento) para a raiz empacotada; origem inalterada (ADR-0102) |
| `08-recuperacao` | Recuperação com chave/kit sintético | cofre recuperado |
| `09-apoio-env` | `-Scenario Env` | ligação Buy Me a Coffee **não** aparece com `POCKETVAULT_SUPPORT_LINK` definida (canal MSIX) |
| `10-wack` | `-Scenario Wack` | relatório `wack-report.xml` sem falhas bloqueantes |

Resultados reais só são registados em `docs/evidence/msix-store/` depois de executados.

## Identidade do manifesto vs Partner Center

Manifesto do pacote reconstruído (0ff3270d): `Identity Name="PocketVault.PocketVault"`, `Publisher="CN=9C111DF8-935A-4990-BCCE-EEFA5BB9A6D9"`, `Version="0.5.4.0"`, `PublisherDisplayName=PocketVault`. Coincide **com `packaging/msix/partner-center-identity.json`** (valores copiados do Partner Center em 2026-12-05) e o Partner Center aceitou o pacote anterior com os mesmos valores. A reconfirmação em direto na página «Product identity» **não foi feita**: a sessão do Partner Center expirou e não inicio sessão com credenciais do utilizador; basta o utilizador abrir a página e comparar os três valores.

## Tipos de licenciamento herdados

`Core/Licensing` (`EntitlementState.LocalPremiumLifetime`, `CanCreateOrEditLocalPremium`, `CloudSubscriptionPeriod`) **não é referenciado** pelo Desktop (App, Infrastructure): zero ocorrências de Lifetime Local, Pro Cloud, PVLL nem validadores de licença nesses projetos, e o MSIX não contém texto de planos/Stripe. Continua em uso **ativo** em `Web.Application/Commercial/FreeCloudEntitlementSource` (`new EntitlementState(true, …)`, que concede a Cloud gratuita) e em cerca de 12 ficheiros de testes. Removê-lo exige alterar contratos Web e testes sem benefício para o pacote Desktop; **mantido deliberadamente**, com remoção como tarefa própria (refactor da camada de quotas Cloud), a registar no roadmap pelo responsável da integração. As 4 ocorrências de «Stripe» em `src/` são `Web/Billing`, cabeçalhos de segurança e esquema histórico SQL (não fazem parte do Desktop).

## Atualização 2026-12-06 — decisões do utilizador

**Requisitos do anfitrião (verificados, só leitura):** Windows 11 Pro; virtualização por firmware ativa e hipervisor presente; 31,2 GB de RAM; 338,7 GB livres em C:. Cumpre 6 GB RAM / 80 GB de disco da VM. **Licença do Windows da VM:** usar o ISO de avaliação Windows 11 Enterprise (90 dias, gratuito, sem chave); exige descarga manual pelo utilizador; nada foi descarregado nem instalado. Hyper-V só se confirma como utilizável após as ações de administrador acima (a lista exata mantém-se; nenhuma configuração administrativa foi alterada).

**Checkpoints oficiais (substituem a numeração anterior):** CP-00 Windows limpo (+ instalação limpa direta do MSIX a partir daqui); CP-01 MSI anterior instalado com cofre sintético; CP-02 migração MSI→MSIX; CP-03 MSIX configurado + kit de recuperação; CP-04 reinício/atualização/DPAPI (distinguir mesmo perfil vs outro perfil/PC); CP-05 desinstalação/reinstalação. Aceitação: credenciais, notas, documentos (hash do conteúdo), kit funcional, chaves, DPAPI após reinício, desinstalar sem apagar cofres, reinstalar a recuperar, WACK, e variável `POCKETVAULT_SUPPORT_LINK` sem reativar o apoio no pacote.

**Ordem:** fixar o commit candidato do ramo integrado → gerar o MSIX desse commit → testar **esse** artefacto → substituir no Partner Center só depois; mesmo artefacto testado = submetido, registando o SHA-256 em cada passo.

**Conteúdo do pacote (Segoe Fluent Icons / SNI):** o pacote 0.5.4.0 contém apenas 9 PNG, 2 XML, 1 TXT e o executável: **nenhum ficheiro de tipo de letra** (`.ttf/.otf/.ttc/.woff`) e nenhuma referência a «Segoe Fluent»/«Segoe MDL2» em `src/`. O «SNI» do Desktop é o ícone de bandeja (`System.Windows.Forms.NotifyIcon`, `App.xaml.cs`), API do sistema, sem recurso de terceiros embalado. Nada indevido no MSIX **desta versão**; repetir a verificação no pacote final (as sessões de UX podem acrescentar ícones/tipos de letra).

## Candidato fixado — 2026-12-06

Commit candidato: **`575afb9b`** (tip de `integracao-ux-2026-12-05`). MSIX gerado de um `git archive` limpo desse commit (`dotnet publish` win-x64 self-contained, `VersionPrefix=0.5.4`, `scripts/build-msix.ps1`, makeappx x64 da NuGet BuildTools 10.0.28000):

- Ficheiro: `PocketVault-0.5.4.0-x64.msix` (72 497 758 bytes; local `artifacts/release/`, ignorado pelo Git)
- **SHA-256 do MSIX: `84c23a01c16a7cfea27150b0d5eb8463459af39d8f62e9f61baaeec288675e0b`** (evidência: `docs/evidence/msix-store/2026-12-06-candidato-575afb9b-…sha256`)
- SHA-256 do executável: `804029f2ae55d521e491464fb1f1672799113e31015bc651071f662dc6acd706`
- Manifesto: `Identity Name="PocketVault.PocketVault"`, `Publisher="CN=9C111DF8-935A-4990-BCCE-EEFA5BB9A6D9"`, `Version="0.5.4.0"`, x64 — iguais a `partner-center-identity.json`.
- Conteúdo: 1 .exe, 9 PNG, 2 XML, 1 TXT; **sem ficheiros de tipo de letra**. No executável: 0 ocorrências de «Pro Cloud», «Lifetime Local», «Família»; «Segoe Fluent» aparece 6× apenas como **nome de família referenciado** (a fonte é do Windows, não embalada); 1 URL do apoio (`buymeacoffee.com/pocketvault`), oculto no canal MSIX por código.
- **Este é o artefacto a testar na VM e, só depois dos testes e da autorização final, o a submeter** (mesmo SHA-256). Qualquer novo commit no ramo integrado invalida este hash e exige rebuild.
- Não substitui o pacote do Partner Center (ainda `396ea440…1ed321a2`).

## Candidato atualizado — ramo integrado 9ec1614f

`git diff 575afb9b..9ec1614f` toca código Desktop (modo Portable: `PortableStartup`, `PortableRootPolicy`, `AppDataVaultPaths`, `CompositionRoot`, `App.xaml.cs`, `RecoveryKitFile`, `MemoryDesktopAccountStores`, `Directory.Build.props`), **sempre atrás de `#if POCKETVAULT_PORTABLE`** (só compila com `-p:PocketVaultPortable=true`), sem alterar `packaging/`. Comportamento do MSIX esperado igual, mas o binário muda (kit de recuperação e raízes) → **MSIX reconstruído do commit 9ec1614f**:

- **SHA-256 do MSIX: `77d91b938862db5d2e2f4ed4128b38876ced1ed4603704e03731ce7487ea6fc1`** (72 497 756 bytes); exe `f931f17a74043523a1b6a46d1c61969e46238af513d4dd0549820eaa8b3ebc6e`.
- Manifesto igual (Identity/Publisher/0.5.4.0 x64); 1 exe, 9 PNG, 2 XML, 1 TXT; sem tipos de letra.
- **Substitui** o hash `84c23a01…` de 575afb9b como candidato a testar. Evidência: `docs/evidence/msix-store/2026-12-06-candidato-9ec1614f-…sha256`.
