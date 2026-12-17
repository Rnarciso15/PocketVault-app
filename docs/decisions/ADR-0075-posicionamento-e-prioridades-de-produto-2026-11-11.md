# ADR-0075 — Posicionamento e prioridades de produto (2026-11-11)

Estado: **aceite** pelo proprietário em 2026-11-11, a partir da [análise de mercado](../market-analysis-2026-11-11.md). Decide o público, a mensagem, as prioridades de paridade e a posição sobre o código. Não publica nem lança nada.

| # | Decisão | Consequência |
|---|---|---|
| 1 | **Público-alvo:** utilizadores de Windows que querem algo local e simples; profissionais e freelancers; utilizadores técnicos e conscientes da privacidade. Famílias ficam fora do foco inicial (o plano Família mantém-se no catálogo, sem prioridade de marketing). | Comunicação centrada em quem vem do KeePass/gestor do browser e em quem guarda documentos importantes; confiança verificável é essencial para os técnicos. |
| 2 | **Mensagem principal: «Local e privado — o teu cofre vive no teu computador.»** | Landing, Help e onboarding abrem com offline-first, sem telemetria, sync opcional. Não usar «zero-knowledge» sem qualificação enquanto o parecer de segurança for «NÃO APTO». |
| 3 | **Paridade prioritária após o beta:** (a) Firefox e preenchimento mais fiável; (b) passkeys e códigos TOTP no cofre; (c) saúde das passwords, verificação de fugas (k-anonimato) e Windows Hello. **Android/iOS ficam fora desta fase.** | Tarefas T24–T26. Risco aceite: a ausência de app móvel é a maior lacuna face aos concorrentes; a Web/PWA é o paliativo. |
| 4 | **Código: source-available** (código visível, licença restritiva; não é open source). | Permite auditoria pública sem permitir competir com o produto; **não** dá acesso ao SignPath Foundation (só open source). Exige ADR de licença, revisão jurídica da licença, limpeza do repositório antes de qualquer publicação (histórico sem segredos, sem documentos internos nem dados pessoais) — tarefa T27, sem publicar nada sem o gate G3/G4. |

**Custo se estiver errado:** sem app móvel o público «profissionais» pode ficar limitado a desktop; source-available gera menos confiança do que open source entre os técnicos mais exigentes e exige cuidado com a licença escolhida.
