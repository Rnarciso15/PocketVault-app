# Arquitetura da informação

## Navegação

1. **Começar** — visão geral, requisitos, criar o primeiro cofre de teste e glossário.
2. **Cofre local** — entradas, pesquisa, pastas, gerador, importação, exportação e cópias de segurança.
3. **Conta e acesso** — diferença entre password principal e conta Web; MFA e recuperação apenas quando o fluxo estiver verificado.
4. **Notas e documentos** — uso local e disponibilidade por licença, com limites explícitos.
5. **Planos** — Free, Lifetime Local, Pro Cloud e Família; páginas públicas só após direitos e oferta operacional serem confirmados.
6. **Web e sincronização** — arquitetura, estado, compatibilidade e resolução de conflitos; publicar apenas após validação ponta a ponta.
7. **Extensão** — modos local/Cloud, instalação e autofill; publicar instruções apenas para modo e versão validados.
8. **Segurança e privacidade** — fronteiras, dados cifrados, limites do modelo, boas práticas e comunicação responsável.
9. **Resolução de problemas** — sintomas observáveis, recolha segura de diagnóstico e escalamento.
10. **Referência** — requisitos, glossário, versões, fontes e limitações conhecidas.

Categorias são taxonomia editorial, não afirmação de disponibilidade. Categorias futuras sem artigos publicados não aparecem na navegação pública.

## Páginas transversais

- Início com tarefas comuns, estado da versão documentada e ligações de suporte.
- Índice por categoria, etiquetas e estado de revisão.
- Artigo com breadcrumbs, conteúdo principal, índice contextual, data de revisão, estado/planos aplicáveis e relações.
- Pesquisa com estado vazio, erro e indicação de que a pesquisa cobre apenas conteúdo publicado.
- 404 com regresso à pesquisa/início; sem expor caminhos internos.

Slugs estáveis, minúsculos, ASCII e hierárquicos: `/pt-PT/comecar/criar-cofre-de-teste/`. Traduções partilham `id` mas têm slug/idioma próprios; canonical e `hreflang` só quando as duas versões existem e foram revistas.
