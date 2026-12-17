# Ícones locais dos serviços

`catalog.json` é a fonte comum dos domínios, cores, monogramas, recursos e proveniência. `service-icon.js` normaliza HTTP/HTTPS e rejeita userinfo, esquemas estranhos e controlos. A cor reconhece o sufixo mais específico; um ficheiro de marca só é usado no domínio exato ou nos subdomínios expressamente aprovados. Nenhum URL provoca pedidos de favicon ou sai do cliente para resolver uma marca.

`node design-system/tools/build.mjs` gera os adaptadores C#/JavaScript e CSS em `design-system/generated/`. O WPF inclui os PNG locais; Web/extensão encapsulam os mesmos bytes num único SVG com vistas, acompanhado de `NOTICE.txt`. O ficheiro comum é pré-carregado; a marca é escolhida por fragmento local, que não é enviado ao servidor. Não existem pedidos HTTP com o domínio da credencial no caminho. A CSP não é relaxada e os pixels foram comparados com os originais no browser. Os 72 domínios reconhecidos não significam 72 logótipos: apenas os seis recursos aprovados em 2026-11-04 estão ativos; os restantes usam monogramas. Recursos ausentes conservam o monograma.

## Proveniência preservada

Os seis PNG e as atribuições foram reconciliados por hash com a worktree de consolidação. A decisão anterior exige evidência na origem para identificar uma credencial; a licença da coleção Simple Icons não é tratada como licença de cada marca. Os registos de origem, licença, condições e SHA-256 constam do catálogo. Geometrias aproximadas de Microsoft/X foram retiradas.

O LinkedIn original está em `branding/social/`, com proveniência própria, para ligar ao perfil no rodapé. Não está no catálogo de credenciais: as diretrizes consultadas não confirmam esse uso. Não existe obtenção remota automática nem suporte novo a ícones personalizados no payload; esse trabalho continua separado e depende da compatibilidade de escrita documentada noutra worktree.
