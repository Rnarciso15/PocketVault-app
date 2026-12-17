# Especificação de pesquisa

Implementação local: índice JSON pequeno, compilado apenas com artigos `published`; sem serviço remoto, recolha de consultas, conta ou persistência. JavaScript local faz correspondência literal por título, descrição, categoria, tags, keywords, sinónimos e texto, com normalização de acentos. Resultados mostram título e descrição e navegam para a URL permanente. Preview carrega o índice da saída isolada e pode incluir drafts com aviso.

Estados necessários: vazio antes da consulta; resultados; sem resultados com categorias relacionadas; consulta inválida/longa; índice indisponível com navegação normal utilizável. Limitar comprimento e normalizar texto no cliente. Não colocar o conteúdo digitado em URL, logs, analytics ou armazenamento duradouro. Não existe serviço de busca de consultas sem resultado nesta fase.

Pesquisa tem label associado, atalho Ctrl/⌘+K, limite de 100 caracteres e resultados numa região live. A consulta não é colocada em URL, logs, analytics ou armazenamento duradouro. Não existe serviço de busca de consultas sem resultado. Os testes verificam geração/exclusão do índice; pesquisa com acento foi observada no browser local.
