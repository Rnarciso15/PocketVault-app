---
id: PVH-ARTICLE-0015
title: Como protegemos os teus dados e os limites reais
slug: seguranca/como-protegemos-os-teus-dados
description: Explica em linguagem simples o que o PocketVault cifra, o que o servidor vê, o que não promete e em que estado está a revisão de segurança.
category: seguranca
subcategory: modelo-de-seguranca
tags: [segurança, cifragem, privacidade, limites, revisão de segurança]
keywords: [zero-knowledge, cifrado no cliente, metadados, parecer de segurança, pentest]
synonyms: [é seguro, o servidor vê as minhas palavras-passe, confiança]
intent: perceber o que está protegido, o que não está e o estado real da revisão de segurança
type: security
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: checkout da integração final de 2026-11-10; sem versão distribuída confirmada
status: retired
reviewed: 2026-11-11
sources:
  - path: docs/security-invariants.md
    evidence: o cofre é cifrado no cliente; o servidor não recebe a chave nem o texto legível; a palavra-passe da conta chega ao servidor; o servidor pode omitir ou reverter dados cifrados; um cliente Web entregue por um servidor comprometido pode capturar segredos
  - path: docs/security/POCKETVAULT_SECURITY_AUDIT.md
    evidence: parecer de 2026-10-28 «NÃO APTO para produção com dados reais»; cobertura parcial; defesas relevantes e achados por corrigir
  - path: docs/decisions/ADR-0074-decisoes-legais-e-comerciais-2026-11-11.md
    evidence: decisão #6, uma revisão externa que reveja o parecer é pré-requisito de abertura do beta
  - path: docs/decisions/ADR-0075-posicionamento-e-prioridades-de-produto-2026-11-11.md
    evidence: não usar «zero-knowledge» sem qualificação enquanto o parecer for «NÃO APTO»
  - path: docs/help-portal/content/pt-PT/seguranca/seguranca-e-limites.md
    evidence: limites já documentados para o utilizador
  - path: docs/decisions/ADR-0078-controlo-de-abuso-do-beta-publico-2026-11-11.md
    evidence: formulação «sem telemetria, exceto contagem anónima opcional que tu ativas», só quando existir
related: [PVH-ARTICLE-0003, PVH-ARTICLE-0004, PVH-ARTICLE-0013]
prerequisites: []
limitations: ["o parecer de segurança é de 2026-10-28 e está por rever", "este texto descreve o desenho e não prova a sua eficácia", "a versão distribuída não foi confirmada", "a lista de metadados pode estar incompleta"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta); complementa «Segurança e limites conhecidos»"]
---

## Objetivo

Dizer o que o PocketVault faz para proteger os teus dados, o que **não** faz e em que ponto está a revisão de segurança. Preferimos mostrar os limites a prometer o que não conseguimos provar.

> **Rascunho com parecer a rever.** O último parecer de segurança do projeto, de 2026-10-28, conclui «não apto para produção com dados reais». O beta só abre depois de uma revisão externa que reveja esse parecer (decisão do proprietário). Este artigo tem de ser atualizado com o resultado dessa revisão antes de ser publicado.

## O que está protegido (segundo o desenho)

- **O cofre é cifrado antes de ser guardado.** No Desktop, o cofre fica em `%LOCALAPPDATA%\PocketVault`, cifrado com uma chave derivada da tua **palavra-passe principal** (Argon2id e AES-256-GCM, segundo a auditoria).
- **A palavra-passe principal não sai do teu dispositivo.** Não a pedimos, não a guardamos e não a podemos repor.
- **Na Web e na sincronização, o servidor guarda dados cifrados.** A cifragem e a decifragem acontecem no teu Desktop ou no teu browser. O servidor não recebe a chave do cofre nem os campos em texto legível.
- **Recuperar a conta não recupera o cofre.** Não existe chave-mestra, nem «porta traseira», nem acesso administrativo ao conteúdo decifrado.
- **Os tokens e códigos de sessão são guardados como hash** no servidor, e o início de sessão exige um segundo fator (Authenticator).

## O que não está protegido, ou não prometemos

1. **Não dizemos «zero-knowledge».** A expressão esconde detalhes importantes. Em concreto:
   - o servidor recebe a **palavra-passe da conta** quando a escreves (guarda um hash). Se usares o mesmo texto como palavra-passe principal, o servidor passa a receber a palavra-passe principal. **Usa duas palavras-passe diferentes** (ver [Password principal e palavra-passe da conta](password-principal-e-password-da-conta.md));
   - o servidor vê **metadados**: a que conta pertence cada cofre, tipos e tamanhos dos registos, revisões e horários das alterações.
2. **Um servidor comprometido pode servir código malicioso.** A Web é entregue pelo servidor. Se o servidor fosse comprometido, poderia servir uma página que tentasse capturar o que escreves. A política de segurança de conteúdo reduz alguns riscos, mas não os elimina. O Desktop não depende disto para abrir o cofre.
3. **O servidor pode apagar, repetir ou reverter dados cifrados.** O protocolo atual não oferece prova criptográfica contra a reversão de dados.
4. **Malware no teu computador** pode ver o ecrã, o teclado, a área de transferência e o que está desbloqueado. Cifrar não protege um computador comprometido.
5. **Quem tiver os ficheiros do cofre e a password principal** abre-os. Uma password principal fraca facilita ataques offline.
6. **O instalador do Desktop não está assinado** no arranque do beta (ver Porque o Windows avisa ao instalar).

## Estado da revisão de segurança

| Ponto | Estado |
|---|---|
| Revisão interna estática e testes locais | Feita em 2026-10-28; parecer «não apto para dados reais»; cobertura parcial; achados registados |
| Correção dos achados | Em curso no repositório; este artigo não afirma que estejam todos corrigidos |
| Revisão externa independente (pentest) | **Por fazer.** É condição para abrir o beta público |
| Certificação de conformidade (por exemplo ASVS) | Não existe |

Dependências sem avisos conhecidos e testes verdes **não** equivalem a ausência de vulnerabilidades. Se a revisão externa encontrar problemas graves, o beta não abre até serem corrigidos.

## Telemetria e dados de utilização

O Desktop funciona sem rede. O código lido não contém análise de utilização nem publicidade. A nossa intenção, registada numa decisão do proprietário, é manter «sem telemetria, exceto uma contagem anónima opcional que tu ativas», e **só quando essa contagem existir**. Hoje não existe. A verificação de atualizações faz pedidos de rede (por confirmar o conteúdo exato).

## O que podes fazer por ti

- Usa uma **palavra-passe principal longa e única** e **não a reutilizes** como palavra-passe da conta.
- Guarda o **kit de recuperação** e as **cópias de segurança** fora do computador (ver [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md)).
- No beta, **começa por dados de teste** ou por credenciais de baixo risco. Não guardes ainda as credenciais de que não podes prescindir (banco, email principal).
- Mantém o Windows e o antivírus atualizados e bloqueia o cofre quando te afastares.

## Por confirmar na aplicação

- Resultado da revisão externa e o parecer atualizado.
- Lista completa de metadados que o servidor vê.
- Conteúdo exato do pedido de verificação de atualizações.
- Se a versão distribuída corrige os achados do parecer de 2026-10-28.

## Artigos relacionados

- [Segurança e limites conhecidos](seguranca-e-limites.md)
- [Password principal e password da conta](password-principal-e-password-da-conta.md)
