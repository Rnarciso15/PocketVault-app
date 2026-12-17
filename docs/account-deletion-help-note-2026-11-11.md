# Nota para o Help: eliminar a conta (T19, 2026-11-11)

Entrada para a faixa dos artigos do Centro de Ajuda. Esta nota descreve o comportamento implementado ([ADR-0080](decisions/ADR-0080-eliminacao-de-conta-2026-11-11.md)); o artigo é escrito pela faixa do Help.

**Onde:** página de conta do cofre Web (`/account`), secção «Eliminar a conta», com sessão iniciada.

**O que o utilizador faz:** carrega em «Eliminar a minha conta…», escreve a password da conta, o código do Authenticator (ou, em alternativa, um código de recuperação de uso único) e a frase `ELIMINAR A MINHA CONTA`, e confirma em «Eliminar definitivamente».

**O que é apagado (sem recuperação):** a conta Web e o email, as sessões, os dispositivos e clientes Desktop, a ligação da extensão, as passkeys, o Authenticator e os códigos de recuperação, os emails pendentes, o cofre cifrado (entradas, notas, histórico de sincronização) e os documentos cifrados no servidor. Os ficheiros de documentos saem do disco do servidor logo a seguir (tarefa em segundo plano; normalmente em poucos minutos).

**O que não é apagado:** cópias locais (Desktop, exportações, `.pvbak`); a licença Lifetime Local já emitida (é do utilizador, funciona offline); os registos de faturação, que ficam retidos pelo prazo legal sem email, nome nem password (na demonstração são registos de teste); cópias de segurança do alojamento até ao fim da sua retenção; feedback e pedidos de suporte enviados (retenção própria de 365 dias, a pedido apaga-se).

**Subscrição Pro Cloud:** é cancelada para o fim do período pago antes de apagar. Se o cancelamento não for confirmado, nada é apagado e o utilizador pode tentar de novo. Reembolso nos primeiros 14 dias: contactar o suporte **antes** de eliminar.

**Conselhos a dar:** exportar ou criar backup no Desktop antes; a eliminação não pode ser desfeita nem pelo suporte; o mesmo email pode voltar a registar-se mais tarde (conta nova, sem dados antigos).

**Erros possíveis na interface:** dados de confirmação incorretos (mensagem única, não diz qual falhou); demasiadas tentativas (aguardar alguns minutos; o Authenticator bloqueia após erros repetidos); serviço indisponível (nada foi apagado, repetir mais tarde).

**Por confirmar pelo proprietário/jurista:** prazo fiscal de retenção da faturação em fase de negócio (hipótese de 10 anos), texto final da política de privacidade (P6/P10).
