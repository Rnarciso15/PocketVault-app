# ADR-0051 — licença Lifetime Local assinada e offline

Data: 2026-10-11. Estado: aceite no âmbito do pedido de implementação da Fase 3A.

## Contexto

Fases 2A–2E separam direitos, catálogo, persistência e administração. O Desktop precisa de uma prova permanente de Lifetime Local que não dependa da disponibilidade do alojamento nem de chaves do cofre. Esta fase não autoriza UI/enforcement ou emissão comercial real.

## Decisão

Usar ECDSA sobre curva nomeada P-256/SHA-256, assinatura P1363 com 64 bytes e formato comercial binário versionado `PVLL`/v1. Assinar exatamente header, KeyId e todos os campos. Limitar a prova a 256 bytes e os identificadores ASCII a 64 caracteres. Rejeitar versão desconhecida, excesso/truncagem/trailing bytes, identificadores vazios, datas inválidas, direitos diferentes de LifetimeLocal e produto diferente de `pocketvault`. Nenhum algoritmo é selecionado pelo cliente. Ver desenho e formato.

Validação por keyring público SPKI, limitado e copiado na construção, vindo exclusivamente da composição confiável/release. Não aceitar chaves incluídas no payload ou descarregadas na rede. A rotação normal retém chaves públicas antigas; não existe chave de produção ou chave sintética predefinida no produto.

Modelo/codec no Core, portas/caso de uso na Application, verificador/store na Infrastructure. Backend separado em Web.Application/Web.Infrastructure. Assinador recebe explicitamente um handle privado de duração controlada pelo operador, sem gerar/exportar/persistir o segredo. Emissão exige decisão de autoridade interna, ainda sem implementação ou registo runtime. Não há endpoints, migrações, processo comercial, billing ou novas dependências.

Guardar apenas bytes assinados em `%LOCALAPPDATA%/PocketVault/config/lifetime-local.license`, por escrita temporária/flushing/substituição. Ler com limite e verificar em cada consulta. Caminho tem de permanecer sob AppDataVaultPaths e usar `.license`; esta é proteção contra configuração acidental, não contra um processo local hostil ou reparse points. Não usar DPAPI/hardware binding, nem localização do executável/USB. Portable continua não integrado.

Validação local não usa relógio/Internet: emissão regista UTC por relógio injetável no backend, sem expiração periódica. Resultado válido concede exclusivamente Lifetime; cloud=null, quota=0. Conta assinada prepara associação comercial mas não autentica a pessoa, nem basta para desconto no backend. Cofres, Argon2id e AES-256-GCM permanecem independentes.

## Consequências e limites

Restauro local aceita a mesma prova válida e não depende do emissor. Transferência/reemissão/recuperação de conta exigirão registos e autorização backend. Sem verificação online obrigatória/hardware, cópia, rollback de revisão e revogação instantânea não podem ser impedidos. Compromisso de chave exige plano de reemissão/recuperação, sem retirada injustificada de públicas históricas. Identidade estável é LicenseId/revisão, não hash da assinatura ECDSA.

Antes de ligar emissão real: preparar autoridade persistente, autenticação/autorizações operacionais, idempotência/estado de concessão, auditoria, política de transferência/reembolso/compromisso e custódia/backup/rotação das chaves. Não reutilizar a chave de cofre, TLS ou qualquer segredo de cliente para assinar licenças.

## Emenda de produto — autenticação inicial de planos pagos — 2026-10-24

A [ADR-0061](ADR-0061-autenticacao-inicial-e-associacao-dos-planos-pagos.md) determina que Lifetime Local exige conta PocketVault e autenticação online inicial para ativar/associar o direito. Depois de ativada, a licença continua permanente e validável offline; o unlock não exige rede. Esta emenda não altera PVLL/v1 nem concede direito Cloud. Como PVLL/v1 já assina `AccountId`, a autoridade de ativação tem de derivar/confimar essa associação na sessão autenticada e nunca aceitar a conta fornecida pelo cliente como fonte de direito. O fluxo atual de importação local não cumpre esta nova regra e necessita de adaptação planeada.

Preservar compatibilidade com PVLL/v1. Antes de alterar importação, emissão, account binding ou armazenamento, inventariar provas/estados existentes, avaliar cópia/restauro/reativação e aprovar plano de compatibilidade/migração. O keyring de release continua vazio e não há evidência de licenças comerciais reais; não inventar migração nem gerar chave nesta fase.
# Adenda de implementação — Fase 3B (2026-10-15)
