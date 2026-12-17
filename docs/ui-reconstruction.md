# Alpha 0.2 visual reconstruction

## WPF — consistência de cores e estados (Fase 4 parcial, 2026-10-08)

`MissingDocumentsDialog` usa os recursos partilhados `Pv.WarningSubtle`, `Pv.Warning` e `Pv.Button.DangerFill`; o accent WPF-UI no arranque lê `Pv.Accent.Color`. Mantêm-se o tema dark, o acento violeta e a hierarquia existentes. O raio de controlos Web (10 px face ao token comum de 6 px) e a consolidação de estilos de títulos foram deliberadamente deixados para decisão separada.

## WPF — janela compacta e DPI (Fase 3 concluída sem alterações, 2026-10-08)

A revisão não confirmou um problema material que justificasse alterar a sidebar fixa de 200 DIP, `MinWidth` ou `MinHeight`; a decisão foi manter a estrutura atual. As renderizações sintéticas em DIP e escalas configuradas não substituem a validação em monitor real. Permanecem por validar fisicamente DPI elevado, movimento entre monitores com DPI diferente, leitor de ecrã, toque e estados nativos WPF-UI em runtime. Fluxos que exijam o cofre real não são automatizados.

## Web — navegação mobile e gaveta acessível (Fases 1–2, 2026-10-07)

A navegação lateral passa a barra inferior até 720 px e em ecrãs baixos (altura até 480 px) na horizontal. Os sete destinos dividem a largura disponível; até 480 px as legendas visuais são ocultadas em qualquer orientação e os nomes acessíveis mantêm-se. Na horizontal, legendas aparecem acima desse breakpoint. A gaveta é modal quando se sobrepõe à página (até 1100 px): recebe foco, contém a navegação Tab, permite fechar com Escape, marca o conteúdo de fundo como inerte e devolve o foco ao elemento que a abriu. Em desktop largo, a gaveta continua não modal. O ciclo de vida remove os listeners globais e timers no `dispose()`. Mantêm-se superfícies escuras, tokens, acento violeta e estilos existentes.

The five images in `img/Mockups` are the visual source of truth. Passwords follows
the Favorites reference, with search and Add password. The earlier basic XAML is
not a design baseline. Screenshots contain prototype claims, not implemented
capabilities: no invented diagnostics, external favicon requests, password
history, custom backup destinations, or independent category persistence.

## Baseline

Before edits: Release build passed; 35 unit and 9 integration tests passed.
Source snapshot: sibling directory `PocketVault-source-snapshot-20260905-091056`.
All 84 copied files were checked against their source SHA-256 hashes. The initial
filter incorrectly excluded two unchanged source files in feature folders named
Backups; those were added and verified before the final comparison. Runtime
data, binaries and publish folders were excluded. No commits or pushes.

## Visual contract

- WPF UI 4.3.0 remains App-only; backdrop None, with an explicit Fluent title bar and standard minimize, maximize/restore and close controls.
- Dark navy surfaces, violet accent, compact Fluent navigation with labels.
- Spacing 4/8/12/16 DIP; control/card radii 8/12; inputs approximately 36 DIP.
- Locked experience is global; creation and existing-vault unlock have distinct labels.
- Passwords/Favorites: navigation, compact list, editor. Folders: folder list and passwords.
- Create password: options and result/composition. No generated-password history.
- Copies: actual list, creation, confirmed restore, location and latest snapshot.
- Security: real settings and explicit protection limits; no fictional green checks.

## Validation and residual differences

Automated WPF renders cover all seven views at 1180x720 DIP, the principal views
at 900x580 DIP, and rendering at 100%, 125%, 150% and 200% scale. The layouts
remain finite, long cards scroll, and editor actions remain visible at minimum
size. Synthetic-data render evidence is in `artifacts/ui-reconstruction-review-final`.

The Windows Computer Use skill prohibits automating password managers. Therefore
physical keyboard, screen-reader, tray and cross-monitor DPI interaction still
requires a human check. The views expose accessible names for secret fields,
search, lists and primary controls; normal WPF tab order is retained. Isolated
presentation tests do not launch real application services or access a vault.

