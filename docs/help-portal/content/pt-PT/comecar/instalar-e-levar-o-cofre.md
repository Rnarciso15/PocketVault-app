---
id: PVH-ARTICLE-0058
title: Instalar o PocketVault e levar o cofre para outro computador
slug: comecar/instalar-e-levar-o-cofre
description: Como instalar o Desktop pela Microsoft Store, a extensão do Chrome (loja ou ZIP manual) e como levar uma cópia do cofre numa pen para outro computador, sem executar o PocketVault a partir da pen.
category: comecar
subcategory: primeiros-passos
tags: [instalação, microsoft store, extensão, chrome, pen, backup, outro computador]
keywords: [instalar PocketVault, Microsoft Store, extensão Chrome, levar o cofre, pen USB, cópia externa, restaurar noutro computador, versão portátil]
synonyms: [pen drive, disco externo, mudar de computador, cofre portátil, instalação portátil]
intent: instalar o Desktop e a extensão e perceber como se leva o cofre para outro computador com uma cópia de segurança
type: tutorial
locale: pt-PT
platforms: [Windows x64, Chrome]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "estado de 2026-12-16: Desktop com ligação à Microsoft Store publicada no site; extensão 0.1.0 ainda sem submissão à Chrome Web Store"
status: published
reviewed: 2026-12-16
sources:
  - path: docs/decisions/ADR-0101-distribuicao-desktop-pela-microsoft-store-2026-12-05.md
    evidence: distribuição do Desktop só pela Microsoft Store (MSIX x64); sem atualizador interno em modo pacote
  - path: docs/decisions/ADR-0037-desktop-instalado-sem-creator.md
    evidence: o Desktop é um produto instalado; a instalação portátil e o Creator foram eliminados
  - path: src/PocketVault.App/Views/BackupsView.xaml
    evidence: cartões «Cópia fora deste computador» (Escolher pasta…, Criar cópia externa) e lista «Backups neste computador» com Restaurar… e Apagar…
  - path: src/PocketVault.Infrastructure/Backups/SqliteBackupService.cs
    evidence: a lista de backups lê só a pasta de backups do PocketVault; restaurar valida o ficheiro antes de substituir o cofre
  - path: docs/release/extensao-zip-instalacao-manual-2026-12-12.md
    evidence: ZIP de instalação manual em modo de programador; sem atualizações automáticas; descarga ainda escondida no site
  - path: docs/release/chrome-web-store/CHROMEWEBSTORE.md
    evidence: pacote da loja preparado e não submetido
related: [PVH-GUIDE-0001, PVH-ARTICLE-0009, PVH-ARTICLE-0010, PVH-ARTICLE-0048]
prerequisites: [Windows 10 ou 11 de 64 bits; uma pen ou disco externo com espaço livre; a palavra-passe principal do cofre]
limitations: ["o PocketVault não corre a partir de uma pen: o cofre fica sempre em %LOCALAPPDATA%\\PocketVault do computador onde o Desktop está instalado (ADR-0037)", "levar a cópia para outro computador segue o que o código permite, mas esse percurso completo ainda não foi ensaiado entre dois computadores reais", "a versão do Desktop na Store pode ser anterior à do código atual, por isso alguns ecrãs podem diferir", "a extensão ainda não está na Chrome Web Store: a instalação manual é para quem recebeu o ZIP oficial"]
changes: ["2026-12-16: artigo novo (instalação do Desktop e da extensão, e como levar o cofre noutro computador por cópia de segurança)"]
---

## Resumo

- O **Desktop** instala-se pela **Microsoft Store** e guarda o cofre cifrado **no próprio computador**.
- A **extensão do Chrome** liga ao cofre Web da tua conta. Ainda não está na Chrome Web Store: enquanto não estiver, há um ZIP de instalação manual.
- Para **levares o cofre noutro computador** usas uma **cópia de segurança** numa pen. O PocketVault **não funciona a partir da pen**: não existe versão portátil.

## 1. Instalar o Desktop pela Microsoft Store

