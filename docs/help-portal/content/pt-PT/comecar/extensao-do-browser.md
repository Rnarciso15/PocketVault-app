---
id: PVH-ARTICLE-0010
title: Usar a extensão do browser com o cofre Web
slug: comecar/extensao-do-browser
description: "Tutorial da extensão do Chrome: entrar e desbloquear, preencher com o ícone nos campos de login, pesquisar em todo o cofre, guardar passwords novas («Guardar password?») e gerar passwords, com os limites atuais."
category: comecar
subcategory: primeiros-passos
tags: [tutorial, extensão, chrome, autofill, guardar password, pesquisa]
keywords: [extensão, preencher password, ícone nos campos, Guardar password?, pesquisar no cofre, interruptores, popup]
synonyms: [extensão Chrome, extensão do PocketVault, autofill]
intent: usar o popup e o ícone da extensão para preencher, pesquisar e guardar passwords do cofre Web
type: tutorial
locale: pt-PT
platforms: [Chrome]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "extensão 0.1.0 (Manifest V3, Chrome 116 ou posterior); estado de 2026-12-16, ainda sem submissão à Chrome Web Store"
status: published
reviewed: 2026-12-16
sources:
  - path: src/PocketVault.BrowserExtension/_locales/pt_PT/messages.json
    evidence: textos do popup, das definições, do ícone nos campos, do cartão «Guardar password?» e da pesquisa
  - path: docs/decisions/ADR-0107-icone-do-pocketvault-nos-campos-de-login-2026-12-13.md
    evidence: ícone do PocketVault nos campos de login, desligado por omissão, com permissão de sites pedida ao ativar
  - path: docs/decisions/ADR-0108-revisao-de-seguranca-da-escrita-da-extensao-2026-12-13.md
    evidence: pedido «Guardar password?» e adenda da pesquisa em todo o cofre (nome, utilizador e host)
  - path: docs/release/chrome-web-store/CHROMEWEBSTORE.md
    evidence: permissões, pacote da loja preparado e não submetido
  - path: docs/release/extensao-zip-instalacao-manual-2026-12-12.md
    evidence: instalação manual por ZIP e limites
related: [PVH-ARTICLE-0058, PVH-ARTICLE-0011, PVH-GUIDE-0006]
prerequisites: [conta no PocketVault Web e cofre Web já criados (ver o artigo sobre a Web); Chrome 116 ou posterior com a extensão instalada]
limitations: ["ainda não está na Chrome Web Store: a instalação é manual, por ZIP", "guardar passwords só funciona depois de o servidor estar preparado para a escrita da extensão e de ativares a opção nas Definições", "o Edge não está validado", "teclado, leitores de ecrã e o fluxo contra o servidor alojado não foram ensaiados", "não há modo ligado ao cofre local do Desktop"]
changes: ["2026-12-16: reescrito para a extensão atual: popup redesenhado, pesquisa em todo o cofre, ícone nos campos de login, cartão «Guardar password?», interruptores; remoção das afirmações de que guardar estava dormente", "2026-11-18: termos alinhados com o glossário e com os textos PT/EN de _locales"]
---

> **Estado.** Texto escrito a partir do código da extensão e de ensaios no Chrome 159 com dados sintéticos e um servidor simulado. Ainda não foi ensaiado contra o serviço alojado: confirma sempre o que vês no ecrã.

## Objetivo

Perceber o que a extensão faz hoje e como se usa: entrar no PocketVault Web, desbloquear o cofre, preencher uma password com o ícone nos campos de login ou pelo popup, pesquisar no cofre inteiro, guardar uma password nova e gerar passwords.

## Disponibilidade

A extensão é um cliente do **cofre Web** (Manifest V3, Chrome 116 ou posterior). O canal oficial previsto é a **Chrome Web Store**, mas **ainda não foi submetida**: até lá, a instalação é manual, por ZIP (ver [Instalar o PocketVault e levar o cofre para outro computador](instalar-e-levar-o-cofre.md)). A extensão aparece em **português de Portugal** ou em **inglês**, conforme o idioma do browser.

