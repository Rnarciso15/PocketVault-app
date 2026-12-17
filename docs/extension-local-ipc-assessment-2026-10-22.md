# Extensão local — avaliação inicial da identidade IPC

Data: 2026-10-22. Estado: gate A aberto; nenhuma ponte aprovada ou implementada.

## Modelo de ameaça

Ativos: credenciais, projeções, associação e integridade da sessão Desktop. As fronteiras são página → extensão, extensão → browser/host nativo, host → Desktop e Desktop → sessão/cofre. Consideram-se página maliciosa, extensão não autorizada, outro utilizador Windows, processo do mesmo utilizador que invoca o host diretamente, servidor IPC impostor, repetição e lock durante entrega. Malware com acesso ao processo Desktop ou ao browser continua risco residual; sem isolamento de perfil demonstrável, não o prometer.

## Evidência sintética

1. Um servidor HTTP Node ocupou uma porta loopback efémera antes do servidor legítimo; este recebeu `EADDRINUSE`. O servidor falso recebeu um código sintético e devolveu CORS com a origem indicada. O cliente foi Node, não Chrome/Edge; este ensaio não demonstra política de browser.
2. Um processo PowerShell separado do mesmo utilizador ligou-se a um `NamedPipeServerStream` com `PipeOptions.CurrentUserOnly` e enviou uma string sintética com formato de origem de extensão. O servidor recebeu-a. Isto demonstra que essa ACL não distingue o processo legítimo do processo do mesmo utilizador; não testa outras contas, sessões, browser, spoofing do servidor ou revogação.
3. Documentação Microsoft afirma que named pipes podem aceitar clientes remotos e recomenda restrição por logon SID; alerta que instâncias adicionais podem aceitar ligações em nome do serviço. Os controlos da plataforma são necessários mas não bastam para provar identidade de perfil ou extensão.

## Candidatos

- **Pipe com ACL de utilizador e nome fixo:** insuficiente; a prova 2 mostra cliente impostor do mesmo utilizador e o nome não autentica o servidor.
- **Native Messaging + pipe com ACL restrita e confirmação visual:** browser limita os IDs no manifesto, mas host iniciado diretamente pode forjar argumentos; confirmar no Desktop sem vincular a confirmação ao canal correto não autentica o destinatário. Não aprovado.
- **Native Messaging + autenticação baseada em credencial de associação:** candidato a investigar apenas depois de definir provisionamento autenticado entre os extremos, armazenamento, revogação, proteção contra replay e o que um processo no mesmo utilizador consegue ler ou substituir. Um segredo enviado a um endpoint ainda não autenticado repete o problema da prova 1. Não há protocolo selecionado nem prova de segurança.

## Próximo passo e critério de veto

Desenhar bootstrap que vincule a autorização ao canal efetivo com mecanismos de plataforma ou protocolo estabelecido, avaliar se distingue perfis e documentar limitações perante processos do mesmo utilizador. Validar por prova adversarial com host falso, substituição de servidor, replay e revogação; depois rever independentemente. Sem demonstração suficiente, não implementar ou instalar a ponte. A experiência acima não testa ou autoriza o fluxo de produto.

## Alteração de regra proposta para revisão técnica

Adicionar a AGENTS.md, após a proibição atual: «Exceção exclusiva para o instalador oficial: pode gerir em HKCU apenas os valores de registo Native Messaging do PocketVault necessários à descoberta pelos browsers suportados, conforme ADR-0058 aceite, com verificações de propriedade e remoção segura. A aplicação e o host nunca escrevem no Registry.» Este texto é proposta, não uma alteração aplicada; ADR-0058 e os detalhes de propriedade/rollback ainda exigem revisão técnica.

Fontes: https://learn.microsoft.com/windows/win32/ipc/named-pipes ; https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights ; https://learn.microsoft.com/aspnet/core/grpc/interprocess-namedpipes ; https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging

