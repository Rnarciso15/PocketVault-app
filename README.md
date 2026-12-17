# PocketVault

<img src="branding/pocketvault-primary-blue.png" width="96" alt="PocketVault logo">

PocketVault is an independent academic password manager for Windows. Its WPF desktop application stores passwords, notes and documents in an encrypted local vault. The web companion, encrypted cloud sync and browser extension are under development and validation.

> [!WARNING]
> **Use synthetic data only.** The internal security assessment found PocketVault unsuitable for real credentials. An independent external review has not yet been completed. See [the security policy](SECURITY.md) for private reporting and scope.

[Official website](https://pocketvault.pt) · [Estado e instruções em português](#estado-da-aplicação-académica)

## Components

| Component | Role and status |
|---|---|
| Desktop | Windows x64, WPF and .NET 10. Encrypted local storage, password generation, CSV import, notes and encrypted documents. |
| Web | ASP.NET Core companion with browser-side encryption and a SQL Server backend. Hosted readiness remains unvalidated. |
| Extension | Manifest V3 browser extension with local vault flows and explicit save and fill actions. Hosted sync remains unvalidated. |
| Cloud | Account and encrypted synchronization services. Hosted end-to-end operation remains unvalidated. |
| Recovery | Offline recovery kit and encrypted backups. See the [security policy](SECURITY.md) and [technical documentation](docs/architecture.md) for constraints. |

## Development and distribution

PocketVault is a free, open-source academic project: no plans, subscriptions, licences or paid features. Voluntary support is only an optional external link (Buy Me a Coffee). Windows x64 MSIX distribution through Microsoft Store is planned; no Store release is available yet.

The desktop and web services separate the domain and application layers from infrastructure and presentation. See [architecture](docs/architecture.md), the [build and test commands](#compilar-e-testar) and the [contribution policy](CONTRIBUTING.md). Project-owned code is licensed under [AGPL-3.0-only](LICENSE). Third-party notices and licences remain in force.

## Architecture

```mermaid
flowchart LR
    Desktop["Desktop · WPF"] --> App["Application use cases"]
    App --> Core["Core · vault model and contracts"]
    Storage["Infrastructure · encrypted SQLite storage"] --> Core
    Desktop -. "Encrypted sync under validation" .-> Cloud["Cloud sync service"]
    Web["Web companion"] -. "Encrypted sync under validation" .-> Cloud
```

## Desktop preview

![PocketVault Desktop notes editor with synthetic example data](marketing/assets/showcase/desktop-notes-720.webp)

This screenshot shows the Windows desktop notes editor. See the [user guide](https://pocketvault.pt/en/guide/) for the walkthrough.

## Voluntary support

[Support PocketVault on Buy Me a Coffee](https://buymeacoffee.com/pocketvault). Optional contributions help cover infrastructure, maintenance and security improvements.

## Estado da aplicação académica

| Parte | Estado |
|---|---|
| **Desktop (Windows, WPF, .NET 10)** | Cofre local cifrado em `%LOCALAPPDATA%\PocketVault`, cujos dados nunca saem do computador. A app exige **ativação online com a conta Web** (também no plano grátis; email, password e MFA no browser): sem Internet a primeira ativação fica à espera e, depois de ativada, funciona offline sem novo login. A ativação não envia dados do cofre nem a password principal ([ADR-0062](docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md), adenda). Passwords, pastas, pesquisa, gerador, importação de CSV, backups (incluindo backup completo com documentos), kit de recuperação offline, notas Markdown e documentos cifrados. |
| **Instalador Desktop** | Ainda não existe instalador da versão académica para publicação. A versão de teste `0.5.3-beta.1` é histórica e não representa esta versão. O instalador histórico não tem assinatura Authenticode; instalação, atualização e desinstalação da candidata ainda exigem validação numa máquina virtual limpa. |
| **Cofre Web** | ASP.NET Core com SQL Server e cifragem no browser. A candidata implementa registo configurável (fechado por omissão), quotas técnicas e administração; os testes usam dados sintéticos. **Não há instância pública validada** e a sincronização Desktop–Web ainda não foi comprovada num serviço alojado. |
| **Extensão de browser** | Manifest V3. A candidata suporta cofre local e guardar/preencher por ação explícita; o fluxo foi exercitado em Chrome com dados sintéticos. A sincronização com um serviço Web alojado ainda não foi validada. |
| **Modelo e apoio** | Gratuito e sem planos, licenças ou pagamentos. O apoio voluntário é uma ligação externa opcional ao [Buy Me a Coffee](https://buymeacoffee.com/pocketvault). Os limites do Cloud são quotas técnicas iguais para todas as contas. |
| **Site e Centro de Ajuda** | Site estático em [`marketing/`](marketing/) e fonte do Centro de Ajuda em [`docs/help-portal/`](docs/help-portal/README.md), ambos em português de Portugal e inglês. |
| **Aplicações móveis, Firefox, passkeys/TOTP no cofre, verificação de fugas** | Não existem; estão no backlog. |

Os detalhes, com as limitações conhecidas, estão em [`docs/estado-atual.md`](docs/estado-atual.md) e no
[`CHANGELOG.md`](CHANGELOG.md).

## Licença e utilização do código

O código próprio do PocketVault é disponibilizado sob **GNU AGPL versão 3, exclusivamente**
(`AGPL-3.0-only`); o texto integral está em [`LICENSE`](LICENSE). Copyright (c) 2026 Rodrigo Narciso;
os avisos estão em [`NOTICE`](NOTICE) e os de terceiros em [`THIRD-PARTY-NOTICES`](THIRD-PARTY-NOTICES). Componentes de terceiros,
ferramentas, imagens e marcas conservam as respetivas licenças e avisos; esta licença não
os substitui. Ver [`docs/licensing/agpl-readiness-2026-11-14.md`](docs/licensing/agpl-readiness-2026-11-14.md)
para o inventário e as verificações de distribuição ainda pendentes. Disponibilizar o código
correspondente à versão efetivamente distribuída ou hospedada faz parte da preparação da release.
A política de aceitação de contribuições externas continua em [`CONTRIBUTING.md`](CONTRIBUTING.md).

## Compilar e testar

Requisitos: Windows, SDK .NET `10.0.400` ou posterior da mesma linha (ver [`global.json`](global.json)),
PowerShell e Node.js 24 (o `dotnet build` executa `npm ci` e o Vite do cliente Web). Usa sempre o MSBuild
sequencial (`-m:1`):

```powershell
dotnet restore
dotnet build PocketVault.slnx --configuration Release -m:1
dotnet test PocketVault.slnx --configuration Release --no-build -m:1
```

A suite `PocketVault.Web.IntegrationTests` precisa de SQL Server: em Windows, define apenas para o
processo de teste `POCKETVAULT_TEST_SQLSERVER_MODE=launch-localdb` para usar uma base LocalDB
descartável (ver [`docs/testing-strategy.md`](docs/testing-strategy.md)). Os pacotes JavaScript têm
`npm test` próprio (`src/PocketVault.BrowserExtension`, `experiments/PocketVault.WebCryptoProof`,
`marketing`, `design-system`, `docs/help-portal/site`); o cliente Web corre com
`node --test tests/client/*.test.js tests/client/*.test.mjs`. Os testes usam apenas dados sintéticos.

O instalador é construído com `scripts/build-desktop-installer.ps1` (ver
[`docs/desktop-installation.md`](docs/desktop-installation.md)). O fluxo de versões e etiquetas está em
[`docs/github/release-process.md`](docs/github/release-process.md).

## Estrutura do repositório

| Pasta | Conteúdo |
|---|---|
| `src/PocketVault.Core`, `.Application`, `.Infrastructure` | Domínio, criptografia e formato do cofre; casos de uso; adaptadores (SQLite local, ficheiros, relógio, aleatoriedade) |
| `src/PocketVault.App`, `.ClipboardGuard`, `.Sync` | Aplicação Desktop WPF, proteção da área de transferência, cliente de sincronização |
| `src/PocketVault.Web`, `.Web.Application`, `.Web.Infrastructure` | Cofre Web, API, administração e persistência (EF Core / SQL Server) |
| `src/PocketVault.BrowserExtension`, `.BrowserCore` | Extensão MV3 e núcleo criptográfico de browser partilhado |
| `tests/` | Suites automatizadas (.NET e Node) |
| `tools/`, `scripts/`, `installer/` | Ferramentas de operação e de teste, scripts de build e instalador |
| `design-system/`, `branding/`, `marketing/`, `media/` | Tokens e componentes, marca, site público, material de vídeo |
| `docs/` | Arquitetura, decisões (ADR), guias e Centro de Ajuda |

As camadas dependem para dentro: `Core` ← `Application` ← `Infrastructure`/`App` no Desktop e
`Web.Application` ← `Web.Infrastructure`/`Web` na Web ([`docs/architecture.md`](docs/architecture.md)).

## Documentação

- [Visão geral](docs/overview.md), [arquitetura](docs/architecture.md) e [decisões (ADR)](docs/decisions/).
- [Formato do cofre](docs/vault-format.md), [invariantes de segurança](docs/security-invariants.md) e
  [modelo de ameaças](docs/threat-model.md).
- [Decisões de produto](docs/product.md), [estado atual](docs/estado-atual.md) e [roadmap](docs/roadmap.md).
- [Dependências](docs/dependencies.md) e [estratégia de testes](docs/testing-strategy.md).
- [Registo de alterações](CHANGELOG.md), [contribuir](CONTRIBUTING.md), [segurança](SECURITY.md) e
  [código de conduta](CODE_OF_CONDUCT.md).

Nunca coloques cofres, backups, passwords, chaves, tokens ou dumps reais no repositório, em issues
ou em pull requests.
