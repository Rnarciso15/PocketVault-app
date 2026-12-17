# ADR-0007: Automated releases publish an unsigned portable build

> **Adenda — instalador Desktop público, 2026-10-21:** o fluxo novo `build-desktop-installer.ps1` / `.github/workflows/release.yml` substitui para o instalador Windows a estratégia histórica de MSI + assinatura Authenticode descrita nos aditamentos anteriores. O Inno Setup instala diretamente o payload self-contained, produz SHA-256 e permanece unsigned. Publicação é um dispatch separado, manual, com aprovação e destino de binários separado; não se publica automaticamente por tag. Esta adenda aplica-se ao instalador PocketVault Desktop do site; não altera os limites da chave ECDSA Creator, nem publica dados reais ou altera gates criptográficos/produção da ADR-0044. Ver [desktop-installation.md](../desktop-installation.md) para a evidência e gates atuais.

Status: Accepted

Pushing a tag shaped `v<semver>` to the repository starts a GitHub-hosted Windows
job that restores, builds and runs the entire test suite with the sequential
MSBuild commands documented in `README.md` and `AGENTS.md`. Only if every test
passes does the job run `scripts/publish-portable.ps1`, compress the resulting
self-contained folder, and attach the archive, its SHA-256 and the publication
manifest to a GitHub Release. A failing test cannot produce a Release, and that
is a structural property of the single sequential job rather than a promise made
by a `needs:` edge between two jobs.

The tag is the only source of the version. A new optional `-Version` parameter on
the publish script threads it into the assemblies: the numeric prefix becomes
`AssemblyVersion` and `FileVersion`, which the Win32 file-version resource
requires to be numeric, while the full string including any pre-release suffix
becomes the informational version. Omitting the parameter leaves the published
command byte-for-byte identical to the documented invocation, so the manual
publish process is unchanged. The manifest deliberately gains no version field;
it is a file inventory, and a version there would invite being read as an oracle.

The default published binary is unsigned. The Creator's ECDSA P-256 release key is
non-exportable and exists only in `Cert:\CurrentUser\My` on one personal machine;
ADR-0006 and `docs/creator-release-signing.md` forbid it entering the repository,
a payload or a build environment. Rather than weaken that, the automated release
ships unsigned and the release notes say so plainly: they state that Windows
SmartScreen will warn, name the exact prompt the user will see, and give the
`Get-FileHash` command and expected digest. For a password manager, letting a
user meet an unexplained SmartScreen warning would be worse than publishing
nothing. The SHA-256 published beside the archive is the only integrity
mechanism offered, and it is described as identifying that particular artifact
rather than as a reproducibility claim, because `generatedUtc` in the manifest
and file timestamps make two builds of one tag differ.

Creator packaging and signing remain a separate manual local step. The original
workflow policy forbade certificate-store signing; the 2026-10-07 addendum below
adds a narrow Authenticode-only exception for the Desktop payload. It does not
permit accepting a private key as a repository secret, running
`tools/PocketVault.Creator.ReleaseTool`, or publishing a `distribution\PocketVault`
payload through this workflow. The Creator's ECDSA key remains outside this CI path.

The release is created with the preinstalled first-party `gh` command
authenticated by the job token, so no third-party code runs in the path that
produces or uploads the binary. The three `actions/*` steps are first-party but
are still pinned by full commit SHA, because a tag is mutable. `global.json`
pins the SDK feature band so that a future SDK cannot silently change codegen or
analyzer defaults between a locally verified build and a released one.

Rejected alternatives. Uploading a signing key as a repository secret would make
GitHub a holder of the release key, which is exactly the trust the Creator design
refuses. A third-party release action would add an external maintainer to the
release path for no capability `gh` lacks. Running the tests in a separate
workflow would let a tag be created on a commit whose tests had not passed.
Keeping `windows-latest` would let the image change the WPF and GDI substrate the
render tests depend on without any commit in this repository. Dropping `-m:1` on
the runner, where the exFAT rationale does not apply, would mean CI no longer
exercises the commands the documentation tells a contributor to run, and would
remove the serialization that bounds concurrent 256 MiB Argon2id allocations.

## Atualização (ADR-0037, 2026-09-30): o Creator desaparece, a decisão de base fica

`PocketVault.Creator` foi removido por inteiro — não há mais nenhuma app de instalação separada,
nem `tools/PocketVault.Creator.ReleaseTool`, nem `docs/creator-release-signing.md`. O parágrafo
acima sobre "Creator packaging and signing remain a manual local step" descreve algo que já não
existe. A decisão em si — o workflow automático publica sem assinatura, pela mesma razão de sempre
(sem chave em CI) — continua exatamente igual para o instalador MSI que a substitui
([ADR-0037](ADR-0037-desktop-instalado-sem-creator.md)).
## Aditamento — Authenticode opcional com runner controlado — 2026-10-07