## Análise complementar — bootstrap e garantias

O ID da extensão no manifesto restringe quem o browser aceita para uma ligação nativa. A origem passada ao host é um argumento da linha de comandos; isoladamente não prova ao Desktop que o processo foi iniciado pelo browser nem identifica um perfil. A prova anterior de ACL não demonstra que o Native Messaging seja inseguro: demonstra apenas que o pipe não autentica a contraparte.

| Mecanismo | Contributo | Limite a resolver |
| --- | --- | --- |
| ACL com SID de sessão, rejeição de clientes remotos e controlo de criação de instâncias | Reduz exposição a outras sessões, clientes remotos e servidores adicionais. | Não distingue, por si só, processos da mesma sessão. A primeira instância pode já ter sido ocupada; o cliente precisa de autenticar o servidor. |
| PID do cliente ou servidor do pipe | Permite observar o processo associado à ligação. | PID e caminho não demonstram a identidade da extensão ou do perfil; há condições de corrida e possível manipulação entre inspeção e utilização. Não é uma credencial. |
| TLS mútuo com `SslStream` sobre pipe | Mecanismo estabelecido para autenticar certificados e proteger um canal depois de existir confiança nas chaves. | Não resolve a primeira associação nem prova que o titular da chave é a extensão ou o perfil pretendido. Aceitar qualquer certificado ou entregá-lo por canal não autenticado anula a garantia. |
| Código ou impressão digital comparados nas duas interfaces | Pode apoiar uma associação consciente quando vinculado de forma verificável ao canal real. | Uma confirmação sem essa vinculação pode autorizar o destinatário errado; um processo local pode enganar ou intermediar a interação. É necessário definir e rever o protocolo, não inventá-lo. |
| Credencial guardada pela extensão | Pode reconhecer uma associação subsequente se a emissão e a utilização forem autenticadas e revogáveis. | Não resolve bootstrap; não presumir proteção contra acesso do mesmo utilizador nem isolamento entre perfis sem demonstração. A documentação Chrome alerta que storage local e sync não são cifrados. |

Estas opções são análise documental, não uma implementação ou uma prova de resistência. A identidade do browser, da extensão, da instância do host, do perfil e da ligação são afirmações distintas. O modelo deve indicar explicitamente qual delas é verificável e evitar apresentar um nome de perfil fornecido pelo cliente como identidade comprovada. Um processo malicioso capaz de manipular o Desktop ou o browser permanece fora da garantia demonstrada; a possibilidade de processos independentes do mesmo utilizador interagirem com o canal continua dentro dos testes exigidos.

### Resultado e trabalho por concluir

Não foi encontrado nesta análise um mecanismo estabelecido que resolva, por si só, o bootstrap autenticado até ao perfil. Ainda não há candidato com contrato completo suficiente para uma prova positiva significativa. Mantém-se o veto ao produto e à instalação; não interpretar os controlos indicados como aprovação. O próximo trabalho técnico é especificar uma associação com vinculação verificável ao canal e fronteira de confiança explícita, sujeitá-la a revisão independente e só então construir uma prova descartável.

A prova terá de testar, com browsers e perfis de teste isolados e dados sintéticos: processo que inicia diretamente o host; host e servidor falsos; ocupação prévia do pipe; repetição e encaminhamento de mensagens; duas associações/perfis; encerramento e reinício; e bloqueio/revogação durante uma resposta pendente. Cada caso deve identificar o resultado esperado e observável; não substituir testes reais de Chrome/Edge por mocks. O ponto exato em que uma resposta deixa de poder ser entregue após o lock deve fazer parte do contrato revisto.

Referências adicionais: https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-createnamedpipea ; https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-getnamedpipeclientprocessid ; https://learn.microsoft.com/en-us/dotnet/api/system.net.security.sslstream ; https://developer.chrome.com/docs/extensions/mv2/reference/storage
