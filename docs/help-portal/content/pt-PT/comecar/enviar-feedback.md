---
id: PVH-ARTICLE-0050
title: Enviar feedback
slug: comecar/enviar-feedback
description: "Como contar o que correu bem ou mal no PocketVault pelo formulário de feedback, o que podes preencher e o que nunca deves enviar."
category: comecar
subcategory: conta-e-web
tags: [tutorial, feedback, sugestões, problemas, avaliação]
keywords: [feedback, enviar feedback, sugestão, reportar problema, avaliação, comentário, formulário]
synonyms: [dar opinião, reportar um erro, contactar, dizer o que correu mal, testemunho, avaliar a aplicação]
intent: enviar feedback sem partilhar dados do cofre
type: how-to
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: build não confirmada; textos da master 19521cae (2026-11-24)
status: published
reviewed: 2026-12-05
sources:
  - path: marketing/feedback/index.html
    evidence: formulário de feedback (categoria, comentário obrigatório, avaliações opcionais, nome e email opcionais, publicação opcional)
  - path: src/PocketVault.App/Views/SettingsView.xaml
    evidence: «Enviar feedback» nas Definições do Desktop («Abrir formulário»; não envia dados do cofre e não precisas de conta)
  - path: docs/decisions/ADR-0096-kpis-agregados-e-feedback-no-cofre-2026-11-18.md
    evidence: feedback no cofre Web e no Desktop; submissões não são participantes únicos
related: [PVH-ARTICLE-0007]
prerequisites: [um browser; nada mais (não precisas de conta)]
limitations: ["lido no código e na página; não ensaiado num serviço alojado", "feedback voluntário não representa todos os utilizadores"]
changes: ["2026-11-24: artigo novo, em rascunho"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Resumo

O formulário de feedback é **privado** e **não precisa de conta**. Serve para contares um problema, uma sugestão ou a tua experiência. **Não envies palavras-passe, códigos de recuperação, chaves de segurança nem informações confidenciais do teu cofre.**

## Onde encontrar

- **Desktop:** em **Definições**, na secção **AJUDA-NOS A MELHORAR**, prime **Abrir formulário**. Abre o browser; não envia dados do cofre.
- **Cofre Web:** na barra lateral, **Enviar feedback**.
- **Site:** a página **Feedback** do site do PocketVault.

## Passos

1. Escolhe **O que queres partilhar?**: **Um problema**, **Uma sugestão** ou **A minha experiência**.
2. Escreve o **Comentário** (obrigatório, até 4 000 caracteres). Não incluas dados confidenciais.
3. Se quiseres, dá uma **Avaliação global** e avalia aspetos como facilidade de utilização, rapidez, design e funcionalidades (1 a 5 estrelas). Responde só ao que já experimentaste: podes deixar o resto em «Não responder / não se aplica».
4. Opcionalmente, indica a **Versão da aplicação** e a **Plataforma**. É informação indicada por ti e não é verificada; não são pedidos identificadores do dispositivo.
5. Opcionalmente, deixa um **Nome ou pseudónimo** e um **Email** (só para te podermos responder).
6. Em **Publicação opcional**, só autorizas publicar o comentário (e, à parte, o nome) se quiseres. Nenhuma opção é necessária para enviar. O email nunca é publicado.
7. Envia o formulário.

Gravação real da Web (dados fictícios): o assistente de avaliação em seis perguntas, sem conta.

```video
web-avaliacao
```

Gravação real do Desktop (dados fictícios): «Definições» → «Sobre»: «Partilhar a minha opinião», «Abrir suporte» e o apoio voluntário (ligação externa opcional).

```video
app-avaliacao-suporte
```

## Resultado esperado

O feedback é recebido e lido para melhorar o PocketVault. Se deixaste email, podem responder-te. Se autorizaste a publicação, recebes um código para retirares o consentimento.

## Problemas comuns

- **O formulário diz para ativar o JavaScript.** O envio usa JavaScript para a proteção de segurança do formulário. Ativa-o neste site.
- **Quero contar um problema com os meus dados.** Descreve o que viste, sem colar palavras-passe, códigos ou capturas com dados reais. Ver [Como pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md).
- **Enviei por engano um dado sensível.** Altera de imediato a palavra-passe em causa; o formulário não deve receber segredos.

## Por confirmar na aplicação

- A mensagem de confirmação depois de enviar.
- A localização exata de **Enviar feedback** no cofre Web (a barra lateral mostra a ligação na demonstração).

## Ver também

- [Como pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md)
- Sobre o projeto académico