Deliberate differences from the mockups: explicit Fluent title bar and backdrop None;
generic local Fluent/key icons instead of downloaded favicons; no password
history, fictional diagnostics, custom backup destination or persistent empty
categories. These reflect stability, offline operation and the implemented service
contracts, rather than unfinished placeholder controls.

## Progress

- A: theme resources, Fluent-icon shell, dedicated LockedView and distinct creation label implemented.
- A validation: build clean; 36 unit and 9 integration tests passed, including isolated shell/theme load.
- B: Entries/Favorites/Categories extracted with shared list/editor, category counts,
  draft discard and no PasswordBox command parameter. Service contracts unchanged.
- B validation: build clean; 38 unit and 9 integration tests passed.
- C: Generator/Backups/Security views and feature ViewModels extracted; responsive
  cards stack below 760 DIP available content width. Unsupported controls are
  explicitly described, not interactive placeholders.
- D: locked state clears all presentation projections immediately; stale entry
  and backup loads are rejected; auto-lock now updates the global locked screen;
  startup/settings and process exit no longer synchronously block the UI thread.
- Final validation: clean Release restore/build, 52 unit and 9 integration tests.
  Published folder manifest verified 486 files with zero hash mismatches. The
  published process exposed a responsive PocketVault window after startup.
- Controls fix: the title bar is now present in locked and unlocked states; secret
  input controls have an accessible eye action and automatically conceal revealed
  input after 15 seconds. Release build remains warning-free; all 52 unit and 9
  integration tests pass. The separate controls-fix publication has 486 verified
  manifest entries with zero hash mismatches.
- Logo assets: the ten files supplied in `img/Logos` were SHA-256 identical copies
  of one ICO containing nine 32-bit frames from 16 through 256 px. That multi-frame
  source now serves executable/window/taskbar/tray use, with exact 48 and 96 px PNG
  derivatives used by the sidebar and locked view. Resource presence and WPF render
  loading are covered by the presentation smoke test.
- Reveal regression fix: masked and revealed layers are mutually exclusive, so the
  password is never drawn over its masking glyphs. The presentation test targets the
  visible locked view, renders a synthetic revealed value, then confirms concealment
  clears the auxiliary plain-text surface.
- Loading/feedback pass: async commands expose `IsExecuting` and a 175 ms delayed
  presentation state. Stable-width Fluent buttons now describe create/unlock, save,
  delete, backup create/restore/refresh, settings and master-password work while it is
  genuinely pending. Entry and backup lists distinguish loading, empty, sanitized
  error and content states. Fast generator/copy/filter/favorite actions deliberately
  avoid spinners; copy and relevant mutations use the live status surface for feedback.
- Loading validation: duplicate execution, exception/cancellation recovery,
  `CanExecute` notification, failed-draft preservation and pending backup loading are
  covered by unit tests. Final automated gate: clean Release build, 69 unit tests and
  10 integration tests; renders are in `artifacts/ui-loading-verification-20260905`.
- Favorites dashboard pass: Favoritos now owns a non-secret card projection and local
  search/category filters. The responsive panel uses three/two/one columns, quick copy
  uses the guarded clipboard, website launch accepts only absolute HTTP(S) URLs, the star
  removes the entry from the dashboard, and Edit reuses the existing draft/editor flow.
  Empty, no-results, loading and sanitized-error states are distinct. Security tests cover
  pending lock, stale list rejection and the absence of a password field in card models.
  Final gate: clean Release build, 77 unit and 10 integration tests. Synthetic renders are
  in `artifacts/favorites-dashboard-verification-20260905`.
- Passwords and language pass: the visible interface now uses short pt-PT product
  language while internal route, model and API names stay unchanged. Passwords has a
  searchable/filterable compact list, embedded detail/editor, guarded copy/reveal/open/
  generate actions and distinct loading, empty, no-results, error and no-selection states.
  Narrow rendering uses smaller list/editor minima and stacks filter/action controls;
  the final 900x580 render has no right-edge clipping or horizontal scrollbar.
  Final gate: clean Release build, 79 unit and 10 integration tests. Synthetic renders
  are in `artifacts/passwords-language-verification-20260906-final`.
