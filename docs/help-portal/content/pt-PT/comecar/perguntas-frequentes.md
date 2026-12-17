---
id: PVH-ARTICLE-0025
title: Perguntas frequentes
slug: comecar/perguntas-frequentes
description: Respostas curtas às dúvidas mais comuns sobre instalação, conta, apoio ao projeto, privacidade, segurança e migração, com ligação aos artigos completos.
category: comecar
subcategory: primeiros-passos
tags: [faq, perguntas, dúvidas]
keywords: [perguntas frequentes, dúvidas, esqueci-me da palavra-passe, é seguro, preço]
synonyms: [FAQ, ajuda rápida, dúvidas comuns, entradas, credenciais, palavras-passe, como se faz]
intent: encontrar depressa uma resposta curta e a ligação para o artigo certo
type: faq
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: PARCIAL
product_version: esqueleto; respostas ligadas a rascunhos de 2026-11-11, sem versão distribuída confirmada
status: retired
reviewed: 2026-12-12
sources:
  - path: docs/help-portal/enrichment-plan-2026-11-11.md
    evidence: FAQ de cerca de 30 perguntas curtas ligadas aos tutoriais (Fase A)
  - path: docs/security-invariants.md
    evidence: base das respostas sobre palavra-passe principal, recuperação e limites de segurança
  - path: docs/decisions/ADR-0078-controlo-de-abuso-do-beta-publico-2026-11-11.md
    evidence: convites e limite de dispositivos
  - path: docs/decisions/ADR-0077-demonstracao-academica-sandbox-e-github-2026-11-11.md
    evidence: projeto académico de demonstração
  - path: docs/decisions/ADR-0074-decisoes-legais-e-comerciais-2026-11-11.md
    evidence: eliminação de conta por botão (quando implementado)
related: [PVH-ARTICLE-0026, PVH-ARTICLE-0017, PVH-ARTICLE-0015]
prerequisites: []
limitations: ["as respostas são curtas por desenho e remetem para os artigos", "várias funcionalidades referidas ainda não estão implementadas ou confirmadas, e vêm assinaladas", "as respostas devem ser revistas quando cada artigo ligado for promovido"]
changes: ["2026-11-11: esqueleto novo, em rascunho (fase prioritária do beta)", "2026-11-24: secção «Tutoriais e vídeos» com ligações aos novos artigos e aviso sobre respostas anteriores ao ADR-0092"]
---

Respostas curtas. O que ainda não existe diz-se. Para detalhes, segue a ligação.

> **Aviso.** Várias respostas abaixo foram escritas a 2026-11-11, antes da decisão de projeto académico sem comercialização (ADR-0092, 2026-11-17): onde falam de convites ou de limites, prevalece o que está em [Limites técnicos e quotas](limites-tecnicos.md). O PocketVault é gratuito e não tem planos nem pagamentos. Estão por rever.

## Tutoriais e vídeos

- **Como crio a conta na Web?** Em [Criar conta e registar-te na Web](criar-conta-na-web.md), com vídeo. Depois, confirma o email com a ligação que recebes.
- **Onde ficam as minhas palavras-passe (as «entradas»)?** Na secção **Palavras-passe** do cofre. [Guardar, copiar e editar palavras-passe](../cofre-local/guardar-copiar-e-editar-passwords.md) mostra o passo a passo no Desktop e na Web.
- **Posso experimentar o cofre Web sem conta?** Sim, com a demonstração que não guarda nada: [Primeiros passos no cofre Web](primeiros-passos-no-cofre-web.md).
- **Como organizo as palavras-passe por pastas e favoritos?** [Pastas e favoritos](../cofre-local/pastas-e-favoritos.md).
- **Posso guardar ficheiros no cofre?** Sim, em **Documentos** (até 250 MB cada): [Guardar documentos no cofre](../cofre-local/documentos-cifrados.md).
- **Como gero uma palavra-passe forte?** [Gerador de palavras-passe](../cofre-local/gerador-de-passwords.md).
- **Que atalhos de teclado existem?** [Atalhos de teclado](../cofre-local/atalhos-de-teclado.md).
- **E se esquecer a palavra-passe principal?** Só o [kit de recuperação](../seguranca/kit-de-recuperacao.md), se o tiveres preparado antes.
- **Como elimino a minha conta?** [Eliminar a conta](../seguranca/eliminar-a-conta.md).
- **Como dou a minha opinião?** [Enviar feedback](enviar-feedback.md).

## Começar

**1. O que é o PocketVault?**
Um gestor de palavras-passe e notas para Windows, com cofre local cifrado e Web opcional. [O que é o PocketVault?](o-que-e-pocketvault.md)

**2. Preciso de conta?**
Não para o cofre local. A conta só é precisa para a Web e a sincronização. [Convites, contas e dispositivos](convites-contas-e-dispositivos.md)

**3. Funciona sem Internet?**
Sim, o cofre local abre e funciona sem rede. [Cofre Web e sincronização](web-e-sincronizacao.md)

**4. Como crio o meu primeiro cofre?**
Abre o PocketVault, escolhe **Criar cofre** e define a palavra-passe principal. [Criar o primeiro cofre](criar-cofre-de-teste.md)

**5. O que é um beta?**
Uma versão que já se usa, mas ainda não está acabada. [O que é um beta e o que esperar](o-que-e-um-beta.md)

