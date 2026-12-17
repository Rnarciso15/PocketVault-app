# Plano editorial

## Regra de publicação

O estado padrão é `draft`. Só artigos com evidência, versão/cenário aplicável e revisão técnica podem ser promovidos. A lista abaixo usa estados editoriais, não estados do produto.

| Prioridade | Conteúdo | Tipo | Situação |
|---|---|---|---|
| P0 | O que é o PocketVault? | Conceptual | publicado para Desktop `0.5.3-beta.1`; verificar `validation-report.md` |
| P0 | Criar um cofre de teste | Tutorial | rascunho produzido com passos das páginas/capturas atuais; repetir na versão escolhida |
| P0 | Segurança e limites conhecidos | Segurança/limitações | rascunho produzido; revisão de segurança necessária antes de publicar |
| P0 | Backup local: conceito e cautelas | Guia | rascunho produzido, passos de UI pendentes |
| P0 | Password principal vs password da conta | Conceptual | rascunho produzido com fonte ADR; conta Desktop paga não implementada |
| P0 | Instalar Windows | Tutorial | pendente: validar instalador e fluxo em VM limpa; aviso do Windows explicado em rascunho 2026-11-11 (`seguranca/aviso-do-windows-ao-instalar`) |
| P0 | Criar entrada/password | Tutorial | rascunho 2026-11-10 (`comecar/criar-cofre-de-teste`): nomes lidos no código da master; ensaio em VM pendente |
| P0 | Importar CSV | Tutorial | rascunho 2026-11-11 (`comecar/importar-do-chrome-edge-firefox`, 0021): só Google Password Manager e Palavras-passe da Apple são suportados; ensaio em VM com CSV sintético pendente |
| P0 | MFA, perda de telemóvel e códigos de recuperação | Tutorial/solução | bloqueado até validar fluxo atual; recuperação de password mestra não presumir |
| P1 | Free e Lifetime Local | Comparação | pendente de licença/rights aplicáveis à versão distribuída |
| P1 | Pro Cloud e Família | Comparação | rascunho interno; não público até autoridade, quotas, membership e billing operacionais |
| P1 | Offline e sincronização | Conceptual/solução | tutorial Web e sincronização em rascunho 2026-11-10 (`comecar/web-e-sincronizacao`); serviço e direito Cloud por confirmar; E2E pendente |
| P1 | Extensão Chrome/Edge | Tutorial | rascunho 2026-11-10 (`comecar/extensao-do-browser`): popup do modo Web lido no código; instalação final e E2E por confirmar; modo local planeado |
| P1 | Notas e pastas | Tutorial | rascunho 2026-11-10 (`comecar/usar-pastas-e-notas`): depende de licença local para criar notas; documentos continuam pendentes |
| P1 | Criar e restaurar cópia de segurança | Tutorial | rascunho 2026-11-10 (`cofre-local/criar-e-restaurar-copia-de-seguranca`): ensaiar só em cofre sintético; conteúdo de documentos na cópia por confirmar |
| P2 | Conta, passkeys e suporte | Referência | pendente de validar recuperação e deployment |
| P2 | Estado de serviços e versões | Referência | rascunho 2026-11-11 (`comecar/estado-do-servico-e-novidades`, 0016); continua sem página de estado automática nem monitorização |

O objetivo de 20 artigos é um alvo de expansão, não uma quota. Nesta auditoria apenas se criam cinco rascunhos com evidência suficiente parcial; os restantes são tarefas de validação, não texto especulativo.

## Fase prioritária do beta — rascunhos de 2026-11-11

Todos em `draft`, sem tradução EN (só se traduz o que estiver pronto para publicar), com `sources` e secção «Por confirmar na aplicação». Ver o [plano de enriquecimento](enrichment-plan-2026-11-11.md).

| ID | Slug | Tema | Dependências / situação |
|---|---|---|---|
| 0013 | `seguranca/como-saber-que-e-mesmo-o-pocketvault` | Anti-phishing | endereços oficiais e texto do convite por fixar |
| 0014 | `seguranca/suspeito-que-fui-comprometido` | Resposta a suspeita de comprometimento | revisão de segurança; ecrã de dispositivos ligados não encontrado no código |
| 0015 | `seguranca/como-protegemos-os-teus-dados` | Limites reais e estado da revisão de segurança | atualizar quando a revisão externa (ADR-0074 #6) rever o parecer «NÃO APTO» |
| 0016 | `comecar/estado-do-servico-e-novidades` | Versões e estado do serviço | sem página de estado nem `CHANGELOG.md` |
| 0017 | `comecar/o-que-e-um-beta` | Beta e expectativas | abertura do beta |
| 0018 | `comecar/convites-contas-e-prazo-da-demonstracao` | Convites 14 dias, 5 dispositivos, demonstração 45 dias | **não implementado** (T29/T30); «quando estiver implementado» |
| 0019 | `comecar/pagamentos-de-teste-stripe-sandbox` | Pagamentos de teste | fluxo completo de compra de demonstração em validação; recolha de nome e NIF por implementar |
| 0020 | `comecar/sobre-o-projeto-academico` | Projeto académico | sem dados pessoais nem institucionais; licença do repositório por escolher |
| 0021 | `comecar/importar-do-chrome-edge-firefox` | Migração do Chrome (Edge por confirmar; Firefox não suportado) | ensaio com CSV sintético |
| 0022 | `comecar/importar-do-bitwarden` | Bitwarden: ainda não suportado | suporte sem data |
| 0023 | `comecar/importar-do-1password-e-lastpass` | 1Password e LastPass: não suportado oficialmente | ficheiro aceite só em parte por coincidência de colunas (ver nota abaixo) |
| 0024 | `comecar/importar-do-keepass` | KeePass/KeePassXC: `.kdbx` não suportado, CSV só em parte | idem |
| 0025 | `comecar/perguntas-frequentes` | FAQ (32 perguntas) | rever quando os artigos ligados forem promovidos |
| 0026 | `comecar/glossario` | Glossário | idem |

**Nota sobre o importador.** O importador (`ImportColumnMap.TryDetect`) identifica o formato só pelos nomes das colunas e ignora as desconhecidas. Um CSV do LastPass ou do KeePassXC pode, por coincidência de nomes, ser aceite sem as notas, o TOTP e os grupos, sem aviso. Os guias dizem-no e não recomendam o uso. Se se quiser suporte real, é trabalho de produto à parte (avisar de colunas ignoradas ou recusar).
