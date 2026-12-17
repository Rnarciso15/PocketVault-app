# Instalação Windows do PocketVault Desktop

> **Atualizações da beta:** voltar a executar o novo `PocketVaultSetup.exe` atualiza a instalação com o mesmo AppId, pasta e registo de desinstalação, preservando `%LOCALAPPDATA%\PocketVault`. Não existe verificação/instalação automática em segundo plano. Com a app aberta, o instalador pede que seja fechada, substitui os ficheiros e não reinicia a app automaticamente. Ciclo runtime de upgrade ainda não validado em VM.
> **Retoma da preparação de download — 2026-10-22:** o candidato `0.5.3` inicialmente gerado a partir de `0adc5700cd864b04ae71234877aea31aef78c2b2` (57 627 834 bytes, SHA-256 `dab578d938b1fe99fb0d1e2921ec8ab544f5882b571b1a2a9e889b0385f68be7`) está **obsoleto** após a atualização de segurança de Vite 8.3.0 para 8.3.5. `npm audit` e build Vite passam com a versão corrigida; é necessário reconstruir o setup e repetir a suite/política antes de considerar um novo candidato. A tentativa GitHub Actions em `0adc570` falhou no Gitleaks (baseline rejeitada) e `npm audit` (seis advisories Vite); alterações corretivas estão em revisão local e precisam de commit, push e CI verde. O setup continuará unsigned e com aprovação de release/publicação falsa até os gates finais.
>
> **Ainda não publicar:** os ensaios de instalação/atualização/cancelamento/desinstalação e preservação continuam pendentes numa VM descartável. Windows Sandbox não está disponível e a consulta Hyper-V foi recusada por falta de permissões. `pocketvault.org` não resolve por DNS neste computador. `Rnarciso15/PocketVault-Downloads` é público e continua com zero releases; a aprovação `POCKETVAULT_RELEASE_APPROVED` permanece `false`, não há secret de publicação configurado e ainda não existe um build final registado no GitHub Actions. A origem privada está no commit `0adc570`; as correções do CI ainda não foram enviadas. Não houve publicação de release nem do site. O CTA continua desativado.

