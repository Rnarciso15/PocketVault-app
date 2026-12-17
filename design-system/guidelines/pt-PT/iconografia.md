# Iconografia e terminologia (PT-PT)

Estado: 2026-12-13. Complementa o [guia](guia.md). Fonte de verdade dos desenhos: `PvIcon.*` em `src/PocketVault.App/Themes/Components.xaml` (Desktop). A Web replica-os em `src/PocketVault.Web/Client/ui/icons.js`.

## Família de ícones

Uma só família: traço (stroke) sobre grelha 24 × 24, cantos e terminações redondos, cor herdada do texto, sem preenchimento. Sem fonte de ícones nem imagens (CSP). Logótipos de marcas externas só em SVG oficial (`branding/services`, `generated/service-icons.svg`), nunca redesenhados.

| Funcionalidade | Nome (Desktop `PvIcon.` / Web `data-pv-icon`) | Notas |
|---|---|---|
| Gerador | `Sparkle` / `sparkle` | Referência; substitui o «dado» da Web |
| Cofre / palavras-passe | `Key` / `key` | Substitui a grelha da Web |
| Credencial (campo) | `Key` / `key` | |
| Definições | `Sliders` / `sliders` | Na Web a entrada «Conta e definições» usa `account` por ser conta e definições |
| Conta | — / `account` | |
| Segurança | `Shield` / `shield` | |
| Partilha | `Share` (definido; sem ecrã que o use) / `share` | Substitui `external` (que fica só para «abrir ligação externa») |
| Pesquisa | `Search` / `search` | |
| Editar | `Edit` / `pencil` | `pencil` já não representa «avaliar» |
| Copiar | `Copy` / `copy` | |
| Bloquear | `Lock` / `lock` | |
| Sincronizar | `Refresh` / `refresh` | |
| Apagar | `Trash` / `trash` | |
| Feedback | — / `chat` | |

Divergência documentada: a navegação da extensão (popup) tem a sua própria família e não foi alterada nesta passagem. O ícone `Family` do Desktop é histórico (a gestão familiar foi eliminada) e não deve ser usado.

## Terminologia PT-PT

- **palavra-passe** em todo o texto de interface (Desktop, Web, site, ajuda). **password** só em emails e extensão, por decisão confirmada do proprietário (2026-12-12; ver `docs/current-status.md`); não alterar sem nova decisão. Em EN: *password*.
- **cofre** (vault), **palavra-passe principal** (master password), **conta** só para a Cloud; uso local não tem conta.
- **Apagar** para itens do cofre (palavra-passe, nota, documento, pasta, linha/coluna). **Eliminar** só para a conta (irreversível). **Remover** para retirar de uma lista ou associação sem destruir o item.
- **Cópia de segurança** em texto corrido do site e da ajuda; «Backups» fica como nome curto da entrada de navegação do Desktop.
- **Bloquear** (não «trancar»), **Gerar** / **Gerador**, **Definições** (não «Configurações»).
- Capitalização de frase: só a primeira palavra e nomes próprios. Botões com verbo no infinitivo («Guardar», «Apagar nota»). Sem ponto final em botões, rótulos e títulos; reticências só quando abre um passo seguinte.
- Texto curto e orientado à ação: dizer o que acontece e o que fazer; sem explicações técnicas redundantes no ecrã (os detalhes vão para a ajuda).
- EN: *vault*, *master password*, *delete* (items) / *remove* (detach) / *delete account*; sentence case.
