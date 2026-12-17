---
id: PVH-ARTICLE-0048
title: Kit de recuperação do cofre
slug: seguranca/kit-de-recuperacao
description: "Como criar o kit de recuperação do Desktop em três passos, onde o guardar e como usá-lo se esqueceres a palavra-passe principal; sem ele, uma palavra-passe principal esquecida não se recupera."
category: seguranca
subcategory: conta-e-recuperacao
tags: [tutorial, recuperação, kit, palavra-passe principal, segurança]
keywords: [kit de recuperação, código de recuperação, esqueci a palavra-passe principal, recuperar cofre, Criar kit, Guardar num ficheiro, Imprimir, Verificar código]
synonyms: [recovery kit, perdi a palavra-passe, redefinir palavra-passe principal, código de emergência, recuperar acesso, nova palavra-passe principal]
intent: criar o kit antes de precisares e saber usá-lo se perderes a palavra-passe principal
type: how-to
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "estado de 2026-12-16 (ramo integracao-ux-2026-12-05); diálogo do kit em três passos da fase UX de 2026-12-12"
status: published
reviewed: 2026-12-16
sources:
  - path: docs/ux-fase2-funcional-2026-12-05.md
    evidence: kit obrigatório em cofres novos, passos de gerar e de guardar e confirmar, ficheiro .txt opcional, declaração do utilizador, marca local de regresso e verificação do kit em cofres existentes
  - path: src/PocketVault.App/Views/RecoveryKitDialog.xaml
    evidence: diálogo «Kit de recuperação» com «Guardar num ficheiro…», «Imprimir…», declaração, «Voltar» e «Bloquear o cofre e fazer isto mais tarde»
  - path: src/PocketVault.App/Views/RecoveryKitView.xaml
    evidence: 'Definições › Segurança: «Criar kit…», «Kit ativo», «Verificar código»'
  - path: src/PocketVault.App/Views/LockedView.xaml
    evidence: ligação «Tenho um código de recuperação do cofre» no ecrã Abrir cofre
  - path: docs/decisions/ADR-0057-offline-vault-recovery-kit.md
    evidence: formato do kit, recuperação restrita e que o kit não é uma cópia de segurança
