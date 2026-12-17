# Inventário de tarefas — 2026-12-04

Branch `feat/gratuito-sem-licenciamento` (60 commits à frente de `master`, **nada fundido nem publicado**). Direção: projeto académico gratuito e open source (Privacy, Security e Offline First); sem planos, Stripe, licenças nem Família. Distingue-se: **Implementado** (código no branch), **Testado** (executado nesta fase), **Integrado** (ligado ao produto e a documentação atualizada) e **Publicado** (em produção, Store ou GitHub público; nenhum item o está).

| Tarefa | Implementado | Testado | Integrado | Publicado | Notas |
|---|---|---|---|---|---|
| Remoção de licenciamento, Stripe, planos e Família | Sim | Sim (suites verdes) | Sim | Não | Migrações aditivas; nada apagado em histórico. |
| Apoio voluntário (Buy Me a Coffee) | Sim (Web, site, Ajuda; Desktop oculto) | Parcial | Sim | Não | URL oficial `buymeacoffee.com/pocketvault`; Desktop oculto até verificar a política da Store. |
| Partilha segura entre contas (ADR-0100) | Sim (servidor, Web, Desktop WPF) | Sim (39 integração, interoperabilidade JS↔C#, E2E com 2 contas) | Sim, **desligada por omissão** | Não | Ativação só com decisão do proprietário. |
| Desktop sem conta nem ativação | Sim | Sim (unitários 2221/2221; compilação) | Sim | Não | Falta arranque manual em Windows limpo. |
| Painel lateral Web alinhado com a pesquisa | Sim | Sim (testes de cliente) | Sim | Não | |
| Páginas de erro 404/500/503 e contingência IIS estática | Sim | Sim (`NotFoundPageTests`) | Sim | Não | |
| Quotas Cloud técnicas e níveis 70/85/95 | Sim | Sim | Sim | Não | Limites declarados do MonsterASP gratuito documentados. |
| Painel de administração | Adaptado ao novo modelo | Sim (suites admin) | Sim | Não | |
| ZIP determinístico da extensão (SHA-256) | Sim | Parcial | Parcial | Não | Instalação real no Chrome/Edge **não** feita. |
| Associação extensão ↔ Desktop, aviso e gestão nas Definições | Não | Não | Não | Não | Depende de ADR da ligação local (Native Messaging não escolhido, sem Registry); avaliação em `extension-local-ipc-assessment-2026-10-22.md`. |
| MSIX x64 | Modelo de manifesto e script | Não | Parcial | Não | Bloqueado: Windows SDK e Partner Center (dados oficiais). |
| Migração segura de instalações anteriores para a Store | Princípio documentado (nunca apagar `%LOCALAPPDATA%\PocketVault`) | Não | Não | Não | Depende do MSIX real. |
| Preparação open source e auditoria do histórico | Auditoria Gitleaks feita (13427615), AGPL-3.0 em avaliação | Sim (Gitleaks) | Parcial | Não | Visibilidade pública exige autorização. |
| Tutoriais PT/EN ilustrados e vídeos de instalação | Centro de Ajuda PT/EN sem planos | Parcial | Parcial | Não | Vídeos e capturas ensaiadas em Windows limpo por fazer. |
| Grafana k6 | Scripts em `scripts/loadtest` | Não nesta fase | n/a | n/a | `k6` não está instalado; instalar exige download autorizado. |
| Preparação MonsterASP | Candidato local de pré-produção anterior | Não nesta fase | n/a | Não | Plano/Termos a confirmar pelo proprietário. |

## Impedimentos que dependem do utilizador

- Partner Center (identidade e publisher oficiais) e Windows SDK para gerar e assinar o MSIX; certificação da Store.
- Windows Hello físico e Windows limpo para validação visual/manual.
- Chrome/Edge para instalar a extensão e gravar os vídeos.
- Decisão sobre o mecanismo de ligação local da extensão (ADR) antes do aviso no Desktop.
- Autorização para instalar o k6, para fundir em `master`, publicar, abrir o repositório e usar o MonsterASP.

## Regressão executada nesta fase (2026-12-04)

- **Web.IntegrationTests completa em SQL Server Docker:** 1154/1157 aprovados em 49 min 40 s; as 3 falhas são `ProductionLegacyMigrationRehearsalTests`, que exigem LocalDB e não o contentor. Repetidas em LocalDB privado e descartável: **6/6 aprovados**, instância apagada no fim.
- Unitários: 2221/2221. Node (`tests/client/*.test.js`): 663/663. Ensaios de migração de produção em LocalDB: 4/4. Build do App WPF: sucesso.
- Não executados nesta fase: k6, MSIX, instalação real da extensão, arranque manual em Windows limpo.

## Teste de carga local com k6 v2.4.0 (2026-12-04)

Instalado `GrafanaLabs.k6` 2.4.0 (winget, hash verificado). Corrido localmente com `Run-LoadTest.ps1 -Mode all -SeedRecords 50`: host em 127.0.0.1, LocalDB privada descartável (apagada no fim), dados sintéticos; nada contra MonsterASP ou produção.

- **k6 autenticado (100 VUs, rampa 30 s, 2 min):** 7648 pedidos (44,5/s), p50 3,8 ms, p95 17,4 ms, p99 60,9 ms, 0,00 % falhados.
- **k6 público (100 VUs):** 64 260 pedidos (385,8/s), p50 0,8 ms, p95 2,5 ms, p99 3,3 ms, 0,00 % falhados.
- **Verificador de fumo:** falhava por contar como erro o 503 `replica-busy` (limite de proteção `ReplicaReadGate`, 2 leituras simultâneas, com `Retry-After`). Corrigido em `scripts/loadtest/smoke-check.mjs` (passa a contá-lo à parte); repetição: **sem falhas**, 16 respostas 503 esperadas e 5 respostas 429.
- **Limites:** gerador e servidor na mesma máquina, sessões semeadas, só números comparativos; não são capacidade de produção nem do MonsterASP.
