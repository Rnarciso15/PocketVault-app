# ADR-0106 — Exportação de palavras-passe em CSV e janela preta em partilhas de ecrã

- **Estado:** **Aceite — pedido e confirmado pelo proprietário no chat, 2026-12-12.** Implementado no Desktop; não publicado.
- **Data:** 2026-12-12. **Âmbito:** Desktop WPF (página Backups, Definições).
- **Relacionada:** [AGENTS.md](../../AGENTS.md) (nunca persistir nem registar palavra-passe principal ou campos decifrados), [security-invariants](../security-invariants.md).
- **Sem alteração** de formato do cofre, criptografia, migrações ou dependências.

## 1. Contexto

O proprietário pediu (a) uma saída fácil do PocketVault para outro gestor, para o produto não prender o utilizador, e (b) que a janela apareça preta em partilhas de ecrã (Teams, Discord), como acontece com conteúdos protegidos.

## 2. Decisão A — exportação em CSV

- Página Backups, cartão «Exportar para outro gestor». Formato `name,url,username,password,note` (compatível com o importador de gestores comuns), RFC 4180.
- O ficheiro **não é cifrado**. Antes de escrever: aviso explícito, **nova palavra-passe principal** pedida ao utilizador e verificada contra a chave de sessão (`RecoveryKitService.VerifyCurrentPasswordAsync`: deriva a chave, desembrulha a chave do cofre e compara em tempo constante com a da sessão; sem nova criptografia).
- O destino é escolhido pelo utilizador num diálogo do Windows. Nem o caminho nem o conteúdo são registados ou persistidos; a operação é crítica no coordenador de operações.
- Só palavras-passe (notas e documentos ficam de fora). Não há exportação cifrada própria: os backups `.pvbak` continuam a ser o formato de segurança.
- **Risco aceite:** um CSV em claro no disco é tão sensível como o cofre aberto; o aviso diz que se apaga depois de importar.

## 3. Decisão B — esconder em partilhas de ecrã

- Opção em Definições › Geral, **desligada por omissão**, guardada por dispositivo em `%LOCALAPPDATA%\PocketVault\config\screen-share.json` (um booleano, via `AppDataVaultPaths`; nunca no Registry).
- Implementação: `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` na janela principal e no diálogo do kit de recuperação. Requer Windows 10 2004 ou posterior; falhar deixa a janela como está.
- **Limites (a dizer ao utilizador):** protege contra partilha por engano e capturas do sistema; não impede fotografias ao ecrã, software com acesso ao computador, nem janelas de outras aplicações (por exemplo o gestor de ficheiros durante a escolha do destino de exportação).
- Não altera o que o utilizador vê no seu monitor.

## 4. Remoção da secção «PocketVault Server» das Definições

O endereço, o nome da instalação e o código do autenticador para «ligar esta instalação» deixaram de aparecer; foi removida por inteiro (incluindo «Sincronizar agora» e a resolução de conflitos), a pedido do proprietário: o servidor é o alojado no MonsterASP e não há outro. O código de sincronização mantém-se; falta um ponto de entrada na interface antes de a sincronização ser anunciada.

## 5. Consequências e testes

- Testes: `PasswordExportTests`, `RecoveryKitServiceTests` (sessão real), `ScreenShareViewModelTests`, auditorias do design system.
- Pendente: validar a janela preta numa partilha real (Teams/Discord) e o fluxo de exportação com o diálogo real do Windows.
