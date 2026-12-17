# Contribuir para o PocketVault

O PocketVault é um projeto de licenciatura e um gestor de passwords com a versão académica em desenvolvimento. Este guia descreve como o trabalho é feito; não promete prazos de resposta, programa de recompensas nem equipa de suporte.

> **Licença e contribuições de código.** O código próprio usa AGPL-3.0-only (ver `LICENSE`); os componentes de terceiros conservam as suas condições. A política de aceitação de código externo, incluindo DCO ou CLA, continua por definir. **Até lá, abre issues e propostas, mas não envies código externo para fundir**: pull requests de terceiros podem ser fechados sem revisão. O fluxo abaixo é o do proprietário e de quem ele convidar.

## Antes de começares

1. Lê o [`README.md`](README.md), [`docs/product.md`](docs/product.md) e [`docs/estado-atual.md`](docs/estado-atual.md). Não reabras decisões já confirmadas (marca, tema e transição para um modelo gratuito); estão registadas em [`docs/decisions/`](docs/decisions/).
2. **Só dados sintéticos.** Nunca coloques cofres, backups, passwords, chaves, tokens, cookies, dumps ou capturas com dados reais no repositório, em issues, em PRs ou em logs. Ver [`SECURITY.md`](SECURITY.md).
3. Vulnerabilidades e dúvidas de segurança **não vão para issues públicas**: segue [`SECURITY.md`](SECURITY.md) (reporte privado).
4. Participar implica cumprir o [`CODE_OF_CONDUCT.md`](CODE_OF_CONDUCT.md).

## Fluxo de trabalho: `master` + pull requests

- `master` é o **único ramo permanente**. Está sempre num estado que compila e passa os testes; não se trabalha diretamente nele.
- Cada alteração vive num **ramo temporário** criado a partir de `master`, com prefixo por tipo: `feat/…`, `fix/…`, `docs/…`, `chore/…`, `test/…`, `refactor/…`. Uma alteração por ramo.
- Abre um **pull request** para `master`, com o modelo do repositório. O PR liga a issue que resolve (`Closes #N`), descreve o que mudou, como foi testado e **o que não foi verificado**.
- A integração é **squash** por omissão: um commit por PR em `master`, com a mensagem do PR. Os ramos fundidos apagam-se. Não há ramos de longa duração nem ramos de «integração».
- Trabalho adiado não fica em ramos esquecidos: vai para uma issue com a label `estado:frozen-backlog`.
- Não reescrevas o histórico de `master` nem apagues tags ou releases já publicadas.

### Mensagens de commit

Formato `tipo(âmbito): resumo curto em português`, com `tipo` entre `feat`, `fix`, `docs`, `test`, `refactor`, `perf`, `chore`, `ci`, `build` e `style`. O corpo explica o porquê, não repete o diff. Um commit não deve conter segredos, caminhos locais nem dados pessoais.

### Issues, labels e quadro

Usa os modelos de issue (erro, funcionalidade, documentação, trabalho). Cada issue tem uma label de `tipo:`, uma ou mais de `area:`, uma prioridade `prio:P0` a `prio:P3` e, se aplicável, `estado:` (`blocked`, `needs-human-verification`, `frozen-backlog`, `rc-blocker`). A taxonomia está em [`docs/github/labels.json`](docs/github/labels.json). Enquanto as funcionalidades da versão candidata estiverem congeladas, as propostas novas entram em «Backlog congelado» e só avançam por decisão do proprietário.

## Regras do código

- Camadas: `Core` ← `Application` ← `Infrastructure`/`App` (Desktop) e `Web.Application` ← `Web.Infrastructure`/`Web`. Casos de uso em `Application`, adaptadores em `Infrastructure`. Ver [`docs/architecture.md`](docs/architecture.md).
- Criptografia, KDF, nonces, formatos e migrações só mudam com ADR, migração versionada, backup cifrado prévio e testes de compatibilidade. Não inventes criptografia nem uses `Random` para segurança (usa `RandomNumberGenerator`). As [invariantes de segurança](docs/security-invariants.md) não se enfraquecem para fazer passar um teste.
- Nunca registes nem persistas passwords mestras, campos decifrados, material de recuperação, chaves ou o conteúdo da área de transferência.
- Acesso a dados em C#/LINQ/EF Core; sem SQL manual novo fora das exceções registadas no [ADR-0066](docs/decisions/ADR-0066-persistencia-ef-core-e-linq.md).
- Dependências novas ou atualizadas: regista finalidade, ativos nativos, manutenção e segurança, licença e impacto na pasta publicada em [`docs/dependencies.md`](docs/dependencies.md). Os PR do Dependabot são propostas: não se fundem sem esta revisão.
- Comentários e documentação em português europeu; identificadores em inglês. A interface trata o utilizador por tu.
- Interface: usa os tokens do [Design System](design-system/README.md); mantém a CSP restritiva (sem `unsafe-inline` nem `unsafe-eval`, sem origens externas) e a acessibilidade.

## Validação

```powershell
dotnet restore
dotnet build PocketVault.slnx --configuration Release -m:1
dotnet test PocketVault.slnx --configuration Release --no-build -m:1
```

Usa sempre `-m:1`. A suite Web (`PocketVault.Web.IntegrationTests`) precisa de SQL Server: define `POCKETVAULT_TEST_SQLSERVER_MODE=launch-localdb` só para o processo de teste, para usar uma base LocalDB descartável ([`docs/testing-strategy.md`](docs/testing-strategy.md)). O CI do GitHub corre o resto e deixa a suite Web como passo manual opcional. Para JavaScript, corre `npm test` no projeto afetado (`src/PocketVault.BrowserExtension`, `experiments/PocketVault.WebCryptoProof`, `marketing`, `design-system`, `docs/help-portal/site`); o cliente Web corre com `node --test tests/client/*.test.js tests/client/*.test.mjs`. Escreve primeiro o teste que falha, depois a correção, e regista o que **realmente** executaste.

O workflow `CI` corre em cada PR e em cada push para `master`; o `Security checks` corre em cada push, em cada PR e semanalmente. Ambos têm de estar verdes antes de fundir. Segredos: o gitleaks verifica a árvore de trabalho (`CI`) e o histórico (`Security checks`); se uma exceção legítima for necessária (fixture sintético), acrescenta-a de forma estreita em `.gitleaks.toml`, nunca com um padrão largo.

## Pull requests

Uma alteração por PR, com documentação e ponto de retoma atualizados. Não declares sucesso sem a evidência dos comandos acima, e indica o que não foi verificado. Alterações em `.github/`, `scripts/`, `installer/`, criptografia e `SECURITY.md` pedem revisão do proprietário ([`.github/CODEOWNERS`](.github/CODEOWNERS)).

## Lançamentos

Versões e etiquetas seguem SemVer com sufixo beta; o processo, o hash SHA-256 do instalador e o aviso do Windows estão em [`docs/github/release-process.md`](docs/github/release-process.md). Nada se publica sem confirmação expressa do proprietário.
