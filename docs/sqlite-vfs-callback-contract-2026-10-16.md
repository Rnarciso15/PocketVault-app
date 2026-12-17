# Contrato e cobertura do SQLite VFS — 2026-10-16

Este inventário fecha a tarefa de mapeamento do plano TOCTOU. É uma revisão do contrato SQLite e dos spikes descartáveis; não é implementação nem prova de segurança. Não executar/migrar stores com base neste documento.

## Contrato a preservar

| Superfície | Requisito do VFS protegido | Evidência atual |
| --- | --- | --- |
| VFS `xOpen` | Abrir/criar por handle relativo à raiz autorizada para base, journal, WAL, SHM, temporários, transient, subjournal e super-journal. Tratar `CREATE`, `EXCLUSIVE` e `DELETEONCLOSE`; filename nulo requer política explícita. `pMethods` tem de ser nulo ou válido em cada saída; SQLite pode chamar `xClose` mesmo após falha se tiver sido definido. | Spike intercepta DB/journal/WAL e recusa sinteticamente com `SQLITE_CANTOPEN`; caminho aceite delega ao VFS base. Não confina I/O. |
| `sqlite3_io_methods` v1 | `xClose`, leitura/escrita, truncate, sync, tamanho, locks/unlocks, reserved-lock, file-control, sector size e device characteristics devem operar no handle protegido. Leitura curta preenche o resto com zeros e retorna `SQLITE_IOERR_SHORT_READ`. Não anunciar garantias de atomicidade que o volume não oferece. | Wrappers existem e encaminham ao VFS base. Foi observada atividade WAL em leitura/escrita/sync/locks, mas não operação protegida. Outras chamadas sem contagem reportada. |
| WAL / `sqlite3_io_methods` v2 | Implementar `xShmMap`, `xShmLock`, `xShmBarrier`, `xShmUnmap`; preservar visibilidade entre conexões e locks partilhados. Não omitir SHM sem uma decisão que imponha `locking_mode=EXCLUSIVE` antes do primeiro uso WAL. | Spike observou mapas, locks, barreiras e unmap num cenário WAL; encaminha todos ao VFS base. Não demonstra segurança de handles, concorrência multiprocesso ou recuperação. |
| `sqlite3_io_methods` v3 | `xFetch`/`xUnfetch` devem ter comportamento coerente com a versão declarada; pode não haver mmap, desde que o contrato seja cumprido e provado. | Wrapper existe; uma chamada `xUnfetch` foi observada. `xFetch` sem evidência reportada. |
| VFS `xDelete` | Eliminar relativamente à raiz sem seguir links; distinguir ficheiro ausente de falha real; preservar erro SQLite apropriado. Definir e testar o significado de `syncDir` para durabilidade da entrada de diretório. | Probe observou 2 deletes, ambos `syncDir=0`, delegados ao VFS base. Nenhuma prova de `syncDir=1`, contenção, falha ou durabilidade. |
| VFS `xAccess` | Consulta de disponibilidade apenas; nunca usar como autorização nem como prova anterior ao open. Confinar a consulta e aceitar que o nome possa denotar diretório. | Probe observou 10 chamadas delegadas ao VFS base. Não é controlo de segurança. |
| VFS `xFullPathname` | Produzir nome absoluto/canónico dentro do namespace autorizado, respeitando `mxPathname` e capacidade do buffer. A validação final deve ocorrer na abertura por handle; canonicalização não fecha TOCTOU. | Não customizado no spike; fica no VFS base. |
| Outros callbacks VFS | Fixar política explícita para randomness, sleep, relógio/erro e carregamento dinâmico. Não herdar caminhos laterais de DLL/system-call sem revisão; callbacks nativos nunca deixam exceção atravessar ABI. | Herdados do VFS base, não inspecionados nem provados. |
| URI, `ATTACH`, temporários | Fixar allowlist para URI flags (`vfs=`, `mode`, `nolock`, etc.), `ATTACH`, caminhos absolutos/UNC e `:memory:`. Garantir que bases anexadas e temporários usam VFS/raiz admitidos ou são recusados. | Não exercitados. A conexão atual usa caminho absoluto ordinário e não seleciona VFS. |
| Lifetime / ABI | Manter estruturas VFS, `io_methods` e delegates válidos até todas as conexões fecharem; sincronizar estado, reentrância e fecho concorrente; mapear erros sem detalhes sensíveis. Validar x86/x64 e publicação MSI. | Spike x64 descartável: ABI manual; callbacks enraizados durante o processo de prova. Não há ciclo de vida de produção, unregister, compatibilidade x86, packaging, stress nem auditoria completa de falhas parciais. |
| Rename | `sqlite3_vfs` não tem callback `xRename`. Identificar no código SQLite/provider se e quando um rename é necessário e qual primitiva efetiva o executa; qualquer operação filesystem fora da tabela VFS tem de ser confinada pela fronteira e provada. | Probe separado não customiza rename. Não presumir que `xDelete`/`xOpen` equivalem a rename seguro. |

