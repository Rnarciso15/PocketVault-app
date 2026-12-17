# ADR-0057 — Persistência cifrada local no browser

- **Estado:** aceite pelo proprietário em 2026-10-26
- **Âmbito:** rota Web `/vault-local`, armazenamento IndexedDB e limites de persistência no browser.
- **Não altera:** `/vault`, APIs/SQL, sync/Cloud, BrowserCore, formatos PVHC/PVLT, KDF ou AAD.

## Contexto

O cofre demonstrativo `/vault-demo` é volátil. Foi aprovada uma rota distinta para permitir criar e reabrir um cofre neste perfil do browser, sem conta, transporte remoto ou documentos. A direção de produto continua a manter Desktop local cifrado e Web sincronizada; esta rota é uma capacidade local limitada, não sync.

## Decisão

1. `/vault-local` usa a API IndexedDB nativa da origem, com a base `PocketVault.LocalVault`, versão técnica `1`, stores `vault` e `records`. A versão da base não é `header.schemaVersion` autenticada.
2. `vault` guarda um único header PVHC já validado pelo BrowserCore. `records` guarda apenas tipo (`entries`/`notes`), GUID opaco, revisão aleatória de 62 bits e bytes do envelope cifrado. Entradas e notas continuam a usar exatamente os formatos e operações criptográficas existentes.
3. Cada operação abre uma ligação própria; alterações de registo usam transação readwrite e CAS atómico. O sucesso só é comunicado após `transaction.oncomplete`. Header é criado com `add`, nunca substituído.
4. Só uma base realmente vazia, sem header e sem registos, produz `VaultSnapshotMissingError` e permite inicialização. Estado malformado, versão desconhecida, quota, abort e falha de leitura não limpam, inicializam nem substituem dados. `/vault-demo` usa o erro tipado; o comportamento por omissão de `/vault` mantém-se.
5. A rota não usa sessão de conta, APIs, Cloud, service worker, documentos/anexos, backup ou recuperação. Bloquear a sessão limpa estado em memória e mantém o ciphertext local. A rota não é anunciada na navegação pública.
6. A interface avisa que os dados pertencem ao perfil deste browser e que não há cópia de segurança. O armazenamento depende da origem e pode ser limpo ou evicto pelo browser. Não há promessa de rollback protection, cifragem adicional pelo sistema operativo ou proteção contra XSS/código same-origin comprometido.
7. `fake-indexeddb` 6.2.6 é exclusivamente uma devDependency para testes Node; não é incluída no bundle ou publicação.

## Consequências e gates futuros

- Os ensaios automatizados usam dados sintéticos e IndexedDB em memória; não demonstram durabilidade real nem reabertura em browser. O checklist manual deve ocorrer num perfil descartável antes de alegar persistência verificada.
- Limpar dados do site/perfil ou eviction pode eliminar a única cópia. Não usar cofres reais até existir uma estratégia aprovada de backup/restauro e validação browser.
- Qualquer alteração futura ao schema IndexedDB exige migração não destrutiva, compatibilidade com os dados anteriores e cópia cifrada validada antes de escrita. Não alterar a versão autenticada PVHC sem ADR e migração criptográfica própria.
- Esta ADR não reconstrói ADR-0055, que não existe neste checkout; as decisões relevantes atuais continuam em ADR-0053/0056.

## Verificação

Testes Node cobrem abertura/reabertura sintética, CRUD de envelopes, CAS, falha/abort/quota, corrupção, versão desconhecida e erro de password sem mutação. Web Integration cobre o shell da rota. Browser real, reload e fechar/reabrir permanecem por validar. Não foi feita migração persistente, deploy ou operação SQL.

## Clarificação — primeiro acesso

A rota verifica o snapshot em leitura antes de escolher o gate. Um snapshot válido mostra desbloqueio; apenas `VaultSnapshotMissingError` (sem header e sem registos) mostra criação. A criação exige password e confirmação numa ação explícita e usa a inserção `add` que recusa substituir um header concorrente. Estado corrompido ou inacessível mostra erro seguro e nunca oferece inicialização. Nenhuma password errada ou falha de storage pode ser convertida em estado vazio.