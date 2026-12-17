> Direção atual: [ADR-0046](decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md).

# PocketVault — visão geral

Revisto em 2026-10-15. Para o estado do produto, começa por [estado-atual.md](estado-atual.md).
Esta página serve para localizar os projetos e a documentação técnica.

## O produto

O PocketVault Desktop é uma aplicação Windows com um cofre local cifrado em
`%LOCALAPPDATA%\PocketVault`. A aplicação independente funciona offline e sem conta.
Passwords, pesquisa, pastas, favoritos, gerador, importação CSV, backups/restauro,
notas Markdown e documentos cifrados existem na Alpha.

O modelo separa Free, Lifetime Local e Pro Cloud. As fases 2A–2E e o mecanismo Lifetime offline 3A existem;
a Fase 3B aplica Lifetime Local às mutações Premium de notas/documentos e preserva leitura/exportação e sync
sob negação. O keyring de release está vazio: emissão comercial operacional e ativação por licença real não existem.
Ver [evidência da Fase 3B](licensing-phase3b-2026-10-15.md) e [limites da 3A](licensing-phase3a-2026-10-11.md).
O site estático em `marketing/` apresenta o produto em `pocketvault.org`, a alojar em Cloudflare ou MonsterASP, por decidir,
e anuncia instalador e compra como «brevemente». O cofre Web existente é separado deste site.

O azul e o P oficial estão integrados. O MSI instalado, a validação ponta a ponta da sincronização Desktop/Web, a preparação
de segurança e as condições comerciais continuam pendentes. `SECURITY.md` limita a Alpha a dados sintéticos.

## Mapa dos projetos

| Pasta | Responsabilidade |
|---|---|
| `src/PocketVault.Core` | Contratos, regras e formatos puros do cofre |
| `src/PocketVault.Application` | Casos de uso do Desktop, sessão, importação e segurança |
| `src/PocketVault.Infrastructure` | Criptografia, SQLite, backups, ficheiros e integração Windows |
| `src/PocketVault.App` | Interface WPF e composição dos serviços |
| `src/PocketVault.Sync` | Transporte HTTPS, registo Desktop, outbox, leitura/escrita e snapshots |
| `src/PocketVault.Web.Application` | Casos de uso e contratos do cofre Web |
| `src/PocketVault.Web.Infrastructure` | Persistência e adaptadores do Web |
| `src/PocketVault.Web` | Host e interface da aplicação Web |
| `marketing/` | Site público estático de apresentação, separado do cofre Web |
| `tests/`, `tools/`, `scripts/` | Testes sintéticos, ferramentas e operações de desenvolvimento |

As dependências apontam para dentro, conforme [architecture.md](architecture.md) e ADR-0034.
A App liga o transporte na raiz de composição; domínio e criptografia permanecem separados.
O código de sync foi integrado, com validação ponta a ponta pendente. G4/VPN não são requisitos.

## Segurança e dados

O formato usa Argon2id e AES-GCM. Não se altera criptografia ou persistência sem ADR,
migração versionada, backup e testes de compatibilidade. Passwords, chaves e texto
decifrado não são persistidos ou registados em logs. Ver [invariantes](security-invariants.md),
[modelo de ameaça](threat-model.md) e [formato do cofre](vault-format.md).

O segundo fator TOTP de controlo da aplicação é diferente de gerar códigos TOTP
para cada serviço guardado. A chave de recuperação atual exige a password principal;
não recupera uma password principal esquecida.

## Que documento ler

| Documento | Uso |
|---|---|
| [Estado atual](estado-atual.md) | Estado real, Grátis/Pro, bloqueios e decisões abertas |
| [Site e publicação](marketing-site.md) | Conteúdo público e publicação na MonsterASP |
| [ADR-0041](decisions/ADR-0041-site-publico-e-pro-lifetime.md) | Decisão comercial e funções Pro |
| [Contexto](project-context.md) e [arquitetura](architecture.md) | Objetivo e desenho técnico; consultar as emendas das ADRs |
| [Invariantes](security-invariants.md), [ameaças](threat-model.md), [revisão](security-review-20260929.md) | Regras, riscos e achados de segurança |
| [Formato](vault-format.md), [dados](data-model.md), [dependências](dependencies.md) | Referência de implementação |
| [Testes](testing-strategy.md), [shutdown](shutdown-lifecycle.md) | Validação e ciclo de vida |
| [Diário](current-status.md), [roadmap](roadmap.md) | Evidência cronológica; entradas antigas não definem o estado de hoje |
| [ADRs](decisions/) e [arquivo](archive/) | Decisões e documentação histórica |

Alguns documentos técnicos conservam descrições anteriores, por exemplo remoção de disco
ou uso numa pen. As decisões posteriores e o [estado atual](estado-atual.md) esclarecem essas
mudanças. Os relatórios datados são evidência histórica e não se reescrevem.

A visão geral anterior foi preservada no [arquivo](archive/overview-antes-2026-10-10.md).