- Password-editor refinement: duplicate eye icons were removed by exposing one reveal
  action per context. A saved password can be revealed for 15 seconds; a newly typed
  value uses the eye embedded in its field. The adjacent sparkle button generates a
  20-character CSPRNG password locally, copies it only into the active process-local
  draft and never into the clipboard or history. Final gate: clean Release build,
  80 unit and 10 integration tests; renders are in
  `artifacts/quick-password-verification-20260906`.
- Security redesign: the page is a responsive two-column card layout above 760 DIP
  available width and a vertically scrolling single column below it. It uses only
  existing automatic-lock settings, password-change command, fixed reveal/clipboard
  behaviour and authenticated crypto facts. Unsupported diagnostics, reset controls
  and broad protection claims from the visual reference were intentionally omitted.
  Final gate: clean Release build, 81 unit and 10 integration tests; synthetic renders
  are in `artifacts/security-redesign-verification-20260906`.
- Create password redesign: the UI now leads with real CSPRNG options and a factual
  generated-password result, composition, local-generation notice, supported actions
  and practical advice. No pronunciation mode, letters-only mode, invented strength
  claim or automatic save was added. Applying a result uses the existing draft and
  requires confirmation before replacing a locally typed password. Final gate: clean
  Release build, 82 unit and 10 integration tests; renders are in
  `artifacts/generator-redesign-verification-20260906`.
- Import redesign: the page keeps every word of its previous copy and gains the presentation
  from the approved reference — numbered steps, a drop zone that accepts a real drag as well
  as a click, the chosen file as a confirmed row, and a result card carrying imported,
  skipped-duplicate and file-total counters projected from `ImportReport`. Refusals belong to
  the view model, which is the only layer with somewhere to state them: several files at once
  are refused rather than silently reduced to one, and a non-CSV drop is named. The header
  illustration with third-party marks, the shell-level breadcrumb and the "Saber mais" link
  were intentionally omitted; the tip sits inside the page rather than replacing the shell
  status bar, which is a live region. Automated render coverage previously skipped this page
  altogether and now covers both its empty and its result state. Final gate: clean Release
  build, 298 tests.
- Card panel virtualisation: `ResponsiveCardPanel` became a `VirtualizingPanel` with
  `IScrollInfo`, building only the cards on screen. It rests on a property of the card
  itself — fixed template, every text run trimmed, therefore uniform height — and that height
  is measured from the first real card rather than written down as a constant. The
  `ScrollViewer` moved inside the `ItemsControl` template with `CanContentScroll`, without
  which the panel received infinite height and had no viewport to virtualise against. Outside
  an `ItemsControl`, or with infinite available height, it realises everything as before.
  Render evidence counts realised cards: fewer than forty of three hundred.
- Breadcrumb and import illustration: the shell gained a working "Início › section" trail,
  navigable rather than decorative. The import header carries our own mark instead of the
  third-party logos in the reference. Rendering caught the illustration failing to resolve:
  `pack://application:` needs an `Application`, which the render harness never creates, and a
  relative URI works in both. Final gate: clean Release build, 314 tests.
- Editor as a layer: the entry editor stopped being a `FluentWindow` with an `Owner` and
  became a layer inside the shell, bound to `Workspace.ShowEditor`. The placement problem was
  not solved but removed — there is no window left to place, and `DialogPlacement` now serves
  only the two remaining dialogs. The layer had to earn back what a window gave for free: a
  scrim opaque to the mouse, `TabNavigation="Cycle"` and focus moved into it so the keyboard
  cannot wander behind, Esc to close, and a close button, since Discard restores the draft
  rather than closing. The unsaved-draft conversation that lived in `Closing` is the same path
  Esc and the button take. Render evidence covers both halves: the layer appears with
  `ShowEditor` and collapses without it. Final gate: clean Release build, 387 tests.
