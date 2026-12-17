# Réplica Web de desenvolvimento

Esta ferramenta existe apenas para validar visualmente o fluxo Web read-only com dados
**inteiramente sintéticos**. Não é um produtor de réplicas para utilizadores, não lê
`vault.db`, não participa no runtime de `PocketVault.Web` e nunca deve receber credenciais
reais.

O gerador usa o `VaultService` Desktop real, `Argon2id` com 262144 KiB / 3 iterações /
paralelismo 4, o codec PVHC/PVLT, `VaultNoteService` e os envelopes AES-256-GCM existentes. O plaintext sintético
vive apenas no código do tooling e na memória transitória do processo que o gera. A saída JSON
contém exclusivamente o `VaultHeader`, envelopes `{ entryId, envelope }` e envelopes de notas
`{ noteId, envelope }` da projeção Web v2. Não contém `revision`: no Desktop ela é metadata da
tabela `notes`, não payload cifrado, e não é necessária na réplica read-only.
Cada execução gera salt, VEK, IDs, nonces e revisões novos com o CSPRNG de produção; por isso o
ficheiro não é byte-determinístico por desenho. A lista sintética é estável, mas não se deve
substituir a aleatoriedade criptográfica por valores determinísticos.

## Correr o Web localmente, de ponta a ponta

Para registar o Authenticator e guardar entradas é preciso HTTPS, uma base de dados e dois
segredos. Os três primeiros passos fazem-se uma vez.

**1. A base de dados de desenvolvimento**, separada da de testes — a suite de testes esvazia a
`pocketvault_w2a_test` a cada corrida, o que apagaria o Authenticator e os registos:

```powershell
```

vezes. Nenhuma fica escrita em lado nenhum.

**1. A base de dados local de desenvolvimento**, separada da suite de testes. Tem de ser SQL
Server e ser provisionada explicitamente por um operador local. Os antigos ficheiros
`scripts/web-dev-database.sql` e `scripts/web-dev-reset.sql` são auxiliares PostgreSQL históricos
e não devem ser usados com o host atual. A criação/migração do esquema SQL Server tem gates e
identidades próprios; não é iniciada automaticamente pelo arranque nem por este guia.

**2. Os segredos**, fora do repositório, nos user-secrets do .NET — carregados só em Development:

```powershell
powershell -File scripts/web-dev-secrets.ps1
```

Pede a connection string da base SQL Server local sem a mostrar, valida-a sem a escrever no
repositório e gera um segredo de bootstrap aleatório, que mostra uma única vez. Guarda-o até
teres registado o primeiro Authenticator. Este script é exclusivo de Development local: não se
executa no MonsterASP.NET.

**3. Confiar no certificado HTTPS de desenvolvimento**, se o browser se queixar:

```powershell
dotnet dev-certs https --trust
```

**Depois, sempre que quiseres arrancar:**

```powershell
powershell -File scripts/web-dev.ps1
```

O build da solução compila também o JavaScript do browser com Vite (precisa de Node). Para mexer no
`src/PocketVault.Web/Client/` sem reiniciar o host, deixa a correr noutro terminal:

```powershell
cd src/PocketVault.Web; npm run watch
```

e recarrega a página: cada alteração muda o nome do ficheiro servido, portanto não é preciso Ctrl+F5.

Abrir `https://localhost:7083`. O primeiro ecrã pede o código do Authenticator: na primeira vez, abre *Configurar o
Authenticator*, cola o segredo de arranque, lê o QR com a app (ou escreve a chave) e escreve o código que ela mostra; depois
entra só com o código. Só então é pedida a password principal, que para esta fixture é:

```text
PocketVault-Web-Development-Only-2026!
```

### A réplica não pode mudar

O `VaultId` do cofre vem do cabeçalho desta réplica, e o registo do primeiro Authenticator grava-o na
base de dados — no cofre, na associação da conta e em cada registo. Uma réplica nova traz um
`VaultId` novo e deixa tudo isso associado a um cofre que já não existe.

Por isso a cópia canónica fica em `artifacts/web-dev/development-vault.json`, fora do alcance de
um `dotnet clean` e fora do controlo de versões, e o `web-dev.ps1` só a gera quando não existe. A
cada arranque copia-a para junto do host, que só a aceita como caminho relativo sob
`AppContext.BaseDirectory`; sem ela, o host falha fechado.

Se a réplica tiver mesmo de ser regenerada, aplica o procedimento aprovado de reset à base SQL
Server local e regista o Authenticator outra vez. Não reutilizar os scripts históricos PostgreSQL.

```powershell
```

## MonsterASP.NET

No MonsterASP.NET não se executa este PowerShell. Depois de criar a base MSSQL no painel, definir
no website a variável de ambiente `ConnectionStrings__PocketVaultAuth` com a connection string de
**acesso local** fornecida pelo painel e reiniciar a aplicação. A variável fica fora dos ficheiros
publicados e sobrescreve `appsettings.json`. A migração de esquema, a identidade de migração e a
publicação continuam sujeitas aos gates operacionais próprios; este guia não autoriza qualquer uma
dessas operações. Ver a documentação oficial do fornecedor sobre [variáveis de ambiente](https://help.monsterasp.net/websites/configuration/environment-variables) e [connection strings MSSQL](https://help.monsterasp.net/databases/mssql/connection-string).

Nunca introduzir uma password de cofre, dados pessoais, tokens, chaves ou uma réplica real neste
fluxo. A fixture não constitui upload, sync, autenticação Web, provisão para G4 nem autorização
para usar credenciais reais.