## URI e nomes

SQLite pode passar nomes temporários nulos a `xOpen`; o nome pode incluir sufixos de journal/WAL gerados. URI pode alterar modo, VFS e flags de abertura; `ATTACH` usa o mesmo VFS por omissão, mas os parâmetros URI podem selecionar outro. A política deve ser aplicada à conexão (incluindo authorizer/ATTACH, conforme necessário) e a cada callback; verificar apenas o nome da base principal é insuficiente. Caminhos vazios, `:memory:`, UNC, drive-relative, separadores alternativos, prefixo long-path, maiúsculas/minúsculas e hard links ficam como decisões de implementação/teste.

## Cobertura observada no spike (não protegida)

O harness `%TEMP%\PocketVault-SqliteVfsIoMethodsSpike-20261016` regista hooks em `e_sqlite3` do provider e encaminha os callbacks ao VFS base. A auditoria read-only encontrou cenário WAL com chamadas observadas a `xClose`, `xRead`, `xWrite`, `xSync`, `xLock`, `xUnlock`, `xShmMap`, `xShmLock`, `xShmBarrier`, `xShmUnmap` e `xUnfetch`; a probe `%TEMP%\PocketVault-SqliteVfsCallbacksSpike-20261016` observou `xAccess` e `xDelete`. Os contadores provam dispatch no cenário, não cobertura de todos os ramos, semântica de erro ou acesso por handles.

O binding de produção não seleciona VFS próprio: `SqliteVaultRepository`, backup e restore continuam a abrir por caminho. A falha sintética de `xOpen` prova somente que o callback pode devolver `SQLITE_CANTOPEN`; o spike de io-methods encaminha as operações para o VFS base. Não usar os harnesses temporários como candidatos a produção e não os executar sem revisão específica.

## Gates antes de qualquer migração

1. Resolver a fronteira same-user/hard-link dentro do threat model aprovado e definir ACL da raiz persistente.
2. Fixar compatibilidade Windows/volumes e política para URI, `ATTACH`, temporários, `:memory:`, rename e DLL/system calls.
3. Provar por handles todos os callbacks usados, rollback journal e WAL/SHM, locking entre processos, crash recovery, erro parcial, `syncDir`, falhas de flush e fechamento concorrente.
4. Provar integração com a mesma cópia de `e_sqlite3`, arquiteturas publicadas e ciclo de vida do VFS; sem fallback por caminho.
5. Só então migrar stores incrementalmente, com testes sintéticos de isolamento, backup/restauro e compatibilidade, mantendo o formato atual.

## Referências primárias

- [SQLite VFS](https://www.sqlite.org/c3ref/vfs.html)
- [SQLite I/O methods](https://www.sqlite.org/c3ref/io_methods.html)
- [SQLite WAL](https://www.sqlite.org/wal.html)
- [SQLite URI filenames](https://www.sqlite.org/uri.html)
- [SQLite ATTACH](https://www.sqlite.org/lang_attach.html)
- [SQLite shared-memory locking](https://www.sqlite.org/c3ref/c_shm_exclusive.html)
- [SQLite result codes](https://www.sqlite.org/rescode.html)
