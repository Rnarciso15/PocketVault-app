# ADR-0101 — Distribuição do Desktop pela Microsoft Store (MSIX x64)

- Estado: **Aceite como direção; implementação parcial** · Data: 2026-12-05
- Contexto: projeto académico gratuito, AGPL, offline first (ADR-0092); sem verba para certificado comercial. O instalador Inno/MSI não assinado dispara avisos do SmartScreen.
- Decisão do autor: distribuir o Desktop apenas pela Microsoft Store em MSIX x64; a Store assina o pacote. Supersede, só para a distribuição, a recusa prévia de MSIX do ADR-0037 (que reservava o MSIX a prova numa VM); as regras de segurança mantêm-se.
- Consequências: atualizador interno e atalhos desligados em modo pacote (`PackagedApp`, `StorePackagedWindowsIntegration`); a app continua sem escritas no Registry e sem mudar caminhos (`AppDataVaultPaths`), formato do cofre ou criptografia.
- Em aberto (decisão do autor, `docs/msix-store-submission-2026-12-05.md` §3): virtualização de `%LOCALAPPDATA%` (`unvirtualizedResources`, pode ser recusada) vs armazenamento privado do pacote (perde dados ao desinstalar sem cópia de segurança).
- Não decide: submissão, declarações legais, nome da app, instalação de ferramentas. Nada está certificado nem publicado.
