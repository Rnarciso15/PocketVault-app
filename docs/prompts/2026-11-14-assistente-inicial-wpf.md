# Prompt — desenvolver o assistente inicial WPF

Trabalha no repositório PocketVault. Quero desenvolver o assistente de primeira utilização WPF e a ativação inicial da conta no browser definidos em `docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md`. Lê esse ADR integralmente: é a fonte canónica do âmbito e distingue decisões aceites, sugestões e pendências. Não voltes a perguntar escolhas já confirmadas.

Antes de alterar código, lê `AGENTS.md`, `docs/product.md`, `docs/estado-atual.md`, `docs/handoff.md`, `docs/roadmap.md`, arquitetura/invariantes e ADRs relevantes. Confirma branch, status e worktrees; o checkout da conversa tinha WIP extenso e não é automaticamente a base consolidada. Compara branches/PRs se necessário, preserva trabalho alheio e não copies implementações concorrentes em bloco. Usa as skills realmente disponíveis exigidas pelo projeto.

O resultado pretendido é:

- Instalação nova exige login online inicial em qualquer plano. A app abre o browser para autenticação na conta PocketVault e continua automaticamente depois de receber confirmação autenticada. Não basta um redirect ou flag do cliente.
- Depois da ativação, uso local permitido pelo plano funciona offline sem novo login periódico. Preserva PVLL/PVCE, expiração de direitos Cloud e autorização server-side. Free/Lifetime continuam sem Web/sync; login não concede direitos pagos.
- Conta e unlock são separados. Para cofre Cloud autorizado já existente: confirmar associação e pedir password mestra; nunca sobrescrever/fundir silenciosamente um cofre local. Não transmitir a password mestra, chaves ou plaintext.
- Configuração rápida/completa, criação/restauro, explicação da recuperação com confirmação, valores recomendados ajustáveis de bloqueio/clipboard, destino de backups adiável. Completa inclui arranque Windows/tabuleiro, importação e ligação à extensão quando disponíveis; opções secundárias podem ser adiadas. Não repetir o login obrigatório como um passo opcional.
- Retomar o último passo após interrupção, guardando apenas progresso não sensível e pedindo unlock quando necessário. Reconhecer cofre já criado. Utilizadores de versões anteriores podem adiar associação à conta e revisão de configurações, mantendo acesso aos dados.
- Backups cifrados após alterações agrupadas e por botão manual, para destino escolhido. Destino indisponível deixa backup pendente sem bloquear o cofre. Confirmar consistência/restauro, proteção dos dados/metadados e atomicidade; não confundir pasta OneDrive com sync PocketVault.

Primeiro inventaria o que já existe na base escolhida. Apresenta desenho técnico e plano faseado, com aprovação/revisão nos gates do projeto antes da implementação. Cobre o retorno seguro browser→WPF, correlação da tentativa e proteção contra repetição/interceção, cancelamento/timeout, prova de ativação, armazenamento seguro de credenciais, associação conta/cofre, transição de instalações existentes e backup externo. Não escolhas tecnologia de autenticação incompatível com as contas existentes nem cries autenticação paralela.

Há pendências reais, que não deves inventar como aprovadas: login próprio da extensão versus associação segura ao Desktop; detalhes de terminar sessão/trocar conta/reinstalar; valores de conservação/agrupamento e segurança. A ordem fina dos ecrãs e resumo final são propostas de UX. Resolve apenas as perguntas que bloqueiam a fase correspondente, continuando trabalho independente autorizado. Separa implementação WPF e extensão; não introduzas uma ponte improvisada para completar o assistente.

Mantém `AppDataVaultPaths` para cofre/estado interno e nenhuma escrita no Registry. Reconcilia explicitamente o destino externo automático de backups com a invariante de caminhos antes de implementar essa escrita. Não inventes criptografia, alteres formatos ou enfraqueças MFA/KDF/CSP. Mudanças de formato exigem ADR técnico, migração versionada, backup e compatibilidade. Preserva layers; reutiliza conta, sync, licenciamento e serviços existentes. Não acrescentes dependências sem avaliação/documentação exigida.

Após o desenho/plano aprovado, implementa por fases até concluir o âmbito autorizado, sem parar só num mockup ou plano. Não declares uma fase funcional se depender de um serviço/protocolo ainda inexistente. Usa dados exclusivamente sintéticos e testes relevantes: cancelamento/retoma, offline após ativação, cofre existente sem bloqueio retroativo, callbacks inválidos/repetidos/expirados, isolamento entre contas, destino indisponível e roundtrip de restauro. Verifica UI WPF real em perfil descartável quando possível, acessibilidade e CSP nas superfícies browser modificadas.

Executa validações aplicáveis, sempre MSBuild sequencial:

```powershell
dotnet restore
dotnet build PocketVault.slnx --configuration Release -m:1
dotnet test PocketVault.slnx --configuration Release --no-build -m:1
```

Atualiza continuidade, ADRs afetados e documentação académica proporcionalmente. Entrega alterações, evidências reais de validação, skills/agentes utilizados e limitações. Sem commit/push/deploy, instalação, operações de produção, migrações de produção, cobrança, emissão real de licenças ou dados reais sem autorização própria. A execução local com serviços descartáveis e dados sintéticos deve respeitar os gates existentes.