O modo ligado ao Desktop (cofre local sem Internet) **não existe**: em **Definições**, a opção «Aplicação Desktop (indisponível)» está desativada.

## Pré-requisitos

- Uma conta e um cofre no PocketVault Web ([Usar o cofre Web e sincronizar com o Desktop](web-e-sincronizacao.md)).
- A extensão instalada e o ícone fixado na barra do Chrome.
- Dados fictícios, se estiveres só a experimentar.

## Passos

O popup tem 380 px de largura e três separadores: **Passwords**, **Gerador** e **Definições**. O cabeçalho mostra o estado da conta («Sem sessão» ou «Com sessão») e do cofre («Bloqueado», «A desbloquear», «Desbloqueado»).

### 1. Entrar

1. Abre o popup. Sem sessão, aparece «Entra no PocketVault Web».
2. Prime **Entrar**. Na primeira vez, o Chrome pede permissão para a extensão falar com o servidor do PocketVault.
3. Prime **Entrar** outra vez e conclui a autorização na janela do browser, com a tua conta.
4. Com êxito, o estado passa a «Com sessão». Se falhar: «Não foi possível entrar.»

### 2. Desbloquear o cofre

1. Com sessão, o popup mostra «Desbloqueia para continuar» e «A password principal é usada localmente para abrir as chaves do cofre.»
2. Prime **Preparar desbloqueio** e escreve a **password principal** do cofre. O olho mostra ou esconde-a.
3. Prime **Desbloquear**. O estado passa a «Desbloqueado».

A extensão usa a password principal temporariamente neste dispositivo e **não a guarda nem a envia ao servidor**. O cofre bloqueia-se com **Bloquear cofre** (no separador Passwords).

![Popup da extensão com o cofre bloqueado, a pedir para entrar e desbloquear.](/media/ext-popup-bloqueado-pt-PT-380.webp "Cofre bloqueado: sem desbloquear não há preenchimento nem pesquisa. Dados de teste.")

### 3. Preencher uma password

Há duas formas, as duas só em páginas **HTTPS**:

**Pelo popup.** Abre a página de entrada e depois o popup. Em «Neste website» aparecem as passwords que correspondem ao site (para um site sem correspondências: «Não há passwords correspondentes a este website.»). Prime **Preencher** na que queres: «Preenchido. O formulário não foi enviado.»

![Popup da extensão com duas passwords sintéticas para o site atual, cada uma com o botão Preencher e o menu de três pontos.](/media/ext-popup-lista-pt-PT-380.webp "Neste website: cada entrada tem Preencher em largura total e um menu ⋯ com Copiar utilizador e Copiar password. Dados de teste.")

**Pelo ícone nos campos de login.** Se ativares **Mostrar o ícone nos campos de login** em Definições (desligado por omissão), aparece um ícone do PocketVault dentro dos campos de início de sessão e de criação de conta. Clica nele para abrir uma lista dos dados de acesso guardados para esse site e escolhe um: «Dados de acesso preenchidos.» Em campos de criação de conta, o menu pode sugerir uma password forte («Password forte sugerida»), gerada neste computador e **não guardada** no PocketVault: copia-a ou guarda-a antes de continuar. Se o cofre estiver bloqueado, o menu diz para abrir o PocketVault na barra do browser: **a password principal nunca é pedida dentro da página.**

Em qualquer dos casos o PocketVault **nunca envia o formulário** por ti. Cada entrada tem, no menu ⋯, **Copiar utilizador** e **Copiar password** (o popup avisa que a área de transferência pode ficar acessível a outras aplicações).

**Subdomínios.** Em **Correspondência**, **Incluir subdomínios relacionados** permite usar uma password guardada para outro subdomínio. Cada preenchimento nessa situação pede confirmação própria, porque o site pode ler os campos preenchidos.

### 4. Pesquisar em todo o cofre

1. No separador **Passwords**, escreve no campo «Pesquisar em todas as passwords» e prime **Pesquisar**.
2. A pesquisa procura no **nome, no utilizador e no endereço (host)**; não vê notas, documentos nem o conteúdo das passwords.
3. Cada resultado tem **Copiar password** e **Copiar utilizador**. Uma pesquisa **nunca preenche** o site em que estás: serve para copiar de outro site. **Limpar** volta à lista do site atual.
4. Se houver muitos resultados: «Mostrados os primeiros N resultados. Refina a pesquisa.»

