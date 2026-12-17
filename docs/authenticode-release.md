# Assinatura Authenticode do PocketVault

O ZIP de release não tem uma assinatura Authenticode própria. A assinatura, quando ativada, protege os executáveis e DLLs `PocketVault.*`; depois dela o workflow atualiza o manifesto e recria o ZIP e SHA-256. A assinatura ECDSA do Creator é histórica: o Creator foi removido e esse mecanismo não faz parte da distribuição atual.

## Estado atual

O job de build/teste corre sempre em runner GitHub-hosted `windows-2025` e produz artefactos unsigned; não lê a configuração Authenticode nem tem acesso à chave. O workflow não cria uma Release pública sem a job de assinatura aprovada e a validação final. Assinaturas inválidas, assinatura parcial dos binários PocketVault ou uma assinatura sem publicador esperado fazem a preparação falhar. DLLs assinadas de dependências são verificadas quanto à validade da assinatura, mas não são confundidas com a identidade PocketVault.

## Preparação quando existir certificado

1. Obter um certificado de assinatura de código adequado ao Windows, com chave privada protegida fora do Git. Não exportar PFX para o repositório, para artefactos, para argumentos de processo ou para secrets de Actions.
2. Manter build/teste em `windows-2025`, sem certificado. Provisionar a chave num runner Windows dedicado e controlado, no armazenamento `CurrentUser\My` da conta de assinatura, com ACL mínima e acesso administrativo restrito. O runner de assinatura não pode executar builds, testes, checkout nem scripts provenientes do commit candidato; deve receber apenas o artifact de build e executar a lógica inline e versionada do workflow.
3. Configurar o environment GitHub `release-signing` com reviewers obrigatórios, impedir autoaprovação e restringir deployments às tags de release protegidas e imutáveis `v*`. Configurar também a proteção do ruleset de tags para impedir criação, atualização e eliminação por colaboradores não autorizados. Não executar a assinatura antes de validar estas definições no repositório.
4. Configurar `POCKETVAULT_SIGNING_RUNNER_LABEL`, `AUTHENTICODE_PUBLISHER_THUMBPRINT`, `AUTHENTICODE_TIMESTAMP_SERVER` e `POCKETVAULT_RELEASE_APPROVED=true`. A impressão digital não é um segredo. O timestamp tem de ser HTTPS; a assinatura só é aceite se o estado Authenticode final for `Valid` e o certificado corresponder exatamente à impressão digital configurada.
5. Executar `workflow_dispatch` na branch default protegida, não na tag. O input `inputs.version` identifica a tag `v<versão>`; desse modo, o YAML de build/assinatura/publicação vem da branch default. O build resolve a tag remotamente e só depois faz checkout desse ref no runner sem chave. Após o build, a job de assinatura compara novamente o commit remoto da tag com o `git rev-parse HEAD` registado, antes de assinar; a job de publicação repete a comparação antes de criar a Release. Divergências abortam o fluxo. Se o certificado estiver ausente, expirado, sem chave privada, sem EKU de assinatura de código, o timestamp não estiver configurado ou qualquer assinatura não validar, o pipeline falha.
6. O job de assinatura atualiza o manifesto após assinar os binários, volta a gerar ZIP e SHA-256 a partir do conteúdo assinado e preserva a SBOM do build. O ficheiro `*.source-commit.txt` identifica o commit validado. A SBOM não é executada nem regenerada no runner que contém a chave.

Antes de ler o manifesto ou assinar, o job rejeita roots e membros reparse (junctions/symlinks) no artifact e confirma que cada caminho resolvido permanece dentro do payload. Isto impede que um artifact candidato encaminhe a validação ou a assinatura para ficheiros fora da pasta publicada.

A publicação pública requer `workflow_dispatch` executado na branch default protegida, `version` correspondente à tag pedida, `publishRelease=true`, a variável de repositório `POCKETVAULT_RELEASE_APPROVED=true` e Authenticode `signed`. Build/teste, assinatura e publicação são jobs separados: o build compila a tag depois de a resolver, a assinatura usa o YAML da branch default, e só `publish` recebe `contents: write`. Uma tag criada por push só gera um artifact unsigned de CI. Ver o aditamento de 2026-10-15 ao ADR-0007.

O timestamp recebe o pedido de carimbo criptográfico, não o código-fonte. Se a organização não aceitar esse serviço, não configurar assinatura Authenticode até existir uma política de timestamp aprovada. A ausência de assinatura continua visível ao utilizador; não é tratada como prova de origem.

## Verificação local

```powershell
./scripts/verify-portable-authenticode.ps1 -Path <pasta-publicada> -AllowUnsigned
```

Para exigir a assinatura do publicador configurado, omite `-AllowUnsigned` e passa `-ExpectedSignerThumbprint <thumbprint>`. O verificador recusa estados diferentes de `Valid`, mistura assinada/unsigned entre binários PocketVault, publicador divergente e assinaturas PocketVault sem pin. As dependências mantêm as assinaturas que lhes pertencem.