related: [PVH-ARTICLE-0004, PVH-ARTICLE-0029, PVH-ARTICLE-0049, PVH-ARTICLE-0009]
prerequisites: [o Desktop com o cofre desbloqueado; a palavra-passe principal; um sítio seguro fora do computador para guardar o código (papel ou pen USB)]
limitations: ["lido no código e nos renders; o ensaio completo (criar o kit, perder a palavra-passe e recuperar) não foi feito numa instalação limpa", "o código do kit nunca deve ser enviado a ninguém, nem fotografado ou guardado em contas na nuvem", "a Web não tem kit de cofre: os códigos de recuperação do login são do segundo fator da conta", "o PocketVault não consegue saber onde guardaste o código nem se esse local é seguro"]
changes: ["2026-12-16: reescrito para o kit em três passos (obrigatório em cofres novos), com ficheiro, impressão e verificação do kit guardado", "2026-11-24: artigo novo, em rascunho"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo: confirma sempre o que vês no ecrã.

## Resumo

O **kit de recuperação** é um código que te permite **definir uma nova palavra-passe principal sem email**. Se esqueceres a palavra-passe principal e não tiveres o kit, o conteúdo do cofre **não se recupera**: ninguém, nem o PocketVault, o consegue abrir por ti. **Quem tiver o código pode ler o teu cofre** (se também tiver uma cópia dele); trata o código como a própria palavra-passe.

O kit **não é uma cópia de segurança**: não guarda as tuas palavras-passe. Para isso, ver [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md).

## Quando o kit é pedido

- **Num cofre novo, o kit é obrigatório.** Depois de definires a palavra-passe principal (e a chave de recuperação do segundo fator, se ativares), aparece o diálogo **Kit de recuperação** por cima do cofre. Não há como o saltar: a única saída é **Bloquear o cofre e fazer isto mais tarde**, e o passo volta a aparecer da próxima vez que abrires o cofre. Nada se apaga e o cofre nunca fica inacessível.
- **Num cofre já existente**, o acesso não muda. Podes criar o kit quando quiseres em **Definições › Segurança**, na secção **Kit de recuperação do cofre**, com o botão **Criar kit…**.

![Definições do Desktop, separador Segurança: Palavra-passe principal, Verificação em dois passos e a secção Kit de recuperação do cofre, com o botão Criar kit.](/media/desktop-seguranca-pt-PT-1180.webp "Definições › Segurança: sem kit, o ecrã avisa que uma palavra-passe esquecida não se recupera. Dados de teste.")

## Criar o kit em três passos

1. **Gerar.** Escreve a **palavra-passe principal**. O PocketVault cria um código no teu computador e mostra-o **uma única vez**.
2. **Guardar.** Guarda o código **fora deste computador**: impresso em papel (**Imprimir…**, abre a impressão do Windows) ou num ficheiro de texto (**Guardar num ficheiro…**) numa pen USB. O ficheiro é opcional e é um segredo em claro: guarda-o numa pen que fique em local seguro e nunca na pasta de dados do PocketVault (a aplicação recusa essa pasta). **Não tires uma captura de ecrã** nem o envies por email ou chat.
3. **Confirmar.** Escreve outra vez o código completo, marca **Guardei o código num local à minha escolha.** e escreve de novo a palavra-passe principal. Prime concluir. O estado passa a **Kit ativo** e o PocketVault cria uma cópia de segurança de proteção antes de alterar o cofre.

O PocketVault verifica que **escreveste o código corretamente** (e, se guardaste um ficheiro, que foi gravado e relido sem diferenças). Não consegue verificar **onde** o guardaste: a declaração é tua.

Se cancelares, se a gravação do ficheiro falhar (pasta inexistente, sem permissão, disco cheio) ou se escolheres a pasta de dados do PocketVault, o passo não fecha: lê a mensagem, tenta outra vez ou transcreve o código à mão. Se a ativação falhar, o cofre mantém o estado anterior e o próximo código é novo.

Para **renovar** o kit (por exemplo, se achares que o código foi visto), repete o processo em **Definições › Segurança**. Cópias antigas do cofre continuam a abrir com o código antigo: não há revogação retroativa.

## Verificar que o kit guardado funciona

Em **Definições › Segurança**, com o kit ativo, usa **Verificar o kit guardado (não altera nada)**: escreve o código que guardaste e prime **Verificar código**. Confirma que esse código abre o kit ativo, sem renovar o kit nem mudar a palavra-passe.

## Usar o kit se esqueceres a palavra-passe principal

1. No ecrã **Abrir cofre**, prime **Tenho um código de recuperação do cofre**.

![Ecrã Abrir cofre do Desktop com o campo Palavra-passe principal, o botão Abrir cofre e a ligação Tenho um código de recuperação do cofre.](/media/desktop-abrir-cofre-pt-PT-1180.webp "Abrir cofre: a ligação do kit está por baixo do botão. Dados de teste.")

2. Escreve o código completo e define uma **palavra-passe principal nova**. Marca a declaração de que guardaste o código do novo kit.
3. A aplicação confirma «Palavra-passe e kit atualizados.» Abre o cofre com a palavra-passe nova. A recuperação **substitui a palavra-passe e o kit** (o código antigo deixa de servir) e remove os fatores de segurança locais, por exemplo a verificação em dois passos, que tens de voltar a inscrever.

## Resultado esperado

Com o kit ativo e o código guardado em segurança, consegues voltar ao teu cofre sem a palavra-passe principal e sem pedir nada a ninguém. Sem o kit, esse caminho não existe.

## Problemas comuns

- **«Não foi possível preparar o kit. Confirma a palavra-passe e se o cofre é local.»** O kit só existe em cofres locais (sem sincronização ligada). Confirma a palavra-passe principal.
- **«Não foi possível ativar o kit. O cofre manteve o estado anterior.»** Tenta outra vez; o cofre não foi alterado.
- **Perdi o código do kit e a palavra-passe principal.** Não há recuperação possível. Uma [cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md) também precisa da palavra-passe principal desse momento.
- **Quem tem o código?** Quem o tiver, com uma cópia do cofre, consegue lê-lo. Não o ponhas em emails, chats, fotografias nem na nuvem.
- **Na Web.** A Web **não tem kit de cofre**: os códigos de recuperação do login recuperam o segundo fator da conta, não o cofre.

## O que ainda não foi ensaiado

- O ensaio completo (criar, esquecer a palavra-passe, recuperar) numa instalação limpa.
- O texto exato dos erros de um código inválido.

## Ver também

- [Palavra-passe principal e palavra-passe da conta](password-principal-e-password-da-conta.md)
- [Assistente de primeiros passos](../comecar/assistente-de-primeiros-passos.md)
- [Eliminar a conta](eliminar-a-conta.md)
