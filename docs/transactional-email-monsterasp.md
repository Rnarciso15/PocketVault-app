# Email transacional e Data Protection no MonsterASP.NET

**Estado em 2026-11-05:** integração preparada apenas no checkout local. Nenhuma variável, password, mailbox, DNS, migration ou configuração do website foi alterada. O primeiro envio SMTP ainda não foi executado.

## SMTP

Configuração do website, quando houver autorização operacional:

```text
PocketVault__Email__Host=mail2516.mailasp.net
PocketVault__Email__Port=587
PocketVault__Email__Username=notifications@pocketvault.pt
PocketVault__Email__From=notifications@pocketvault.pt
PocketVault__Email__ReplyTo=support@pocketvault.pt
```

Introduzir `PocketVault__Email__Password` numa operação separada. Não guardar a password neste documento, em `appsettings.json`, no repositório ou em logs. O remetente e o utilizador SMTP têm de coincidir. O valor `ReplyTo` é opcional na configuração; quando presente, o transporte usa `support@pocketvault.pt` como resposta. O suporte enfileira pela mesma outbox transacional.

`PocketVault__Email__DeliveryEnabled` mantém o valor predefinido `false` até haver password, key ring persistente e um teste autorizado. Com a entrega desativada, a outbox não reclama mensagens para SMTP e mantém apenas a sua manutenção periódica. Pedidos de reposição também não são admitidos na outbox enquanto não houver worker SMTP ativo, para não consumir capacidade com trabalho que não pode ser drenado; a resposta pública permanece neutra.

O transporte aceita apenas `mail2516.mailasp.net:587` e usa `STARTTLS` obrigatório. Não há fallback para SMTP em claro, `StartTlsWhenAvailable` ou callback que aceite certificados inválidos. Uma falha TLS/certificado impede a ligação. A classificação de falhas após início de `DATA` é ambígua e não provoca reenvio automático.

Os templates transacionais incluem HTML e texto simples em PT-PT e EN, sem imagens, CSS, fontes ou outros recursos externos. O remetente incorpora o logótipo por CID apenas nas mensagens que o pedem. A variante transparente `branding/pocketvault-primary-blue-email.png` mede 132×132 px (44 px de apresentação em ecrãs 3×) e ocupa 26 582 bytes, contra 1 458 202 bytes do original. O serviço de conta usa PT-PT por omissão até haver uma preferência de idioma ligada ao utilizador.

## Data Protection

```text
PocketVault__DataProtection__KeysPath=../private/keys
```

O caminho é resolvido relativamente ao `ContentRootPath`; em Production, a aplicação recusa configuração ausente e caminhos dentro de `wwwroot`. No MonsterASP, a documentação do host identifica `wwwroot` como content root e `private` como diretório privado adjacente; portanto `../private/keys` resolve fora da raiz pública. O helper verifica o caminho físico antes e depois de criar `keys`, devolvendo ao provider o destino canónico. Os testes cobrem caminhos públicos, traversal, junction/alias e substituição da folha por junction depois da resolução inicial.

O proprietário reportou que `private` já existe e `private/keys` ainda não. Antes de ativar o website, criar a pasta e conceder apenas à identidade do application pool do site permissões de leitura e modificação necessárias para ler/criar ficheiros. Não conceder acesso a `Everyone`/utilizadores anónimos, não publicar a pasta e não a colocar sob `wwwroot`. Confirmar identidade e ACL no painel/host; não foi possível validar a ACL real neste checkout.

Na configuração atual, `../private/keys` é resolvido relativamente ao content root `wwwroot`. Em Production, o arranque cria apenas a folha `keys` se `private` já existir, lê os XML presentes e faz uma prova temporária de criar, escrever, ler e apagar um ficheiro. Em seguida, o provider Data Protection protege e desprotege um marcador aleatório antes de o servidor abrir portas. Falhas de caminho ou de acesso interrompem o arranque; `/health/ready` só fica disponível depois destas verificações e da readiness SQL.

Os caminhos passam por normalização textual e resolução do destino físico dos diretórios existentes no Windows. A aplicação rejeita caminhos que entram em `wwwroot`, incluindo traversal, namespaces de dispositivo, aliases com ponto final e reparse points/junctions que apontem para a raiz pública. A comparação também resolve os componentes existentes através de handle Windows, abrangendo aliases de diretório. Regressões locais cobrem `wwwroot`, caminhos estendidos, junction normal e dangling, alias com ponto final, folha ausente, pai privado ausente e ACL que nega leitura ou escrita. A criação real de symlink não foi possível neste utilizador Windows por falta do privilégio de symlink; o código trata `LinkTarget`/reparse points e a cobertura de junction passou.

Conceder à identidade do application pool apenas **Modify** em `private/keys`, aplicado à pasta e conteúdo: leitura/listagem dos XML, criação/escrita e eliminação dos ficheiros de chave/prova. Não conceder `Full Control` nem acesso a identidades gerais. A prova local correu sob a identidade do processo de teste e confirma operações de I/O, não demonstra a ACL nem o isolamento real no MonsterASP. O XML das chaves não é cifrado automaticamente em repouso; a segurança depende da ACL e do isolamento privado do host. Não usar DPAPI neste alojamento partilhado.

