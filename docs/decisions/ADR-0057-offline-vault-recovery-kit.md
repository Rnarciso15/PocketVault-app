# ADR-0057 — Kit de recuperação offline do cofre

- Estado: **aceite pelo proprietário para o incremento Desktop offline**, 2026-10-22; formato, persistência/migração, casos de uso e interface WPF implementados no worktree. Web/sync continua sujeito à especificação de transporte da Tarefa 7.
- Âmbito: recuperação da password mestra, Desktop offline e posterior compatibilidade Web/sync.
- Não substitui a autenticação da conta/MFA da ADR-0056 nem altera o mecanismo legado da ADR-0010.

## Contexto

O proprietário aprovou a direção de um kit preparado antecipadamente que permita recuperar dados cifrados e definir outra password mestra, sem depender do SMTP a configurar mais tarde. A recuperação existente combina a master key com uma chave de recuperação, pelo que não cobre o esquecimento da password mestra. Alterar essa semântica silenciosamente seria incompatível.

## Decisão

1. Criar uma credencial aleatória independente de 256 bits, com identificação/versão de kit distinta dos códigos MFA, para proteger uma cópia da VEK usando AES-256-GCM e PVLT v2 existentes. O contrato binário/AAD PVKR v1 está congelado em 191 bytes, com AAD adicional de 61 bytes.
2. Acrescentar propósito próprio, descriptor v1 e armazenamento cifrado do envelope. Não armazenar a chave do kit recuperável em nenhum lado da aplicação/servidor.
3. Propor schema estrutural 4 com migração explícita dos schemas 1/2, backup cifrado profundamente validado e commit atómico por CAS. Preservar a ligação criptográfica dos payloads; reembrulhar a VEK com AAD do novo cabeçalho. Versões antigas devem recusar o schema novo.
4. Ativar só após confirmação integral do segredo guardado e teste de unwrap. Recuperação é sessão restrita, com nova password, novo kit e remoção/reinscrição dos fatores locais no commit. Não alterar autenticação Web por efeito do kit.
5. Primeiro incremento apenas para cofres comprovadamente locais. Bloquear sync com schema novo até implementar o contrato de substituição do header/kit no servidor, autorização e reconciliação de dispositivos.
6. Preservar a recuperação independentemente de direitos comerciais sem conceder direitos Premium de edição. Sem SMTP, serviços de escrow, dependências novas ou proteção ligada à máquina.

## Regras de implementação e validação

- Congelar e testar o contrato da especificação, incluindo geração, AAD, decoder e limites.
- A v1 mostra o segredo transitoriamente para transcrição manual. Exportar PDF/ficheiro/clipboard ou imprimir segredo exige exceção deliberada e limitada às invariantes 1 e 6; fica fora deste incremento.
- Validar migração de schema, backup/restauro e recusa dos leitores antigos antes de ativar.
- Rever o contrato de recuperação Web/sync numa etapa própria; não reutilizar inicialização write-once como atualização.

## Consequências

O kit é uma credencial de acesso ao conteúdo, não um backup nem um código de login. Perder todas as credenciais e alternativas preparadas continua a poder tornar os dados irrecuperáveis. Trocar o kit/password não invalida snapshots antigos nem revoga uma VEK já revelada; suspeita de compromisso exige rotação integral de VEK em trabalho próprio. Não prometer revogação retroativa.

## Verificação

Ver plano de implementação e [instruções do kit](../vault-recovery-kit.md). O percurso sintético ponta a ponta configura/confirma o kit, recupera sem a password antiga, preserva entradas, troca o código e volta a abrir o cofre com a nova password. Filtros Release: Unit RecoveryKit 23/23 e Integration RecoveryKit 8/8. Restore/build/test da solução passaram: ClipboardGuard 12, Integration 362 + 4 skips opt-in, UnitTests 1266 e Web Integration 254; build sem avisos/erros. Revisão final, ensaio em dispositivo separado e inspeção visual renderizada ainda estão pendentes. Nenhuma migração real, push ou deploy foi autorizado.

## Adenda 2026-12-05 — kit obrigatório em cofres novos

- Num cofre **novo** (Desktop) o kit é obrigatório: o ecrã do passo cobre o cofre até a ativação, sem saltar; só «Bloquear» sai, e uma marca local vazia (`config\recovery-kit-pending.flag`) faz o passo regressar. Cofres existentes não são bloqueados; configuram o kit em Definições → Segurança.
- A «confirmação integral do segredo guardado» passa a incluir uma declaração do utilizador («Confirmo que guardei o código do kit»). É uma declaração, não uma prova técnica; a interface não afirma que o código está em segurança.
- **Exceção deliberada e limitada às invariantes 1 e 6:** o utilizador pode **guardar o kit num ficheiro de texto**, num local por ele escolhido num diálogo do sistema, por ação explícita e repetível. O ficheiro é relido para confirmar a gravação, recusa-se a pasta de dados do PocketVault, o caminho e o conteúdo nunca são registados e o código continua a não ir para servidor, clipboard nem impressão. PDF, impressão e clipboard continuam fora de âmbito.
- Novo caso de uso `VerifyActiveKitAsync`: verifica, só em leitura, que um código guardado abre o kit ativo (compara a VEK desembrulhada com a da sessão); não grava nem substitui chaves.
- A Web não tem kit: ver [ADR-0103](ADR-0103a-esboco-kit-web-superado-2026-12-05.md) (proposta). Descrição, testes e limitações em [ux-fase2-funcional-2026-12-05.md](../ux-fase2-funcional-2026-12-05.md).

