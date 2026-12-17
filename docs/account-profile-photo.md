# Fotografia de perfil da conta

**Estado: implementação local; a migration foi aplicada apenas em LocalDB descartável de testes; não foi aplicada a uma base persistente/produção nem publicada.** Decisão funcional em [ADR-0094](decisions/ADR-0094-fotografia-de-perfil-partilhada.md).

## O que fica guardado

Existe no máximo uma fotografia atual por conta, na tabela SQL `dbo.account_profile_photos`. A tabela contém apenas `account_id` e `photo_data`; não guarda nome do ficheiro, MIME de entrada, original, histórico ou metadata. A imagem é um JPEG normalizado até 256 × 256 píxeis e **50 000 bytes**. A aplicação não a inclui nas consultas gerais da conta e só lê os bytes num pedido explícito autenticado.

A fotografia é dado da conta, separado do cofre cifrado. O serviço Web e os administradores com acesso suficiente à base de dados podem consultar o JPEG. Não há cifragem ponta a ponta para este dado. Os backups SQL existentes podem conservar fotos antigas ou removidas durante o período de retenção já configurado; eliminar a linha ativa não reescreve backups. O prazo e a quota concretos do alojamento ainda não foram confirmados.

O teto de armazenamento ativo, sem overhead SQL, é 50 000 bytes por conta com fotografia: 10 000 contas representam até 500 MB decimais; 100 000, até 5 GB; 1 000 000, até 50 GB. Escritas e backups podem temporariamente consumir mais por causa do transaction log, páginas/índices e retenção. Os logs da aplicação não escrevem bytes, tokens, nomes de ficheiro nem exceções completas; logging/proxy externos continuam dependentes da configuração do alojamento.

## Processamento e acesso

- O servidor recebe até 2 MiB e só aceita JPEG ou PNG raster estático pelo conteúdo descodificado; SVG, GIF/frames múltiplos, cabeçalhos falsos e outros codecs são recusados.
- Antes de alocar o raster, limita cada dimensão a 8 192 píxeis e a imagem a 8 000 000 píxeis. Um semáforo partilhado pelo processo permite no máximo duas operações de imagem concorrentes.
- Aplica orientação EXIF, mantém a proporção, compõe transparência sobre branco e recodifica para JPEG. A saída não conserva metadata. Se as qualidades 85, 75, 65, 55 e 45 não produzirem até 50 000 bytes, a foto anterior permanece e a operação informa a pessoa.
- A Web usa sessão de conta e antiforgery para escrita; o WPF usa o bearer de dispositivo. Cada operação resolve a conta no servidor. O Desktop só escreve com o scope OAuth `account.profile.photo.write`, persistido após consentimento explícito; a recusa não impede outras funções da aplicação. Leitura Desktop continua disponível no scope de perfil existente.
- A imagem só é servida à sessão da própria conta, como `image/jpeg`, com `Cache-Control: private, no-store` e `X-Content-Type-Options: nosniff`. A Web não utiliza uma cache partilhada; o WPF mantém os bytes/imagem só em memória e limpa o estado ao sair ou mudar de conta.
- Substituir é atómico depois do processamento. Remover é idempotente e repõe o avatar por iniciais. Eliminar uma conta apaga a linha ativa na transação existente.
- O runtime SQL de menor privilégio precisa de `SELECT, INSERT, DELETE` em `account_profile_photos` e `UPDATE(photo_data)` para gerir a fotografia; o fluxo de OAuth Desktop precisa também de `UPDATE(scope)` em `desktop_account_devices`. Estes grants foram exercitados na role sintética de LocalDB, mas ainda têm de ser refletidos na configuração do host antes de release.

## Avatar de família (separado)

O avatar de família ([ADR-0086](decisions/ADR-0086-modelo-da-familia.md), adenda de 2026-11-24) é **outro objeto**: o membro decide partilhá-lo com o titular, fica em `family_member_avatars` (JPEG até 128 px e 16 384 bytes) e é apagado ao sair, ser removido, dissolver a família, terminar o direito ou eliminar a conta. Reutiliza este processador (as mesmas duas vagas de descodificação), mas partilhar, mudar ou retirar o avatar nunca altera a fotografia da conta, nem o inverso.

## Dependência de imagem

O servidor usa `SkiaSharp` 4.156.1 em `Web.Infrastructure`. O pacote é compatível com net10 e o binding é MIT; o grafo net10 inclui assets nativos Win32 e macOS, mas não Linux. Não foram adicionados Views, fontes ou HarfBuzz. A pasta nativa Win32 inclui `THIRD-PARTY-NOTICES.txt` com ANGLE/BSD. A página oficial de advisories não tinha advisories publicados quando consultada; o repositório também não declara uma SECURITY.md, o que não constitui garantia de ausência de problemas.

O script local de preparação para IIS/MonsterASP publica para `win-x64`, framework-dependent, e remove PDBs de depuração antes de criar o manifesto/ZIP. Medição nesta worktree: publish final 45 908 374 bytes (43,8 MiB); ZIP 18 780 491 bytes (18,8 MB). O publish neutro anterior mediu 384 834 306 bytes (367,0 MiB), incluindo três PDBs nativos com 296 644 608 bytes e assets macOS/Windows que o IIS x64 não usa. A mitigação só cobre esse caminho Windows. Se o host de produção for Linux, é necessário acrescentar o asset Linux apropriado e medir/testar o RID antes de aprovar release.

## Estado da validação

Verificações locais com dados sintéticos: build Release `-m:1`, 0 avisos/erros; processamento/HTTP 15/15; SQL de fotografia e eliminação 23/23; permissões runtime, OAuth com scope de foto, compatibilidade de migrations e teste de configuração de migração 31/31; Unit completo 2 409/2 409; integração Desktop 458 aprovados + 4 ignorados; Web Integration completo 1 218/1 218, sem falhas, em 36 m 07 s. O teste integral inicial tinha terminado 1 213/1 218; grants, comparador de baseline e timeout foram corrigidos antes da execução integral aprovada. A suite agregada da solução passou com exit 0 (4 142 aprovados, 10 ignorados), incluindo Web Integration 1 218/1 218; ver EVD-2026-056. O JPEG sintético de 2 161 bytes normalizou para 479 bytes (256 × 128); PNG sintético transparente de 84 bytes resultou em JPEG de 285 bytes. A aplicação da migration em produção, atualização real dos grants do host, inspeção visual/leitor de ecrã, host/proxy, retenção efetiva dos backups e operação de restauro não foram verificados.

**Gates de release restantes:** a suite agregada .NET passou; confirmar o sistema operativo e os assets nativos do host, aplicar a migration com backup/restauro aprovados e refletir os grants mínimos na role runtime; ensaio manual acessível em WPF/Web e validação das regras de cache no host. O publish local validado é específico de IIS Windows x64; produção continua por escolher.
