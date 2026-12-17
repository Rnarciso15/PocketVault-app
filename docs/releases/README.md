# Catálogo público de versões

`catalog.yml` é a fonte única dos dados de releases apresentados no Help Center. O `CHANGELOG.md` da raiz (2026-11-11) é o registo de desenvolvimento do repositório, com entradas provisórias antes da distribuição; as duas fontes atualizam-se no mesmo passo do [processo de release](../github/release-process.md), e só o catálogo exige evidência de distribuição oficial. O build gera `/pt-PT/versoes/` e `/en/releases/` a partir do mesmo catálogo; não manter `CHANGELOG.md` separado com os mesmos dados.

Só registar uma versão após existir evidência de distribuição oficial. Manter ciclos Desktop, Web, extensão e Help Center distintos. As notas localizadas partilham ID, tag, data, plataforma, links e hashes; cada idioma contém apenas texto editorial localizado. As categorias normalizadas são `added`, `changed`, `fixed`, `security`, `deprecated` e `removed`.

Antes de aceitar uma alteração, executar na pasta `docs/help-portal/site/`:

```powershell
npm run validate:releases
npm test
npm run build
npm run build:preview
```

O build de produção exige rede e confirma tag, data, estado prerelease e digest do ativo na API oficial do GitHub. A pré-visualização local pode conter rascunhos, mas tem `noindex` e não é publicável. Processo completo e rollback: [process.md](process.md) (PT-PT) e [process.en.md](process.en.md) (EN).