![Popup da extensão com o resultado de uma pesquisa por «backup»: uma entrada com os botões Copiar password e Copiar utilizador.](/media/ext-popup-pesquisa-pt-PT-380.webp "Pesquisa em todo o cofre: só copia, nunca preenche outro site. Dados de teste.")

### 5. Guardar uma password nova («Guardar password?»)

Esta função vem **desligada** e é opcional:

1. Em **Definições › Guardar passwords**, liga **Oferecer guardar passwords ao entrar em sites**. O Chrome pede permissão para a extensão ver o envio de formulários em sites HTTPS. Sem essa permissão a função fica desativada.
2. Depois de entrares num site com utilizador e password novos, aparece o cartão **Guardar password?** («Guardar a password de [site] para [utilizador] no cofre PocketVault.»). Se já tinhas esse site com outra password, o cartão pergunta **Atualizar password?**.
3. Escolhe **Guardar** (ou **Editar** para mudar o nome, o utilizador e a pasta primeiro), **Agora não** ou **Nunca para este site**. Atualizar pede uma segunda confirmação, porque substitui a password guardada.
4. O cofre tem de estar desbloqueado: se estiver bloqueado, o cartão diz que a password **não foi guardada nem retida**.

A extensão só lê utilizador e password quando **tu** envias um formulário de login e só os cifra e envia se aceitares. Os sites a quem disseste «Nunca» ficam na lista **Sites sem pedido para guardar**, onde os podes tirar.

> Esta função só trabalha quando o servidor está preparado para a escrita da extensão. Se não estiver, as Definições dizem «Indisponível nesta versão» ou o cartão avisa que a password não foi guardada.

### 6. Gerar uma password

1. Escolhe **Gerador**. A password é gerada neste browser e não precisa de sessão nem de cofre.
2. Ajusta o **Comprimento** (12 a 64 caracteres) e, se quiseres, **Excluir caracteres ambíguos**.
3. Prime **Copiar password gerada**: «Password gerada localmente. Não foi guardado histórico.»

### 7. Definições e sair

Em **Definições** encontras a origem do cofre (PocketVault Web), os interruptores do **ícone nos campos de login** e de **guardar passwords**, a lista de sites sem pedido e a **Conta**, onde **Sair** termina a sessão da extensão. A sessão é temporária. Desligar um interruptor liberta a permissão de sites que ele pediu.

## Resultado e verificação

Depois de preencher uma password de teste, a página tem os campos preenchidos e o formulário por enviar. Depois de **Bloquear cofre**, o popup volta a pedir o desbloqueio («Desbloqueia o cofre para procurar passwords.»).

## Problemas e limitações

- «A sessão expirou ou foi revogada. Entra novamente.» ou «O servidor está indisponível.»: volta a entrar ou tenta mais tarde.
- O ícone não aparece num campo: confirma que a página é HTTPS, que o interruptor está ligado e que o Chrome deu a permissão de sites. Alguns formulários pouco comuns podem não ser reconhecidos.
- «Sem a permissão de acesso aos sites o ícone fica desativado»: volta a ligar o interruptor e aceita o pedido do Chrome.
- A instalação manual não se atualiza sozinha.
- Não envies ao suporte capturas com passwords, cofres ou códigos.

## Por confirmar

- O comportamento contra o servidor alojado, com Authenticator ou passkey.
- O funcionamento no Edge (o ensaio do cartão «Guardar password?» falha aí) e com leitores de ecrã e teclado.
- A página final na Chrome Web Store.

## Artigos relacionados

- [Instalar o PocketVault e levar o cofre para outro computador](instalar-e-levar-o-cofre.md)
- [Usar o cofre Web e sincronizar com o Desktop](web-e-sincronizacao.md)
- [Password principal e palavra-passe da conta](../seguranca/password-principal-e-password-da-conta.md)
