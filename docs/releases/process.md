# Processo de releases e rollback

Este processo separa releases de Desktop, Web, extensão e Help Center. A evidência pública vem da GitHub Release oficial do produto correspondente; uma branch ou artefacto de CI não prova distribuição.

## Preparar uma release da aplicação

1. Comparar alterações integradas desde a última release distribuída. PRs, issues, labels e commits são candidatos para revisão, não notas finais.
2. Confirmar o comportamento implementado, plataforma, dependências, compatibilidade, segurança publicável e limitações com os testes aplicáveis.
3. Preparar release candidate e notas PT-PT/EN com categorias `added`, `changed`, `fixed`, `security`, `deprecated` e `removed`. Incluir apenas factos confirmados; usar “sem alterações publicáveis” quando apropriado.
4. Rever artefactos e digests num ambiente limpo. Confirmar assinatura quando aplicável e documentar explicitamente quando não existe.
5. Obter aprovação explícita do proprietário antes de criar tag definitiva, publicar release da aplicação ou disponibilizar download. As workflows manuais existentes não substituem essa autorização.

## Atualizar o Help Center

1. Após a distribuição oficial, adicionar um único registo a `catalog.yml`; manter id estável, versão SemVer quando adequada, data e metadados partilhados.
2. Confirmar GitHub Release, tag, prerelease, URL de cada ativo e SHA-256. `npm run validate:releases` e o build de produção fazem esta comparação à API oficial.
3. Rever ambos os idiomas. Traduções de artigos apontam ao digest exato da fonte PT-PT. Manter tradução ausente ou em revisão fora do build público.
4. Executar testes, build de produção e pré-visualização, inspeção de links, sitemap, robots, canonical, `hreflang`, CSP e exclusão de drafts.
5. Para publicação documental, confirmar destino e diretório, criar backup fora do webroot, guardar o pacote anterior e ensaiar o rollback. Preservar `web.config`, `iisstart.htm` e `.well-known`; não substituir o site inteiro sem inventário.
6. O build gera `/release-manifest.json` com ID de candidato, sem branch/commit privados e com SHA-256 dos ficheiros de payload; o hash do ZIP fica no sidecar. Antes do envio aprovado, atualizar o manifesto para o ID/data/status publicado do Help Center, marcar o destino publicado e voltar a verificar o pacote completo. Nunca enviar um manifesto `candidate` como release live.
7. Obter aprovação editorial e de publicação antes de enviar ficheiros. Não há publicação automática por CI. Após extração, comparar hashes do payload, verificar HTTPS/CSP/MIME/robots/sitemap, manifesto e rota de erro. Registar evidência sanitizada.

## Rollback

- Se o pacote novo falhar antes da troca, não o ativar; conservar o site corrente.
- Se falhar depois da troca, repor o backup verificado dos ficheiros anteriores no mesmo caminho, preservando a configuração IIS e `.well-known`; comparar hashes e confirmar as rotas críticas.
- Não apagar tags/releases públicas nem reescrever histórico. Para um artefacto de aplicação incorreto, suspender o download quando possível e publicar correção identificada, após aprovação; manter o registo do incidente e os hashes.
- A restauração do conteúdo estático não reverte DNS, certificados ou dados do cofre. Operações nesses componentes exigem o respetivo runbook e gate.

## Automação e limites atuais

O workflow `security-checks.yml` valida o portal, os metadados, os links do conteúdo, os diagramas e os artefactos gerados; não publica. As labels observadas no GitHub são escassas/inconsistentes, por isso não há geração automática de notas a partir de PRs/issues nem agrupamento por labels. Qualquer rascunho assistido por ferramenta requer revisão humana e evidência antes de entrar no catálogo.