**6. Posso guardar já todas as minhas palavras-passe?**
Começa por credenciais de baixo risco. O parecer de segurança ainda não é favorável a dados reais. [Como protegemos os teus dados](../seguranca/como-protegemos-os-teus-dados.md)

## Instalação

**7. Porque é que o Windows avisa ao instalar?**
O instalador não tem assinatura de editor. Confirma o SHA-256 antes de continuar. [Porque o Windows avisa ao instalar](../seguranca/aviso-do-windows-ao-instalar.md)

**8. O Windows bloqueou o instalador sem opção de continuar. E agora?**
Pode ser o Smart App Control. Não te pedimos para o desligar. [Porque o Windows avisa ao instalar](../seguranca/aviso-do-windows-ao-instalar.md)

**9. Como sei que o instalador é o verdadeiro?**
Descarrega só do site oficial e compara o hash. [Como saber que é mesmo o PocketVault](../seguranca/como-saber-que-e-mesmo-o-pocketvault.md)

**10. Há versão para telemóvel ou Mac?**
Não. A Web é o paliativo; Android e iOS ficam fora desta fase. [O que é um beta](o-que-e-um-beta.md)

## Conta, convites e dispositivos

**11. Como entro no beta?**
Por convite enviado por email, quando estiver implementado. [Convites, contas e dispositivos](convites-contas-e-dispositivos.md)

**12. Quanto tempo vale o convite?**
14 dias e uma só utilização (decisão do proprietário, por implementar). [Convites, contas e dispositivos](convites-contas-e-dispositivos.md)

**13. Quantos dispositivos posso ligar?**
Um número limitado de clientes Desktop por conta (por omissão, 5 no beta). [Convites, contas e dispositivos](convites-contas-e-dispositivos.md)

**14. Que limites técnicos existem?**
A Cloud tem quotas técnicas iguais para todas as contas. [Limites técnicos e quotas](limites-tecnicos.md)

**15. Qual é a diferença entre a palavra-passe principal e a da conta?**
A principal abre o cofre; a da conta identifica-te no servidor. Têm de ser diferentes. [Password principal e palavra-passe da conta](../seguranca/password-principal-e-password-da-conta.md)

**16. Posso apagar a minha conta?**
Está previsto um botão com confirmação forte, quando estiver implementado. Até lá, pede ao suporte sem enviar segredos. [Pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md)

## Custo e apoio

**17. Isto custa dinheiro?**
Não. O PocketVault é gratuito e de código aberto, sem planos, subscrições nem pagamentos. [Apoiar o projeto](apoiar-o-projeto.md)

**18. Como posso apoiar o projeto?**
De forma voluntária, por uma ligação externa Buy Me a Coffee; o apoio não desbloqueia nada. [Apoiar o projeto](apoiar-o-projeto.md)

## Segurança e privacidade

**21. O servidor vê as minhas palavras-passe?**
Não o conteúdo do cofre, que chega cifrado. Vê a palavra-passe da conta e metadados. [Como protegemos os teus dados](../seguranca/como-protegemos-os-teus-dados.md)

**22. O PocketVault é «zero-knowledge»?**
Não usamos a expressão. Explicamos o que o servidor vê e o que não vê. [Como protegemos os teus dados](../seguranca/como-protegemos-os-teus-dados.md)

**23. Esqueci-me da palavra-passe principal. Podem repô-la?**
Não. Sem ela ou um kit de recuperação, não se abre o cofre. [Segurança e limites conhecidos](../seguranca/seguranca-e-limites.md)

**24. Perdi o telemóvel com o Authenticator. O que faço?**
Usa um código de recuperação de uso único, se o gerares antes. Ele recupera a conta, não o cofre. [Cofre Web e sincronização](web-e-sincronizacao.md)

**25. Suspeito que me invadiram. O que faço primeiro?**
Muda as palavras-passe críticas num dispositivo limpo e termina as sessões. [Suspeito que fui comprometido](../seguranca/suspeito-que-fui-comprometido.md)

**26. O PocketVault recolhe dados de utilização?**
O código lido não tem análise nem publicidade. Está prevista uma contagem anónima que só tu ativas, quando existir. [Como protegemos os teus dados](../seguranca/como-protegemos-os-teus-dados.md)

**27. O que posso enviar ao suporte?**
Descrição, versão e passos com dados fictícios. Nunca palavras-passe, códigos, cofre ou CSV. [Pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md)

## Cópias de segurança e migração

**28. Como faço uma cópia de segurança?**
Em **Backups**, prime **Criar backup**. É um backup completo, com documentos. [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md)

**29. De onde posso importar palavras-passe?**
Do Chrome (Google Password Manager) e das Palavras-passe da Apple. Bitwarden, 1Password, LastPass e KeePass ainda não são suportados. [Importar do Chrome, Edge ou Firefox](importar-do-chrome-edge-firefox.md)

**30. Depois de importar, o que faço ao ficheiro CSV?**
Apaga-o e esvazia a reciclagem: tem as palavras-passe em claro. [Importar do Chrome, Edge ou Firefox](importar-do-chrome-edge-firefox.md)

**31. Onde vejo as versões e as novidades?**
Na secção de versões do Centro de Ajuda. [Estado do serviço e novidades por versão](estado-do-servico-e-novidades.md)

**32. Quem faz o PocketVault?**
Uma pessoa, como projeto académico independente. [Sobre o projeto académico](sobre-o-projeto-academico.md)

## Não encontraste a resposta?

Consulta o [Glossário](glossario.md) ou pede ajuda sem enviar segredos.
