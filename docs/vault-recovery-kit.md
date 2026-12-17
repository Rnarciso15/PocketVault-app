# Kit de recuperação do cofre

O kit permite definir uma nova password principal quando a password atual se perde. Funciona localmente e não depende de email, SMTP, internet ou recuperação da conta Web. O código é uma credencial de acesso ao conteúdo do cofre: qualquer pessoa que o obtenha pode recuperar os dados cifrados.

## Cofres novos: passo obrigatório

Quando crias um cofre novo, o PocketVault pede logo o kit: gera o código, deixa-te guardá-lo num ficheiro à tua escolha (ou transcrevê-lo), pede que o reescrevas e que declares que o guardaste, e só então ativa. Não dá para saltar o passo; podes bloquear o cofre e continuar mais tarde (o passo volta). O PocketVault não consegue saber onde guardaste o código. Em cofres que já existiam, o kit continua opcional mas recomendado, e podes **verificar** o código guardado sem alterar nada. Pormenores: [UX fase 2](ux-fase2-funcional-2026-12-05.md).

## Preparar e guardar

Com o cofre desbloqueado, abre **Definições → Segurança → Kit de recuperação do cofre**. Introduz a password principal, prepara o código e confirma-o integralmente no campo indicado. O kit só fica ativo depois da confirmação e da criação/validação de uma cópia de segurança.

Transcreve o código completo para dois locais seguros que não dependam do PocketVault nem do mesmo dispositivo. Não o guardes numa nota dentro do cofre que ele recupera. A aplicação não exporta, imprime nem copia o código automaticamente. Fecha ou bloqueia a aplicação para limpar o código da interface.

Mantém também uma cópia de segurança do cofre. O restauro normal exige a password correspondente à cópia; a recuperação com o kit valida uma cópia de pré-recuperação antes de substituir a credencial ativa.

## Recuperar

No ecrã bloqueado, escolhe **Tenho um código de recuperação do cofre**, introduz o código e define uma nova password principal. Guarda e confirma o novo código apresentado para concluir. Depois, desbloqueia normalmente com a nova password.

Os fatores locais de autenticação são removidos no processo. Se usavas TOTP, volta a inscrevê-lo depois do login. A recuperação do cofre não recupera a conta Web, não altera a autenticação Web e não disponibiliza uma sessão normal antes do novo login.

O kit só é suportado em cofres Desktop locais. Cofres sincronizados ou com estrutura de sincronização são recusados; a ligação a sync permanece bloqueada para este formato até existir desenho e validação próprios.

## Limites

O código antigo deixa de funcionar no estado ativo depois de uma rotação ou recuperação concluída. Cópias históricas que contenham o kit e o estado correspondentes continuam a poder recuperar a mesma chave do cofre; substituir password e kit não revoga retroativamente cópias antigas nem uma chave já exposta. Se suspeitares que o código foi roubado, é necessária uma rotação integral da chave do cofre, que é um procedimento separado.

Sem a password, o kit e uma cópia válida, os dados podem tornar-se irrecuperáveis. A ativação e a recuperação fazem cópias de segurança e verificações locais; não executam migrações em servidores nem enviam segredos.

**Perda definitiva:** se perderes a password principal e todos os meios criptográficos legítimos de acesso ao cofre — incluindo qualquer kit ou fator de recuperação aplicável — os dados cifrados podem ficar perdidos permanentemente. Recuperar o email, a password/MFA da conta, pedir ajuda ao suporte ou recuperar as chaves internas Data Protection não recupera nem substitui a chave do cofre. Ver [ADR-0064](decisions/ADR-0064-account-recovery-and-vault-crypto-isolation.md).
