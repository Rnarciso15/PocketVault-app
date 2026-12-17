# Distribuição Desktop do PocketVault

O artefacto de distribuição atual é um **Inno Setup x64 direto sobre o payload self-contained**. O instalador regista a aplicação por utilizador, instala ficheiros, cria atalhos e oferece a desinstalação nas Definições do Windows. O MSI/WiX existente continua preservado como ferramenta local legada, mas não é chamado pelo `PocketVaultSetup.exe` novo.

O Inno usa um `AppId` próprio e estável, a mesma pasta por omissão entre versões e logs de desinstalação acumulados. A deteção do `UpgradeCode` MSI legado interrompe a instalação e pede remoção manual pela UI do Windows, evitando duas entradas. Os dados ficam em `%LOCALAPPDATA%\PocketVault`, fora do diretório de aplicação e fora do payload. Não há passos para remover a pasta dos dados.

## Build

Em Windows com .NET 10 SDK e Node.js 24.19.0:

```powershell
$inno = Join-Path $env:TEMP 'PocketVault-InnoSetup-7.1.0'
./scripts/install-inno-setup.ps1 -DestinationPath $inno
./scripts/build-desktop-installer.ps1 -OutputPath (Join-Path $env:TEMP 'PocketVaultSetup-0.5.3') -Version '0.5.3' -InnoCompilerPath (Join-Path $inno 'ISCC.exe')
```

O primeiro script transfere o instalador oficial Inno 7.1.0 x64, valida Authenticode do fornecedor `Pyrsys B.V.` e instala o compilador no destino temporário pedido. O segundo exige uma saída nova fora do repositório, falha cedo e sem instalar nada se o Inno Setup 7.1.0 não existir (a mensagem indica o passo ao proprietário), executa restore, build/test Release sequenciais (sem PostgreSQL), testes da landing e de política, publica o payload `win-x64` self-contained, compila o setup, confirma que o EXE x64 está sem Authenticode e gera `PocketVaultSetup.exe.sha256` e `setup-build.json`.

Cada build local fica com `releaseApproved=false` e `publicationApproved=false`. O hash identifica o ficheiro, mas não prova quem o criou; distribuir o `.sha256` do mesmo canal que o EXE protege apenas contra corrupção, não contra substituição simultânea dos dois. O Inno Setup também verifica CRC durante a extração.

O instalador copia `LICENSE`, `NOTICE` e `THIRD-PARTY-NOTICES` do repositório para `{app}\licenses` (AGPL-3.0-only, ADR-0092).

## Assinatura e SmartScreen

O PocketVault não usa assinatura Authenticode nem certificados autoassinados. O Windows SmartScreen poderá apresentar avisos ao executar ou descarregar o instalador. Não contornar, desativar ou manipular esses avisos. Authenticode não é requisito técnico deste fluxo; se uma loja, política empresarial ou obrigação legal específica o exigir, reavaliar a decisão antes dessa distribuição.

## Licenças das ferramentas

- Inno Setup: o fornecedor pede aos utilizadores comerciais que comprem licença, incluindo utilização do compilador em CI, mas diz que a compra não é estritamente obrigatória. O `LICENSE.TXT` incluído permite uso comercial sob condições de redistribuição; o compilador sem chave indica `Non-commercial use only`, pelo que esse aviso e o pedido comercial do fornecedor devem ser revistos antes de lançamento comercial. O proprietário decidiu não comprar licença nem serviço pago nesta fase. Confirmar os termos oficiais atuais; não há chave/licença incluída no setup.
- WiX 6.0.2/MSI: permanece apenas como caminho legado local. A documentação do WiX 6 associa fee de manutenção a uso gerador de receita. O novo build de distribuição não restaura nem invoca o projeto WiX; não usar o builder MSI legado para uma release comercial sem rever os termos atuais.
- Nenhum destes compiladores faz parte do runtime/payload do PocketVault.

## Distribuição

A fonte fica no repositório privado. O repositório público separado `Rnarciso15/PocketVault-Downloads` deve conter apenas um README curto e assets de Release. O workflow `release.yml` só constrói e guarda um artifact privado para revisão. Após verificar resultados, testes e `setup-build.json`, executar `publish-desktop-release.yml` separadamente, com `POCKETVAULT_RELEASE_APPROVED=true`, variável `POCKETVAULT_DOWNLOADS_REPOSITORY` e secret `POCKETVAULT_DOWNLOADS_TOKEN` (Contents: write apenas no repositório binário).

A landing PT/EN continua com o botão desativado. O caminho same-origin `/downloads/PocketVaultSetup.exe` usa [IIS URL Rewrite](../marketing/downloads/web.config) para emitir um redirect direto para o asset da última Release estável; a página de Releases não é aberta. O host ainda precisa de confirmar que tem o módulo URL Rewrite instalado. O site não foi alterado no servidor e nenhuma Release foi publicada.

Ver [instalação e distribuição](../docs/desktop-installation.md), [estado atual](../docs/current-status.md) e [política de dependências](../docs/dependencies.md).
