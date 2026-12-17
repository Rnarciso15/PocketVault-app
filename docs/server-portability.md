# Portabilidade operacional do PocketVault Server

## Estado atual

da raiz do site, HTTPS e configuração fornecida pelo operador. Não conhece G4, Tailscale, IIS, letras de drive ou um
domínio nos modelos, casos de uso, rotas ou contratos de sync.

O deployment atualmente usado é Windows/IIS/Tailscale. Essa é uma escolha operacional, não uma capacidade já
portável para VPS, Linux ou cloud. Esta tabela separa explicitamente os dois níveis.

| Elemento | Papel conceptual | Adaptador/dependência atual | Para mudar de host |
|---|---|---|---|
| Processo HTTP e TLS | servir HTTPS e encerrar o processo de forma controlada | ASP.NET Core atrás de IIS | escolher serviço/reverse proxy e gerir certificado/TLS no novo host |
| Acesso privado de rede | defesa em profundidade, não autenticação | Tailscale | firewall/VPN/rede privada equivalente; autorizações continuam na aplicação |
| Segredos de deployment | proteger connection string e bootstrap local | DPAPI `LocalMachine` em Windows | novo `IRecoverySecretStore`, com rotação, ACL e ensaio de restauro próprios |
| Blocos de documentos | bytes cifrados fora do site | caminho configurado e `DiskDocumentContentStore` | volume acessível só ao processo, fora da raiz pública, backup e restauro testados |
| Backups | base, documentos e cópia cifrada independente | scripts e rotina do operador Windows | mecanismo do host que cumpra a mesma evidência de restauro real |

## Limites de configuração

réplica quando aplicável, `AllowedHosts`, política de escrita, segredos e TLS. Nenhum destes valores vem do browser,
Desktop, bearer ou pedido HTTP. O endpoint configurado no Desktop é igualmente independente: é um único URI HTTPS
local e não informa o Server sobre onde persistir dados.

## Critério para suportar outro ambiente

Antes de declarar um novo host suportado, é obrigatório demonstrar:

1. configuração sem segredo no repositório e armazenamento de segredos apropriado ao host;
2. HTTPS e limites de origem/host equivalentes;
3. caminhos de documentos fora da raiz pública, permissões mínimas e teste contra traversal;
5. migrações, CAS, idempotência, documentos e autenticação exercitados nesse adaptador;
6. atualização, rollback operacional e monitorização documentados.

Não se acrescenta Docker, cloud, um segundo fornecedor SQL, um gestor de segredos ou suporte Linux apenas para cumprir
uma etiqueta de portabilidade. Cada um requer necessidade concreta, ADR e a revisão de dependências da ADR-0042.
