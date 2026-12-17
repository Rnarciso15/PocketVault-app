# Regras editoriais

- Língua inicial: português de Portugal, simples e preciso. Manter nomes de controlos exatamente como aparecem na versão documentada.
- Distinguir sempre: implementado no código, validado num teste, distribuído ao público e disponível no serviço. Não os tratar como sinónimos.
- Datas em ISO 8601; usar versão/build ou commit quando conhecido. Se não conhecido, declarar “versão não confirmada”.
- Promessas comerciais só a partir da decisão atual e depois de confirmar que o direito está ativo no produto. Não inventar preços, IVA, retenção, compatibilidade, limites ou calendário.
- Tutoriais usam apenas dados sintéticos e incluem disponibilidade, pré-requisitos, passos observados, resultado esperado, verificação, falhas e limitações.
- Não orientar utilizadores a enviar vault, CSV, passwords, TOTP, códigos de recuperação, ciphertext ou logs com conteúdo sensível ao suporte.
- Segurança explica limites do modelo. Evitar “impossível”, “inquebrável”, “zero knowledge” sem prova da implementação e do contexto.
- Cada afirmação técnica liga para código, ADR, teste ou relatório; fontes internas são metadados editoriais, não links públicos.
- Artigos futuros são `draft`; “não publicar” até revisão técnica e validação na versão distribuída.
- Alterações relevantes recebem nota editorial concisa e data de revisão; não duplicar ADRs nem relatórios académicos.

## Rever os guias públicos quando o produto muda

Para cada alteração de conta, autorização, sincronização ou licenciamento, procura no campo sources dos artigos os componentes tocados. Confirma o estado da versão efetivamente distribuída, revê o texto em ambos os idiomas e atualiza reviewed e a referência de versão. Atualiza o digest da tradução apenas depois da revisão editorial. O build de produção exclui traduções antigas e rascunhos.

O catálogo de 2026-12-02 documenta o estado público e assinala os percursos que pertencem ao candidato 0.5.4. A presença de um guia não significa que todas as funções nele mencionadas estejam disponíveis na edição publicada.
