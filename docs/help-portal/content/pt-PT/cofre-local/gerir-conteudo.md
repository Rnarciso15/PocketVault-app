---
id: PVH-GUIDE-0004
title: "Guardar, organizar e proteger o conteúdo do cofre"
slug: cofre-local/gerir-conteudo
description: "Rotina para palavras-passe, notas, documentos e bloqueio automático."
category: cofre-local
subcategory: passwords-e-notas
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.App/Views/SettingsView.xaml
    evidence: Comportamento e âmbito da funcionalidade
related: [PVH-GUIDE-0011]
---

## Criar e encontrar uma credencial
1. Abre o cofre e escolhe a ação de criar uma palavra-passe.
2. Dá-lhe um nome fácil de encontrar. Guarda também o nome de utilizador e o endereço exato do serviço.
3. Para uma conta nova, usa o gerador e confirma primeiro que o serviço aceitou a palavra-passe. Guarda a entrada e verifica se aparece na lista.
4. Usa pastas para grupos de trabalho e favoritos para o que utilizas mais. Quando editares ou eliminares uma entrada, confirma o serviço e o utilizador antes de guardar.

## Notas, documentos e importação
Para notas e documentos, usa a área própria. Confirma o limite da tua versão antes de tentar guardar ficheiros grandes. Se importares um CSV, experimenta com poucas entradas fictícias, revê duplicados e confirma os títulos e campos. Um CSV exportado pode conter informação em claro. Guarda-o apenas numa pasta protegida durante a transferência.

## Bloqueio e funcionamento offline
Configura o bloqueio automático nas definições quando disponível. Bloqueia manualmente antes de te afastares e evita copiar segredos para aplicações que sincronizam a área de transferência. O cofre local pode continuar acessível offline sem Internet. Confirma que consegues abrir o cofre e ler uma entrada de teste antes de viajares.