1. Abre a página oficial do PocketVault na Microsoft Store, a partir do selo «Microsoft Store» do [site oficial](https://www.pocketvault.pt/). Confirma que o publicador é o PocketVault.
2. Escolhe **Obter** (ou **Instalar**). O Windows instala e, mais tarde, atualiza a aplicação pela Store.
3. Abre o PocketVault no menu Iniciar. Não precisas de conta, de ativação nem de licença: o cofre local funciona sem Internet.
4. Segue o [assistente de primeiros passos](assistente-de-primeiros-passos.md): cria o cofre com uma **palavra-passe principal** longa, guarda o **kit de recuperação** (ver [Kit de recuperação do cofre](../seguranca/kit-de-recuperacao.md)) e faz a primeira cópia de segurança.

Requisitos: Windows 10 ou 11 de 64 bits (x64). O instalador antigo fora da Store já não é o canal oficial.

![Ecrã Abrir cofre do PocketVault Desktop, com o campo Palavra-passe principal e o botão Abrir cofre.](/media/desktop-abrir-cofre-pt-PT-1180.webp "O cofre abre-se sempre com a palavra-passe principal. Dados de teste.")

## 2. Instalar a extensão do Chrome

A extensão preenche e guarda palavras-passe do cofre Web da tua conta; precisa de uma conta e de um cofre Web (ver [Usar o cofre Web e sincronizar com o Desktop](web-e-sincronizacao.md)). Todos os passos de utilização estão em [Usar a extensão do browser com o cofre Web](extensao-do-browser.md).

### Pela Chrome Web Store

O canal oficial previsto é a **Chrome Web Store**. À data desta revisão, **a extensão ainda não foi submetida**: não há página na loja nem ligação. Quando estiver publicada, abre a página oficial a partir do [site do PocketVault](https://www.pocketvault.pt/), escolhe **Usar no Chrome** e aceita a instalação. Este artigo é atualizado nessa altura.

### Instalação manual (ZIP)

Para quem recebeu o ZIP oficial da extensão (por exemplo, `pocketvault-extension-0.1.0.zip`):

1. Confirma o **SHA-256** do ficheiro com o valor indicado junto da descarga. No PowerShell: `Get-FileHash .\pocketvault-extension-0.1.0.zip -Algorithm SHA256`.
2. Extrai o ZIP para uma pasta que vás manter (por exemplo, `Documentos\PocketVault-extensao`). O ficheiro `manifest.json` tem de ficar na raiz da pasta.
3. No Chrome, abre `chrome://extensions` e liga o **Modo de programador**.
4. Escolhe **Carregar sem compactação** e seleciona a pasta extraída.
5. Fixa o ícone do PocketVault na barra do Chrome e abre-o para confirmar a versão.

A instalação manual **não recebe atualizações automáticas** e o Chrome mostra um aviso por usar o modo de programador. Para atualizar, repete o processo com o ZIP novo na mesma pasta e usa **Recarregar**. Para remover, usa **Remover** em `chrome://extensions`; isto não apaga o cofre.

## 3. Levar o cofre para outro computador

### O que não é possível

O PocketVault **não pode ser executado a partir de uma pen**. O cofre fica sempre em `%LOCALAPPDATA%\PocketVault` do computador onde o Desktop está instalado, nunca na pasta do programa nem numa unidade externa (ADR-0037). Não copies a pasta do cofre à mão e não instales o programa na pen.

### O que é possível: cópia de segurança numa pen

A cópia de segurança é **cifrada** e só se abre com a tua palavra-passe principal. Por isso a pen pode perder-se sem expor as tuas palavras-passe, desde que a palavra-passe principal seja forte.

**No computador de origem**

1. Liga a pen e abre o PocketVault. Abre **Backups**.
2. No cartão **Cópia fora deste computador**, prime **Escolher pasta…** e seleciona uma pasta da pen.
3. Prime **Criar cópia externa**. O PocketVault guarda lá um backup completo cifrado, com os documentos incluídos (ficheiro `.pvbak-full`).
4. Quando terminar, ejeta a pen com **Remover hardware com segurança**.

**No computador de destino**

1. Instala o PocketVault pela Microsoft Store e cria um cofre vazio de arranque (o Desktop precisa de um cofre aberto para chegar à página **Backups**).
2. Liga a pen e copia o ficheiro `.pvbak-full` para a pasta de backups do PocketVault: `%LOCALAPPDATA%\PocketVault\backups`.
3. Volta a abrir a página **Backups** (muda de página e regressa): a cópia aparece na lista **Backups neste computador**.
4. Seleciona-a e prime **Restaurar…**. Confirma com a palavra-passe principal. O restauro **substitui o cofre atual** deste computador; por isso usa um cofre vazio.
5. Abre o cofre com a **palavra-passe principal do cofre de origem**: é a que abre a cópia.

Este caminho segue o que a aplicação faz (a lista lê a pasta de backups e o restauro valida o ficheiro antes de substituir o cofre), mas **ainda não foi ensaiado de ponta a ponta entre dois computadores**. Antes de contares com ele, experimenta-o com um cofre de teste e mantém o cofre original intacto.

Depois de restaurares, **apaga a cópia da pen** se já não precisares dela, ou guarda-a num local seguro: continua a ser uma cópia do cofre.

### Alternativa: o cofre Web

Se tiveres conta e sincronização ligadas, podes abrir o cofre pelo browser em qualquer computador, sem pen. Ver [Usar o cofre Web e sincronizar com o Desktop](web-e-sincronizacao.md) e [Ligar o Desktop à conta Cloud](ligar-desktop-a-conta-cloud.md).

### Exportar para outro gestor não é levar o cofre

**Backups › Exportar…** cria um CSV **não cifrado** com as palavras-passe, para importar noutro gestor. Não o uses para transportar o cofre: apaga-o logo depois de importar.

## Resultado esperado

No computador de destino, o PocketVault abre com a palavra-passe principal e mostra as mesmas palavras-passe, notas e documentos da cópia. A pen mantém uma cópia cifrada que podes guardar ou apagar.

## Problemas comuns

- **A cópia não aparece em Backups.** Confirma que o ficheiro termina em `.pvbak` ou `.pvbak-full`, que está diretamente em `%LOCALAPPDATA%\PocketVault\backups` (não numa subpasta) e volta a abrir a página **Backups**.
- **«A unidade escolhida não está disponível.»** Liga a pen ou escolhe outra pasta.
- **«A pasta externa não tem espaço suficiente.»** Liberta espaço na pen: o backup completo inclui os documentos.
- **Esqueci-me da palavra-passe principal.** A cópia não se abre sem ela. Usa o [kit de recuperação](../seguranca/kit-de-recuperacao.md) no cofre de origem, se o tiveres.
- **Quero uma versão portátil.** Não existe e não está prevista: o cofre tem de ficar no computador onde o Desktop está instalado.

## Por confirmar na aplicação

- O restauro de uma cópia vinda de outro computador, na mesma versão do Desktop, de ponta a ponta.
- Se a Store atribui a pasta `%LOCALAPPDATA%\PocketVault` sem virtualização em todos os Windows suportados (ADR-0102).
- O endereço final da página do PocketVault na Chrome Web Store.

## Artigos relacionados

- [Instalar o PocketVault Desktop e criar o cofre](../desktop/instalar-e-ativar.md)
- [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md)
- [Usar a extensão do browser com o cofre Web](extensao-do-browser.md)
- [Kit de recuperação do cofre](../seguranca/kit-de-recuperacao.md)