O default continua unsigned até existir certificado e runner seguros. O workflow pode agora
assinar os binários PE `PocketVault.*` antes de criar o manifesto e o ZIP, mas só quando estão
configuradas as variáveis `AUTHENTICODE_PUBLISHER_THUMBPRINT` e
`AUTHENTICODE_TIMESTAMP_SERVER`, e o runner tem o certificado válido com chave privada em
`CurrentUser\My`. `POCKETVAULT_RELEASE_RUNNER_LABEL` permite selecionar um runner Windows
controlado; se não estiver definido, continua a usar `windows-2025`. A chave privada não é
transportada como secret nem sai do armazenamento do runner. O pedido de timestamp é HTTPS e
tem de produzir uma assinatura com `TimeStamperCertificate` validável.

O workflow valida todas as assinaturas PE, exige o pin exato do publicador para os binários
PocketVault e falha perante assinatura inválida/parcial ou configuração incompleta. Dependências
de terceiros podem manter assinaturas próprias válidas. Sem pin, só é aceite o modo explicitamente
unsigned, que continua assinalado nas notas da Release. A preparação não significa que exista um
certificado, que a assinatura tenha sido testada numa Release, ou que a assinatura de código esteja
ativa. O signing ECDSA do Creator mantém a sua chave e processo próprios.


## Aditamento — gate explícito para Release pública — 2026-10-15

A política de publicação automática por tag e de Release unsigned fica substituída. Push de uma tag `v*` apenas executa restore/build/teste, prepara o pacote e conserva os artefactos de CI por sete dias; não recebe permissão `contents: write` nem cria uma GitHub Release.

A publicação pública exige `workflow_dispatch` iniciado na branch default protegida, `version` correspondente à tag `v<versão>`, `publishRelease=true`, variável de repositório `POCKETVAULT_RELEASE_APPROVED=true` e resultado Authenticode `signed`, validado pelo thumbprint de publicador configurado. O aditamento posterior «ref confiável para dispatch» esclarece que a própria tag não pode ser a referência do dispatch: o YAML de assinatura e publicação tem de vir da branch default. Um job separado e dependente do build recebe `contents: write`; a preparação tem apenas `contents: read`. Sem qualquer condição, a Release não é criada. O proprietário aprovou esta alteração em 2026-10-15. Nenhuma publicação foi executada ao aplicar o aditamento.

A assinatura exige certificado instalado no `CurrentUser\My` do runner controlado e as variáveis de thumbprint/timestamp descritas acima; nenhuma chave privada é armazenada no repositório. A criação da Release anexa os artefactos do job já testado, sem recompilar.

As notas identificam persistência Desktop em `%LOCALAPPDATA%\PocketVault` via `AppDataVaultPaths`, nunca junto do executável, conforme ADR-0037.

## Aditamento — separação do runner de assinatura — 2026-10-15

O aditamento de 2026-10-15 acima fica refinado: o job `build` corre sempre em
`windows-2025`, sem certificado, e produz um artifact unsigned. Nem push de tag nem
build/teste executam numa identidade que tenha acesso à chave Authenticode. A
assinatura acontece num job separado, apenas depois de `workflow_dispatch`,
`publishRelease=true`, `POCKETVAULT_RELEASE_APPROVED=true` e aprovação do environment
GitHub `release-signing`. Esse job não faz checkout e não executa ficheiros do
artifact; valida os hashes do manifesto, assina apenas os binários PocketVault,
valida as assinaturas, atualiza o manifesto e recria ZIP e SHA-256. A SBOM é gerada
no job de build e preservada; um ficheiro de metadata identifica o `github.sha`
validado.

Antes da assinatura e antes da publicação, o workflow resolve a tag no GitHub e
exige que aponte para o mesmo commit registado pelo build. O repositório tem de
configurar `release-signing` com reviewers obrigatórios, sem autoaprovação, e
deployments limitados a tags protegidas e imutáveis `v*`; o ruleset de tags deve
impedir atualizações/remoções não autorizadas. Estas definições são pré-requisitos
operacionais e têm de ser verificadas antes de instalar uma chave no runner. O
runner de assinatura usa uma identidade dedicada, ACL mínima e não recebe jobs de
build/teste.

## Aditamento — ref confiável para dispatch — 2026-10-15

O dispatch manual tem de ser iniciado na branch default protegida. O input
`version` identifica a tag `v<versão>`; não se executa o workflow com a própria
tag como ref, porque nesse caso o GitHub usaria o YAML guardado na tag para toda
a execução, incluindo os gates de assinatura e publicação. O job `build` resolve
primeiro a tag pela API do GitHub, depois faz checkout desse ref apenas no runner
GitHub-hosted sem chave e regista o `git rev-parse HEAD` efetivamente compilado.
Os jobs `signing` e `publish` continuam a usar o YAML confiável da branch default,
não fazem checkout do candidato e comparam a resolução remota atual da tag com o
commit registado, antes de assinar e novamente antes de publicar. Esta regra
complementa o gate aprovado: configuração do environment e proteção de tags
continuam pré-requisitos operacionais, não propriedades provadas pelo YAML.

Push de tag produz apenas o artifact unsigned de CI. O job `publish` depende do
artifact assinado e é o único com `contents: write`. A execução local dos testes
estáticos não demonstra que os reviewers, restrições do environment, regras de
tag, runner ou certificado estejam configurados; não foi executada uma Release.

O job `signing` rejeita reparse points no artifact e valida contenção dos caminhos
do manifesto antes de calcular hashes ou assinar. A validação impede junctions e
symlinks de encaminharem operações privilegiadas para fora do payload.