**Proteção em repouso:** a persistência explícita em sistema de ficheiros não aplica automaticamente DPAPI aos XML do key ring. A orientação do MonsterASP para alojamento partilhado também não pressupõe DPAPI. A proteção depende, por isso, da ACL privada, do isolamento da identidade do site e de backups controlados. Não apagar ou substituir chaves: cookies, tokens e mensagens existentes podem deixar de ser descodificáveis.

Os testes locais recriam o provider com `ApplicationName=PocketVault.Web` e o mesmo diretório, sem DPAPI, e confirmam que um ticket de cookie, um segredo TOTP v2 e um payload de email/outbox continuam descodificáveis após a recriação. Um ensaio adicional usa processos .NET independentes, demonstra que um key ring vazio não descodifica payload anterior e que uma cópia/restauro sintético das mesmas chaves recupera o acesso. Isto não comprova recycle/deployment, persistência, ACL ou restauro no fornecedor; esses ensaios continuam obrigatórios no alojamento antes do primeiro envio.

Antes de deployment/recycle, confirmar que `private/keys` persiste fora da pasta publicada e que a identidade da aplicação conserva acesso. Fazer uma cópia cifrada e independente do key ring, com controlo de acesso separado. Os backups automáticos MonsterASP são reportados como diários, com retenção de 14 dias e inclusão de pastas privadas; restauro de ficheiros é pedido ao suporte. Manter uma cópia própria e ensaiar restauro/recycle antes de depender dessa cópia. No restauro, repor os ficheiros do mesmo site antes de arrancar o Web.

### Homologação operacional Fase 5.2

Não foi possível confirmar propriedades desta conta no painel: a inspeção read-only do Chrome foi interrompida pelo bloqueio de segurança do Computer Use devido a URL não identificável com confiança. Não se tentou contornar o bloqueio. O proprietário reportou anteriormente a existência de `private`, sem `private/keys`; a estrutura, identidade e ACL atuais não foram confirmadas nesta fase. Documentação oficial do host não substitui evidência do website PocketVault.

**Procedimento autorizado a executar no futuro:** confirmar `wwwroot` e `private` adjacente; identificar a identidade do application pool; criar `private/keys` se faltar; conceder-lhe apenas **Modify** em `private/keys` e conteúdo; fazer backup cifrado e independente de todos os XML atuais; configurar `PocketVault__DataProtection__KeysPath=../private/keys`; reiniciar/recycle e confirmar probe/startup/readiness. Em ambiente isolado, validar payload protegido antes/depois do recycle e um restauro de uma cópia integral; confirmar persistência após deployment e o processo de restore com suporte MonsterASP.

**Aceitação:** pasta fora de `wwwroot` e sem acesso HTTP, ACL mínima confirmada para a identidade real, mesmas chaves legíveis antes/depois de recycle/deployment, payload previamente protegido recuperável e backup/restauro demonstrado. **Rollback:** manter envio desativado, preservar o key ring atual, voltar atrás apenas na configuração/código mantendo o armazenamento persistente; se for preciso restore, parar o site e repor o conjunto completo de XML de uma cópia conhecida antes de arrancar. Uma cópia mais antiga pode não ter chaves criadas depois dela; avaliar artefactos protegidos desde essa cópia. Nunca substituir o key ring por vazio nem regressar a armazenamento efémero.

Relatório desta validação local: [Fase 5.2](phase5-2-data-protection-homologation-2026-11-06.md). **SMTP continua NO-GO** até a continuidade operacional estar provada e a operação do primeiro envio ser autorizada.

## Validação anterior ao primeiro envio

1. No painel, criar `private/keys`, confirmar ACL e persistência após recycle/deployment de ensaio.
2. Configurar os cinco valores SMTP acima e `KeysPath`; introduzir a password numa operação separada. Manter `DeliveryEnabled=false` até confirmar a leitura efetiva da configuração.
3. Ativar temporariamente a entrega apenas para o teste aprovado, com um destinatário explicitamente autorizado e sem dados pessoais ou conteúdo de cofre.
4. Confirmar STARTTLS, autenticação SMTP, certificado válido, `From`, `Reply-To`, entrega e cabeçalhos SPF/DKIM/DMARC na mensagem recebida. Não alterar a política DMARC existente nesta validação.
5. Repor o estado de entrega acordado e rever readiness/outbox sem expor conteúdo, token, password ou payload protegido.

Fontes do fornecedor: [variáveis de ambiente](https://help.monsterasp.net/websites/configuration/environment-variables), [Data Protection keys](https://help.monsterasp.net/websites/configuration/data-protection-keys) e [backups](https://help.monsterasp.net/websites/manage/backups). ASP.NET Core documenta permissões mínimas e a proteção do repositório de chaves: [Data Protection configuration](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0). MailKit documenta `STARTTLS` e a validação predefinida de certificados: [README oficial](https://github.com/jstedfast/MailKit).
