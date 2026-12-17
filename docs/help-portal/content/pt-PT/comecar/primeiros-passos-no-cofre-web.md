---
id: PVH-ARTICLE-0042
title: Primeiros passos no cofre Web
slug: comecar/primeiros-passos-no-cofre-web
description: "Entrar, desbloquear e usar o cofre Web pela primeira vez: criar uma palavra-passe, copiá-la e bloquear o cofre, com a demonstração que não guarda nada."
category: comecar
subcategory: conta-e-web
tags: [tutorial, web, cofre, demonstração, desbloquear]
keywords: [cofre Web, vault-demo, demonstração, entrar, desbloquear cofre, nova palavra-passe, copiar palavra-passe, bloquear]
synonyms: [usar o cofre no browser, experimentar sem conta, primeira utilização, entradas, credenciais, palavras-passe]
intent: experimentar o cofre Web, ver o ecrã de desbloqueio e fazer as primeiras ações com palavras-passe fictícias
type: tutorial
locale: pt-PT
platforms: [Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: draft
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.Web/Components/Pages/Vault.razor
    evidence: rotas /entrar, /criar-conta e /vault-demo; ecrã «Desbloquear cofre», faixa de demonstração, formulário Nova palavra-passe e detalhe
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: atalhos C, U e N com foco na lista ou no detalhe, nunca num campo de texto
  - path: src/PocketVault.Web/Client/security/vault-demo-memory.js
    evidence: a demonstração guarda os dados só em memória, neste separador
  - path: docs/help-portal/media/manifest.json
    evidence: origem das capturas e dos vídeos (demonstração local, dados fictícios)
related: [PVH-ARTICLE-0040, PVH-ARTICLE-0043, PVH-ARTICLE-0044, PVH-ARTICLE-0011]
prerequisites: [um browser atual; para o cofre real, uma conta Web ativa; para a demonstração, nada]
limitations: []
changes: ["2026-11-24: artigo novo, em rascunho, com capturas e vídeos reais da página de demonstração", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

## Resumo

O cofre Web é o mesmo cofre cifrado, mas no browser. Neste tutorial abres a demonstração, crias uma palavra-passe, copias e bloqueias o cofre. A **demonstração não guarda nada**: o conteúdo existe só no separador e desaparece ao recarregar ou fechar.

## Pré-requisitos

- Um browser atual.
- Para o cofre **real** (`/entrar`): uma conta Web ativa ([criar conta](criar-conta-na-web.md) e confirmar o email).
- Para a **demonstração** (`/vault-demo`): nada. Usa só dados fictícios.

## Passos

1. Abre `/vault-demo`. Aparece a faixa «Demonstração temporária: usa apenas dados fictícios.» e o ecrã **Desbloquear cofre**.

![Ecrã Desbloquear cofre da demonstração do cofre Web, com a faixa de demonstração, o campo Palavra-passe principal e o botão Desbloquear.](/media/web-desbloquear-pt-PT-1280.webp "Ecrã de desbloqueio da demonstração.")

2. Escreve uma palavra-passe principal inventada em **Palavra-passe principal** e prime **Desbloquear**. Se recusares os cookies facultativos no aviso, o cofre funciona na mesma.
3. O cofre abre em **Palavras-passe**, vazio: «Sem passwords. Não há palavras-passe nesta cópia.»

![Cofre Web de demonstração aberto em Palavras-passe, vazio, com a barra lateral (Palavras-passe, Favoritos, Pastas) e o botão Nova password.](/media/web-cofre-vazio-pt-PT-1280.webp "Cofre vazio.")

4. Prime **Nova palavra-passe**. Preenche **Nome**, **Utilizador** e **Website** com valores inventados. O botão **Gerar uma palavra-passe** cria uma palavra-passe forte. Em **Pasta** podes escolher «Nova pasta…» e dar-lhe um nome; **Favorito** marca a estrela. Prime **Guardar**.

![Painel Nova palavra-passe do cofre Web com nome GitHub, utilizador pessoa-dev, uma palavra-passe gerada, website e a pasta Trabalho a ser criada.](/media/web-nova-password-formulario-pt-PT-1280.webp "O formulário Nova password preenchido.")

5. Escolhe a palavra-passe na lista. O detalhe mostra **Utilizador**, **Palavra-passe** (escondida), **Website** e botões para **Copiar o utilizador**, **Mostrar a palavra-passe**, **Copiar a palavra-passe** e **Abrir o website**.

![Lista com quatro palavras-passe fictícias e o detalhe da palavra-passe GitHub, com utilizador, palavra-passe escondida e website.](/media/web-lista-e-detalhe-pt-PT-1280.webp "Lista e detalhe.")

6. Prime **Copiar a palavra-passe**. Aparece «Palavra-passe copiada.» e a área de transferência é limpa passado algum tempo. Com o foco na lista ou no detalhe, as teclas **C** (copiar palavra-passe), **U** (copiar utilizador) e **N** (nova palavra-passe) fazem o mesmo; nunca atuam enquanto escreves num campo de texto.
7. Quando acabares, prime **Bloquear**. Para voltar, escreve a palavra-passe principal e prime **Desbloquear**.

Vê o percurso completo (criar e copiar):

```video
tutorial-criar-e-copiar-password
```

E o bloqueio e desbloqueio:

```video
web-bloquear-e-desbloquear
```

## Notas e documentos no cofre Web

```video
web-notas
```

```video
web-documentos
```

## Resultado esperado

Tens uma palavra-passe na lista, copiaste-a sem a escreveres e viste o cofre fechar e voltar a abrir. No cofre **real**, os dados ficam cifrados e sincronizados com a tua conta; na demonstração, desaparecem ao recarregar.

## Como é o cofre real

No cofre real, `/entrar` pede o email e depois a palavra-passe da conta e o código do Authenticator; só depois pede a **palavra-passe principal** para abrir o cofre. A palavra-passe principal cifra o cofre neste browser e nunca é enviada ao servidor.

![Ecrã Entrar no PocketVault, com o campo Email e os botões Continuar e Criar conta.](/media/web-entrar-email-pt-PT-1280.webp "Entrar: o primeiro passo pede o email.")

## Mais capturas

![Tutorial Primeiros passos do cofre Web, passo 1.](/media/web-primeiros-passos-1-pt-PT-1280.webp)

![Tutorial Primeiros passos, passo 2.](/media/web-primeiros-passos-2-pt-PT-1280.webp)

![Tutorial Primeiros passos, passo 3.](/media/web-primeiros-passos-3-pt-PT-1280.webp)

![Tutorial Primeiros passos, passo 4.](/media/web-primeiros-passos-4-pt-PT-1280.webp)

![Tutorial Primeiros passos, passo 5.](/media/web-primeiros-passos-5-pt-PT-1280.webp)

![Tutorial Primeiros passos, passo 6.](/media/web-primeiros-passos-6-pt-PT-1280.webp)

![Ecrã para criar o cofre Web (captura real do ecrã, com dados fictícios).](/media/web-criar-cofre-pt-PT-1280.webp)

![Cofre Web novo, ainda sem passwords.](/media/web-cofre-novo-pt-PT-1280.webp)

![Cofre Web com palavras-passe fictícias.](/media/web-cofre-com-passwords-pt-PT-1280.webp)

![Pesquisa no cofre Web (captura real do ecrã, com dados fictícios).](/media/web-pesquisa-pt-PT-1280.webp)

![Página Notas do cofre Web sem notas.](/media/web-notas-vazio-pt-PT-1280.webp)

![Editor de notas do cofre Web (captura real do ecrã, com dados fictícios).](/media/web-nota-editor-pt-PT-1280.webp)

![Nota guardada no cofre Web (captura real do ecrã, com dados fictícios).](/media/web-nota-guardada-pt-PT-1280.webp)

![Página Documentos do cofre Web sem documentos.](/media/web-documentos-vazio-pt-PT-1280.webp)

![Documento fictício guardado no cofre Web.](/media/web-documento-guardado-pt-PT-1280.webp)

![Cofre Web bloqueado, num ecrã de telemóvel.](/media/web-movel-bloqueado-pt-PT-390.webp)

![Cofre Web aberto num ecrã de telemóvel.](/media/web-movel-cofre-pt-PT-390.webp)

## Problemas comuns

- **Uma tecla não copia.** O foco tem de estar na lista ou no detalhe, não num campo de texto.
- **Os dados desapareceram.** Na demonstração é o comportamento esperado. No cofre real, não deve acontecer: ver [Resolução de problemas](resolucao-de-problemas.md).
- **Esqueci a palavra-passe principal.** Só o [kit de recuperação](../seguranca/kit-de-recuperacao.md) a repõe.


## Ver também

- [Guardar, copiar e editar palavras-passe](../cofre-local/guardar-copiar-e-editar-passwords.md)
- [Pastas e favoritos](../cofre-local/pastas-e-favoritos.md)
- [Usar o cofre Web e sincronizar com o Desktop](web-e-sincronizacao.md)
