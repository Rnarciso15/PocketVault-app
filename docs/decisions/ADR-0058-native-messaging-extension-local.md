# ADR-0058 — Registo limitado de Native Messaging para a extensão local

**Estado: proposta para revisão; não aceite nem implementada.** Data: 2026-10-22.

## Contexto

A extensão deve aceder ao cofre Desktop por ação explícita, sem Internet ou conta Cloud. Chrome e Edge em Windows descobrem hosts Native Messaging através do Registry. A regra atual de AGENTS.md proíbe escritas no Registry pela aplicação e não autoriza este registo por instalador. A direção de produto não aprovou uma exceção; o proprietário concordou em preparar esta proposta para revisão. A experiência sintética de ocupação de porta mostrou que um listener falso pode receber uma associação enviada por HTTP: porta, Origin e CORS não autenticam o Desktop.

## Decisão proposta

Sujeita a aprovação técnica explícita, permitir **apenas ao instalador oficial** criar, atualizar e remover os valores necessários à descoberta do host nativo PocketVault em HKCU para Chrome e Edge. A aplicação e o host não escrevem no Registry. Sem alteração de políticas do browser, arranque automático ou outras chaves. O manifesto e executável pertencem ao payload instalado; o valor predefinido aponta para o manifesto correspondente. Sem passwords, chaves, códigos ou dados do cofre no Registry ou manifesto.

O manifesto limita `allowed_origins` aos IDs exatos das extensões oficiais aprovadas para cada distribuição; sem wildcards. IDs, assinatura, locais exatos e versão suportada serão verificados antes da distribuição, não inventados neste ADR. A instalação por utilizador não deve exigir privilégios administrativos. Upgrade, reparação, falha e desinstalação só devem remover ou substituir registos cuja propriedade e valor correspondam à instalação; conflitos falham fechados. Testar em utilizador e perfis descartáveis, sem alterar perfis reais. Não considerar as entradas MSI próprias do Windows Installer como autorização para este registo.

Esta exceção modifica a regra do projeto somente após aceitação formal e atualização explícita de AGENTS.md e documentação aplicável. Este documento não altera a regra, não autoriza instalação ou escrita no Registry, nem é uma decisão de distribuição.

## Condições e limites

Native Messaging assegura o encaminhamento e allowlist pelo browser, não prova que um executável iniciado diretamente veio do browser nem identifica por si só um perfil. O host não tem acesso direto ao cofre ou a chaves; a autenticação e autorização do canal host–Desktop, a associação por perfil e o limite perante processos no mesmo utilizador exigem desenho e revisão independentes. Não confiar apenas em argumentos, PID, Origin, nome do pipe ou ACL do mesmo utilizador. Sem solução revista e ensaiada para estas fronteiras, a ponte permanece bloqueada.

O protocolo do browser usa framing nativo e JSON UTF-8; impor limites inferiores próprios antes de alocar, validar mensagens e nunca escrever segredos em logs, argumentos ou stdout fora do protocolo. Nenhum novo algoritmo criptográfico ou formato do cofre é aprovado. Conferir especificação e comportamento das versões suportadas antes de implementar.

## Alternativas

Loopback HTTP: não aprovado; a prova sintética revelou apropriação de porta, e autenticação bidirecional continua sem demonstração. Registo manual pelo utilizador: altera o Registry e desloca o risco operacional; não contorna a regra. Adiar integração: mantém a regra, mas não satisfaz a funcionalidade local. Native Messaging com exceção delimitada é a proposta, sujeita aos gates acima.

## Referências

- https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging
- https://learn.microsoft.com/en-us/microsoft-edge/extensions/developer-guide/native-messaging
- `documento interno`