> **Beta pública para teste — 2026-10-22:** a pedido do proprietário, `v0.5.3-beta.1` foi publicada em [PocketVault-Downloads](https://github.com/Rnarciso15/PocketVault-Downloads/releases/tag/v0.5.3-beta.1), com EXE x64 unsigned (57 619 251 bytes), sidecar SHA-256 e metadados. SHA-256: `9cf3797dc8779f298b9552b0631879a6bd160515f433b2241327861b9888de9c`. A landing PT/EN em `pocketvault.runasp.net` aponta agora diretamente para o EXE e apresenta o hash e o aviso de teste. O proprietário testará localmente; install/upgrade/uninstall em VM permanece pendente.

> **Candidato local — 2026-10-22:** versão `0.5.3`, commit limpo `7870990c1ced5ae887b788e15629fadff6ad996a`: `PocketVaultSetup.exe`, 57 619 251 bytes, x64, Authenticode `NotSigned`, SHA-256 `9cf3797dc8779f298b9552b0631879a6bd160515f433b2241327861b9888de9c`. `setup-build.json`: `sourceDirty=false`, `releaseApproved=false`, `publicationApproved=false`. Vite 8.3.5; `npm audit` zero vulnerabilidades. Restore/build Release: 0 avisos/erros; ClipboardGuard 12/12, Integration 354 passados + 4 skips, Unit 1243/1243, Web Integration 254/254, landing 25/25; política do instalador passou. WebCryptoProof e account-page tests atualizados para o fluxo atual e passaram localmente. No GitHub, Gitleaks e dependências passaram; CodeQL C#/JS continua em execução.
>
> **Ainda não publicar:** faltam ensaios de instalação/atualização/cancelamento/desinstalação e preservação numa VM descartável. Windows Sandbox não está disponível e a consulta Hyper-V foi recusada por falta de permissões. `pocketvault.org` não resolve por DNS neste computador. `Rnarciso15/PocketVault-Downloads` é público e continua com zero releases; `POCKETVAULT_RELEASE_APPROVED=false` e falta o secret `POCKETVAULT_DOWNLOADS_TOKEN`. Não houve publicação da release nem do site. O CTA PT/EN continua desativado.
> **Retoma de validação — 2026-10-21:** o commit local desta fase compila Release em worktree limpo, mas o builder aborta na suite .NET desse commit (3 falhas Unit e 159 falhas Web Integration por ausência de fixture PostgreSQL descartável; execução inicial em `%TEMP%` provocou uma falha de teste ambiental). O script foi endurecido para rejeitar variáveis de destino PostgreSQL externo e usar PostgreSQL 17 descartável; ainda não se repetiu a suite após a alteração. Um teste completo no checkout com alterações locais passou 1 906/1 906 e 4 skips, mas os documentos atuais alertam que alguns testes Web podem iniciar o checker SQL com configuração local; sem migrações ou escritas intencionais, não é possível excluir leitura. Esse resultado não aprova release. O EXE disponível no TEMP vem de árvore suja, versão `0.5.2-alpha.1`, e continua não aprovado. Testes de instalação/upgrade/desinstalação numa VM continuam por executar.

O caminho de distribuição novo é um **Inno Setup x64 direto sobre o payload self-contained**. O Inno instala os binários, cria os atalhos e mantém o registo da aplicação em Definições → Aplicações. O assistente apresenta a pasta escolhida, progresso real da cópia, tarefa opcional para atalho no ambiente de trabalho e opção para iniciar o PocketVault.

O MSI/WiX 6.0.2 e o respetivo builder continuam preservados como ferramenta local legada. O novo `PocketVaultSetup.exe` não contém nem invoca MSI. O Inno usa um AppId distinto, estável entre versões, `UsePreviousAppDir=yes` e `UninstallLogMode=append`; uma atualização para a mesma pasta junta os ficheiros ao mesmo registo de desinstalação. O MSI antigo é detetado pelo UpgradeCode e a instalação é interrompida com instruções para o remover primeiro, evitando entradas duplicadas.

## Pastas, privilégios e dados

- Binários por omissão: `%LOCALAPPDATA%\Programs\PocketVault`.
- Cofres, backups, configuração e temporários: `%LOCALAPPDATA%\PocketVault`, através de `AppDataVaultPaths`.
- Instalação por utilizador (`PrivilegesRequired=lowest`); não exige administrador.
- Atalho no Menu Iniciar; atalho no ambiente de trabalho opcional e desativado por omissão.
- Desinstalador Inno registado no Windows. Apenas remove ficheiros, atalhos e diretórios vazios que criou.
- Não há `InstallDelete`, `UninstallDelete` ou qualquer operação de limpeza dentro da pasta persistente.
- `CloseApplications=yes` pede que a aplicação em uso seja fechada antes de substituir ficheiros; a aplicação não é reiniciada automaticamente.

O Inno Setup desfaz as alterações de uma instalação cancelada antes de fechar o registo final de desinstalação, conforme [documentação oficial](https://jrsoftware.org/isfaq.php). Este comportamento, assim como atualização e desinstalação, ainda precisa de validação runtime numa VM descartável.

## Construir o setup

Em Windows com o SDK indicado por `global.json`, Node.js 24.19.0 e acesso ao NuGet:

```powershell
$inno = Join-Path $env:TEMP 'PocketVault-InnoSetup-7.1.0'
./scripts/install-inno-setup.ps1 -DestinationPath $inno
./scripts/build-desktop-installer.ps1 -OutputPath (Join-Path $env:TEMP 'PocketVaultSetup-0.5.3') -Version '0.5.3' -InnoCompilerPath (Join-Path $inno 'ISCC.exe')
```

O destino tem de ser novo e ficar fora do repositório. O builder executa `dotnet restore`, build e testes Release sequenciais, os testes Node da landing/política, publica `win-x64` self-contained, verifica as assinaturas Authenticode existentes nas dependências e compila `distribution/PocketVaultSetup.exe`. O EXE é confirmado x64 e `NotSigned`. O sidecar SHA-256 é calculado e conferido no fim do build; `setup-build.json` regista versão, commit e estado unsigned.

O build local nunca aprova a versão: `releaseApproved=false`, `publicationApproved=false`. O ficheiro publicado não possui assinatura Authenticode; o Windows SmartScreen poderá apresentar avisos. Não criar certificados de teste nem contornar avisos do Windows. A assinatura não é requisito técnico de publicação nesta direção; se uma política externa ou obrigação legal específica a exigir, rever o plano antes dessa distribuição.

## Atualizações automáticas do Desktop

O cliente verifica em segundo plano o feed estável `PocketVaultUpdate.json` e só apresenta uma atualização depois de validar a assinatura destacada, a versão, o asset, o tamanho e o SHA-256. «Atualizar agora» é sempre explícito; «Mais tarde» mantém a indicação na barra. Sem rede, o arranque e o cofre continuam disponíveis. A primeira versão com suporte precisa de instalação manual.

O payload usado pelo auto-update tem de ser single-file (`PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`). Antes de o cliente sair, copia o executável para uma pasta auxiliar única sob `%LOCALAPPDATA%\PocketVault\updates`; um evento local confirma que o helper obteve handle para o processo principal. Após a saída, o helper instala na pasta derivada do executável que estava em execução. Isto mantém o helper fora do diretório que o Inno substitui. O staging é limpo se a prontidão falhar e auxiliares órfãos são tentativamente limpos num arranque posterior. Este fluxo ainda requer validação runtime numa VM descartável; ver [relatório Auto-Update](testing/DESKTOP_AUTO_UPDATE_REPORT.md).

O manifesto UTF-8 v1 contém exatamente `schemaVersion`, `keyId`, `version`, `channel`, `architecture`, `packageUrl`, `packageLength`, `sha256` e `releaseNotes`. `keyId` são os primeiros 16 bytes de SHA-256 da chave pública SPKI, em hexadecimal minúsculo. A assinatura são os 64 bytes ECDSA P-256/SHA-256/P1363 sobre os bytes exatos do JSON.

A ferramenta `tools/PocketVault.UpdateManifestSigner` fornece `generate`, `sign` e `verify`. `generate` cria um par P-256 e grava a chave privada como PKCS#8 cifrado com PBES2/AES-256-CBC/PBKDF2-SHA-256 a 600 000 iterações; pede uma frase secreta com pelo menos 16 caracteres sem eco. Guardar a chave cifrada e uma cópia de segurança em meios offline separados. Não passar a frase secreta por argumento ou variável de ambiente. O procedimento não foi executado com uma chave real nesta fase.

Depois de gerar uma chave, incorporar a chave pública e o `keyId` em `UpdateSigningKeyConfiguration` e entregar essa versão do cliente por instalação manual. Configurar `POCKETVAULT_UPDATE_PUBLIC_KEY` no workflow com a mesma chave pública em Base64. O publisher compara o valor com a chave fixada no cliente e valida assinatura, versão estável, URL exato da release, comprimento e hash do setup antes de anexar manifesto e assinatura à mesma release. Sem a chave fixada, o workflow recusa a publicação e o cliente apresenta estado offline sem bloquear o cofre.

Fluxo do operador, apenas após aprovação separada da versão e de todos os gates de distribuição:

1. Construir e rever o `PocketVaultSetup.exe`; obter tamanho e SHA-256 do artefacto final.
2. Criar `PocketVaultUpdate.json` com os campos acima e o URL `https://github.com/<owner>/<repo>/releases/download/v<VERSAO>/PocketVaultSetup.exe`.
3. Num computador offline, executar `dotnet run --project tools/PocketVault.UpdateManifestSigner -- generate <private.p8> <public.txt>`; guardar a chave privada cifrada e a frase secreta em custódias offline independentes.
4. Executar `dotnet run --project tools/PocketVault.UpdateManifestSigner -- sign <manifesto.json> <private.p8> <manifesto.json.sig>` e `verify <manifesto.json> <manifesto.json.sig> <public.txt> <versao> <PocketVaultSetup.exe> <url-exato>`.
5. Iniciar manualmente o workflow de publicação com os bytes UTF-8 do manifesto e a assinatura codificados em Base64. O workflow exige também a chave pública do cliente, aprovação existente, um build aprovado da branch principal e versão estável; publica os dois assets junto do setup.

O workflow ainda não pode publicar atualizações: não existe chave de produção fixada, aprovação de release, build publicado ou ensaio em VM descartável. Não criar chave real nem ativar o publisher como parte desta implementação.

## Atualização, desinstalação e compatibilidade MSI

Para uma atualização Inno, conservar o mesmo AppId e usar a mesma pasta; aumentar a versão exibida. Reinstalar a mesma versão também reutiliza a instalação e o log Inno. Inno não cria uma segunda entrada se AppId, escopo por utilizador, arquitetura e pasta forem mantidos, segundo a [documentação do AppId](https://jrsoftware.org/ishelp/topic_setup_appid.htm) e de [logs de atualização](https://jrsoftware.org/ishelp/topic_appendnotes.htm).

Se a deteção do UpgradeCode legado encontrar o MSI WiX, o assistente recusa continuar. Remover o pré-lançamento antigo em Definições → Aplicações e executar novamente. Como nunca foi publicada uma versão MSI para utilizadores públicos, não existe migração de release pública. A remoção MSI não gere `%LOCALAPPDATA%\PocketVault`; ainda assim, esta passagem precisa de ser testada numa VM.

## Distribuição grátis, origem privada e URL

O workflow [`release.yml`](../.github/workflows/release.yml) apenas constrói o artefacto privado. Depois de rever build e testes, o workflow [`publish-desktop-release.yml`](../.github/workflows/publish-desktop-release.yml) publica manualmente apenas o EXE, SHA-256 e metadados num repositório público separado, nunca no repositório com o código-fonte. Configuração aplicada: `POCKETVAULT_DOWNLOADS_REPOSITORY=Rnarciso15/PocketVault-Downloads` e secret `POCKETVAULT_DOWNLOADS_TOKEN`, com Contents: write restrito a esse repositório. O repositório `Rnarciso15/PocketVault-Downloads` já foi criado como público e está vazio. A variável `POCKETVAULT_DOWNLOADS_REPOSITORY` está configurada no repositório fonte e `POCKETVAULT_RELEASE_APPROVED=false`; falta criar uma credencial Fine-grained Contents: write restrita ao repositório binário e guardá-la como secret `POCKETVAULT_DOWNLOADS_TOKEN`.

O domínio oficial reserva `https://pocketvault.org/downloads/PocketVaultSetup.exe`. [A regra IIS](../marketing/downloads/web.config) responde com redirect temporário diretamente para o asset da última Release estável em `PocketVault-Downloads`; o utilizador não vê a página da Release. A regra exige IIS URL Rewrite instalado. A compatibilidade do fornecedor do site e o redirect HTTPS real continuam sem teste. O publisher rejeita versões prerelease; apenas uma versão estável pode ser publicada. O botão PT/EN permanece desativado até existir uma release estável aprovada, o host confirmar a regra e o caminho de download ser validado.

O asset não é Authenticode-assinado; o ficheiro `.sha256` deteta corrupção se o hash for obtido por um canal confiável, mas o hash servido ao lado do EXE não prova o publicador se ambos forem substituídos. A Release separada inclui versão, hash, commit e metadados, mas isto não substitui assinatura nem revisão de segurança.

## Evidência desta preparação — 2026-10-21

- Build `0.5.2-alpha.1` local: `PocketVaultSetup.exe`, 57 624 927 bytes, SHA-256 `7528de9c335759e594d0a9e1dae6c280cd8f16466371a9b5e3087e5a27920dfe`; sidecar confere, PE machine `0x8664`, Authenticode `NotSigned`. `setup-build.json` diz `sourceDirty=true`, `releaseApproved=false`, `publicationApproved=false`; não é elegível para publicação.
- `dotnet restore` e `dotnet build PocketVault.slnx --configuration Release -m:1`: passaram; build final 0 avisos e 0 erros.
- `dotnet test PocketVault.slnx --configuration Release --no-build -m:1`: repetição completa passou; ClipboardGuard 12/12, Integration 393 passaram + 4 opt-in ignorados, Unit 1255/1255, Web Integration 246/246. A primeira execução teve uma falha na limpeza de um fixture por `vault.db` ocupado; repetição focada 16/16 e suite completa passaram. Os quatro skips correspondem a testes de clipboard real sem opt-in.
- `node --test marketing/tests/*.test.cjs`: 25/25; scripts de política do instalador/publicação passaram; `marketing/web.config` e `marketing/downloads/web.config` são XML válido. Botão continua desativado como gate de release.
- Não há ferramenta de YAML/actionlint instalada; os blocos PowerShell embutidos foram parseados pelo teste de workflow, mas não houve validação formal YAML nem execução em GitHub Actions.
- O compilador Inno foi obtido da release oficial do projeto, assinatura Authenticode do fornecedor `Pyrsys B.V.` válida, versão 7.1.0. O endereço direto `files.jrsoftware.org/is/7/innosetup-7.1.0-x64.exe` devolveu 404 nesta execução; foi usada a cópia oficial da release `jrsoftware/issrc` indicada pela página oficial de verificação. O setup PocketVault não possui assinatura.
- `WindowsSandbox.exe` não está disponível. Não se executou o setup, não se criou uma VM, não se registaram atalhos nem se testaram atualização/desinstalação/preservação runtime no Windows principal. O script seguro de marcadores existe para a VM; os ensaios runtime continuam pendentes.
- O repositório fonte `Rnarciso15/PocketVault` foi consultado em modo read-only e está privado. O repositório `Rnarciso15/PocketVault-Downloads` está público e vazio; a variável de destino está configurada e a aprovação mantém-se `false`. Não existem releases/tags nem secret de publicação. Não foi feito push de código-fonte nem publicação do site.

### Requisitos técnicos e recomendações

**Obrigatórios para publicar**

- Build a partir de commit revisado e árvore limpa; suite aprovada; setup x64, unsigned conforme decisão do proprietário, SHA-256 conferido e metadados versionados.
- Repetir instalação, mesma versão, upgrade e desinstalação com preservação dos marcadores sintéticos numa VM descartável; validar que não há duplicação de entrada MSI/Inno.
- Criar/configurar o repositório binário público separado; limitar token de publicação ao repositório de binários; aprovar explicitamente versão/tag.
- Confirmar suporte do alojamento a IIS URL Rewrite, redirect HTTPS para asset da release estável e download exato; só então ativar o botão PT/EN e publicar site.
- Rever o release contra os restantes gates de segurança e distribuição pública da ADR-0044; esta mudança só remove Authenticode comercial como gate técnico.

**Recomendados, mas não obrigatórios por esta estratégia**

- Assinatura Authenticode comercial para melhorar reputação do publicador e reduzir avisos; não usar certificado autoassinado.
- Disponibilizar o SHA-256 por um canal independente do ficheiro para elevar a confiança de origem, além da deteção de corrupção.
- Reavaliar anualmente licenças e termos dos compiladores e testar em Windows x64 limpo, incluindo SmartScreen.

## Licenciamento das ferramentas

O fornecedor pede licença paga a utilizadores comerciais e conta CI como utilização, mas declara que comprar não é estritamente obrigatório. O proprietário decidiu não comprar licença ou ferramenta paga. Esta é uma recomendação comercial expressa do fornecedor, não um requisito técnico obrigatório para gerar o setup; confirmar os termos oficiais antes de cada distribuição comercial e procurar aconselhamento jurídico se houver dúvida sobre a aplicabilidade. O `LICENSE.TXT` incluído na versão 7.1.0 permite uso comercial sob condições de atribuição/redistribuição; o compilador sem chave indica `Non-commercial use only` na saída, pelo que essa mensagem e o pedido comercial do fornecedor devem ser comunicados/reavaliados antes de um lançamento comercial. Ver [licenças Inno Setup](https://jrsoftware.org/isorder.php) e [pedido de compra](https://jrsoftware.org/ishelp/topic_purchase.htm).

WiX 6.0.2 continua nos ficheiros MSI legados; FireGiant associa a fee de manutenção a uso gerador de receita. Como o build futuro não chama WiX, a distribuição Inno-only evita essa condição no processo novo. Ver [termos de WiX](https://docs.firegiant.com/wix/).

## Testes de ciclo de vida

Executar apenas numa VM/Sandbox descartável com dados sintéticos. Se não existir, seguir a lista manual e o script marcador em `scripts/tests/verify-installer-data-preservation.ps1`; não executar o instalador ou esse script de inicialização no perfil Windows principal. Verificar instalação limpa, atalhos, execução, entrada de desinstalação, reinstalação igual, atualização de versão, app aberta, cancelamento durante cópia e remoção por Definições. Comparar os hashes dos marcadores sintéticos em `data` e `config` antes/depois; gerar e abrir um cofre sintético pela app para cobrir ficheiros de dados reais do formato, sem passwords reais.

Ainda não foram executados estes ensaios runtime. A evidência atual é estática e não declara instalação, atualização, desinstalação ou preservação runtime aprovadas. Fazer o ensaio numa VM descartável com uma conta Windows limpa e uma instalação MSI sintética anterior, se ainda houver MSI acessível. Usar esta sequência e registar a versão e os hashes antes/depois:

1. `Initialize` cria apenas dois marcadores de texto sintéticos em subpastas dedicadas de `%LOCALAPPDATA%\PocketVault`; não usar nem copiar um cofre real.
2. Instalar a versão base; confirmar pasta escolhida, progressão, Menu Iniciar, opção de atalho Desktop, opção de iniciar, entrada em Definições → Aplicações e abertura da aplicação.
3. Executar `Verify`; confirmar ambos os marcadores e os hashes. Fechar a aplicação e reinstalar exatamente a mesma versão; repetir `Verify`.
4. Instalar a versão seguinte sobre a anterior; confirmar que há uma entrada PocketVault, atalhos funcionais, versão correta e `Verify` aprovado. Abrir a app e, se o formato/fixture sintético estiver disponível, criar e desbloquear um cofre totalmente sintético.
5. Repetir com a aplicação aberta. Registar se o instalador pede fecho ou reinício e se os ficheiros são substituídos sem deixar processo antigo ativo.
6. Cancelar durante a cópia; confirmar que não aparece como instalação concluída, reexecutar setup e verificar a integridade dos marcadores.
7. Desinstalar em Definições → Aplicações; confirmar remoção do executável/atalhos e que `Verify` ainda passa. Reinstalar e verificar novamente.
8. Se existir o MSI de pré-lançamento, confirmar que o Inno interrompe a instalação com mensagem clara, sem criar outra entrada; desinstalar o MSI pela UI e testar Inno de novo.
9. Por fim, correr `Cleanup` na VM e destruir a VM. Guardar apenas os logs sem conteúdo pessoal nem dados do cofre.

`scripts/install-desktop.ps1` é uma ferramenta histórica de cópia para pasta nova e não é a via de distribuição.

## Evidência da preparação — 2026-10-10

Publicado o Desktop 0.5.0-alpha.1 self-contained; manifesto de 487 ficheiros verificado. MSI 0.5.0 construído com Rebuild e validação ICE: zero erros e um aviso ICE60 relativo à metadata de idioma original de `e_sqlite3.dll`, preservada. ICE91 excluído por se referir a instalação para todas as contas num pacote exclusivamente por utilizador. Inspeção da base MSI confirmou 487 ficheiros, idioma 2070 (pt-PT), ausência de ALLUSERS e condições de recusa de downgrade/mesma versão. Revisão independente confirmou a proteção contra duplicação. Assinatura MSI: NotSigned. Não foram executados testes, instalação, atualização, desinstalação ou lançamento da aplicação nesta fase.

Atualização de identidade: Desktop e MSI 0.5.1-alpha.1 construídos com o logo nítido aprovado sem moldura branca e com o branco central preservado. A versão MSI sobe para 0.5.1, permitindo atualizar 0.5.0. Construção: zero erros, o mesmo aviso ICE60 de e_sqlite3.dll; pacote unsigned, sem aprovação de release. Instalação e revisão visual do Desktop ainda não executadas.

## Evidência de auditoria — 2026-10-15

`scripts/build-desktop-setup.ps1 -OutputPath $env:TEMP\PocketVault-audit-setup-20261015 -Version 0.5.1-audit.1` construiu um pacote local sem instalação. O artefacto `PocketVault-Setup-0.5.1-win-x64.msi` tem 62 124 916 bytes; o sidecar SHA-256 coincide. O manifesto do payload (486 ficheiros) foi validado sem divergências de tamanho/hash. `setup-build.json`: win-x64, self-contained, per-user, unsigned, `releaseApproved=false`, origem `6230e823…`, árvore marcada suja apenas pelo `PublishProfiles/` já não rastreado no checkout; essa pasta não foi aberta nem alterada. Os seis binários do produto estão sem assinatura; 478 dependências passaram a verificação Authenticode. WiX terminou sem erros, com o aviso ICE60 já conhecido sobre metadata de idioma de `e_sqlite3.dll`; não foi silenciado nem alterado. Não houve instalação, atualização, desinstalação ou arranque. O pacote não autoriza distribuição.

Revalidação posterior à correção de revogação de sessão: `PocketVault-Setup-0.5.1-win-x64.msi` no diretório temporário `PocketVault-final-audit-20261015-642037c-r1`, versão de build `0.5.1-final-audit.2`, 62 153 588 bytes. `setup-build.json` identifica origem `642037c712ace79ccb647057daba976f095c4f91`, `win-x64`, self-contained, per-user, unsigned e `releaseApproved=false`; as 486 entradas do manifesto conferem e o sidecar SHA-256 coincide. Seis binários do produto unsigned e 478 dependências Authenticode verificadas. WiX: zero erros e o aviso ICE60 conhecido. A árvore estava suja pelas alterações da auditoria e pela pasta `PublishProfiles/`; não instalada nem iniciada. Este pacote não é distribuível.

Artefacto atual após as correções de sessão e atividade: `PocketVault-final-audit-20261015-9f395b3\setup\PocketVault-Setup-0.5.1-win-x64.msi`, build `0.5.1-final-audit.4`, 62 157 684 bytes, origem `9f395b30ab3a51a430e76d7a433c520787788bba`. O sidecar SHA-256 confere (`00756f662f6b312c976cc0bcad9a1b09b111dc57d90484899846515695aba408`); o manifesto contém 486 ficheiros. `win-x64`, self-contained e per-user; unsigned, `releaseApproved=false`, seis binários do produto sem assinatura e 478 dependências Authenticode verificadas. WiX terminou sem erros, com o aviso ICE60 conhecido. `sourceDirty=true` devido ao `PublishProfiles/` preexistente e não aberto. Não foi instalado nem iniciado.

Artefacto reconstruído nesta retoma a partir de `e76862d`: `%TEMP%\PocketVault-Setup-0.5.1-audit.2\setup\PocketVault-Setup-0.5.1-win-x64.msi`, 62 157 684 bytes, SHA-256 `9c11052363830b574689a0fd43cbd24d9b6957ef9a74779e0b1be6c97713e2d5`. `setup-build.json` confirma origem `e76862ddc3e70b83e12903f8b0b8a679fe9f99a0`, build `0.5.1-audit.2` / MSI `0.5.1`, self-contained, per-user, unsigned e `releaseApproved=false`; `sourceDirty=true` devido apenas ao `PublishProfiles/` não rastreado e preservado. O manifesto contém 486 ficheiros; o inventário MSI conferiu 487 entradas incluindo o manifesto; sem `vault.db`. Seis binários PocketVault estão unsigned e 478 dependências Authenticode foram verificadas. WiX terminou sem erros e manteve o aviso ICE60 em `e_sqlite3.dll`. Não instalado nem iniciado. O ciclo install/upgrade/uninstall continua por executar: Windows Sandbox não está presente e a consulta Hyper-V foi recusada pelo sistema por falta de permissão; não se alteraram permissões nem se instalou no perfil normal.

Inspeção read-only das tabelas MSI com `WindowsInstaller.Installer`: template de SummaryInformation `x64;2070`; a árvore instala sob `LocalAppDataFolder\Programs\PocketVault`, com atalho no menu Iniciar. A tabela `RemoveFile` tem 16 regras, todas `InstallMode=2` (desinstalação), `FileName` vazio e dirigidas a pastas; não contém regra de apagar ficheiros de dados. Isto confirma o desenho do pacote, mas não substitui o ensaio real de upgrade/uninstall nem prova que o MSI se comporta como esperado em execução.
> **Candidato local de revisão — 0.5.4, 2026-10-22:** `C:\Users\<user>\Desktop\Projetos\PocketVaultSetup-Local-Review-0.5.4-signed-updates\distribution\PocketVaultSetup.exe`, 57 631 883 bytes, SHA-256 `65eb3a00c404813125196512a1152dcf82e928fc940adcb8a5e22edb4d801862`, unsigned, `releaseApproved=false`, `publicationApproved=false`. Gerado do commit limpo `1b65b61`; destinado apenas a revisão/teste local. Não instalado nem publicado.
