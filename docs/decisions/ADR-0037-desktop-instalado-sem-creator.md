# ADR-0037 — O Desktop passa a ser instalado: sem Creator, sem deteção de remoção de disco

**Estado:** aceite · **Data:** 2026-09-30 · **Relacionadas:** ADR-0003, ADR-0006, ADR-0007, ADR-0009,
ADR-0016, ADR-0018, ADR-0021, ADR-0022

**Não altera:** o formato do cofre, a criptografia, ou qualquer regra de `security-invariants.md`
além da que está listada abaixo (a 16, indiretamente, pela remoção do gatilho de emergência).

## Contexto

O PocketVault Desktop nasceu para correr de uma pen: sem instalação, sem Registo, sem AppData,
cada caminho persistente derivado de `AppContext.BaseDirectory` (a pasta onde o `.exe` está). Uma
app separada, `PocketVault.Creator`, instalava, atualizava e reparava essa cópia na pen.

A razão de fundo é a **performance**: o cofre é SQLite com `synchronous=FULL`, e cada commit são escritas aleatórias pequenas, que numa pen medida custam cerca de 20 ms cada (0,21 MB/s em RND4K Q1T1; ver `docs/storage-characterisation.md`). O produto foi medido, afinado e é suportado no disco do computador.

O dono decidiu que já não quer nenhuma das duas coisas: o Desktop passa a ser uma app instalada
normalmente no Windows, como qualquer outra, com um instalador a sério.

## Decisão

1. **Sem `PocketVault.Creator`.** Os quatro projetos de produção
   (`Creator.App`/`.Application`/`.Infrastructure`/`.Elevated`), os três de teste
   (`Creator.UnitTests`/`.IntegrationTests`/`.UpdateFixture`) e `tools/PocketVault.Creator.ReleaseTool`
   são removidos. Confirmado antes desta decisão: zero acoplamento de código com o
   `PocketVault.App` principal (só partilhavam ficheiros de tema por convenção) e nenhum workflow
   de CI os construía ou testava — a remoção não risca nada do que já funciona hoje.
2. **Dados em `%LOCALAPPDATA%\PocketVault`**, não mais ao lado do executável. Mesma estrutura de
   subpastas de sempre (`data`, `backups`, `config`, `logs`, `tmp`); só a raiz muda de
   `AppContext.BaseDirectory` para `Environment.GetFolderPath(SpecialFolder.LocalApplicationData)`.
   `ADR-0003` (publicação self-contained, sem trimming/single-file) continua válida tal e qual: o
   instalador empacota a mesma pasta publicada de sempre, só muda o que a acompanha.
3. **Instalador MSI, via WiX Toolset.** Não assinado, exatamente pela razão do `ADR-0007`: sem
   chave de assinatura em CI, o SmartScreen continua a avisar, e o aviso continua a ser explicado
   ao utilizador em vez de escondido. O atalho do Menu Iniciar e a entrada em "Programas e
   Funcionalidades" passam a ser geridos pelo próprio Windows Installer — não é a app a escrever no
   Registo, é o mecanismo padrão do MSI, a mesma distinção que já existia para qualquer outra app
   Windows normal.
4. **Sem deteção de remoção de disco.** Uma instalação fixa não desaparece a meio de uma sessão da
   forma que uma pen desaparecia — o gatilho de emergência do `ADR-0016`
   (`WM_DEVICECHANGE`/`DBT_DEVICEREMOVECOMPLETE`, o sondar periódico da pasta base,
   `EmergencyShutdownWatchdog`, o evento `VolumeUnavailable`) perde a premissa que o justificava e é
   removido por inteiro. O bloqueio manual e o automático por inatividade não mudam nada — só o
   terceiro gatilho, o de "a pen foi puxada", deixa de existir.
5. **`AGENTS.md`** troca a regra "Persistent paths must derive from `AppContext.BaseDirectory`. Do
   not use the Registry, AppData..." por uma que aponta para `%LOCALAPPDATA%\PocketVault` como raiz
   e continua a proibir a app escrever diretamente no Registo — a distinção do ponto 3 acima é o
   que torna isto compatível com o MSI.

## O que isto não muda

- **A criptografia do cofre é a mesma.** Argon2id, AES-GCM, o formato dos envelopes — nada disto
  depende de onde o ficheiro vive no disco.
- **O Web não é afetado.** As três referências a `AppContext.BaseDirectory` em
  `PocketVault.Web.Infrastructure` resolvem caminhos relativos à pasta de implantação do próprio
  serviço ASP.NET no G4 — um servidor instalado normalmente, nunca uma pen — e ficam exatamente
  como estão.
- **`ADR-0003`** (pasta self-contained, sem trimming) continua a valer sem alteração nenhuma.

## Consequências

- `docs/overview.md` deixa de poder abrir com "offline e portátil... arranca da pen" — a app
  continua offline (nunca precisa de rede para abrir o cofre), mas deixa de ser portátil no sentido
  em que era.
- `security-invariants.md` perde o gatilho de emergência por remoção de disco como um dos casos
  cobertos pela invariante 16 (zerar a chave nunca alcança uma operação que já a segura) — a
  invariante em si continua a valer para os gatilhos que restam (bloqueio manual, por inatividade).
- ADR-0006, ADR-0007, ADR-0009, ADR-0016, ADR-0018, ADR-0021 e ADR-0022 ganham, cada uma, uma nota
  de atualização a apontar para este ADR — nenhuma é apagada, seguindo o precedente já dado pelo
  ADR-0035 ao ADR-0036.

## Alternativas rejeitadas

- **Deixar a app escolher a pasta no primeiro arranque** (continuar a admitir uma pen, só que por
  escolha): mantinha toda a complexidade da deteção de remoção de disco só para um caso de uso que
  o próprio dono já não quer. Rejeitado — mais simples ter um único sítio fixo.
- **MSIX em vez de MSI**: exige ou uma loja, ou confiança explícita no certificado de quem instala,
  para correr sem restrições — mais fricção para quem instala sem assinatura do que um MSI clássico,
  que já lida bem com "não confiável, instalar mesmo assim" através do SmartScreen, tal como o ZIP
  de hoje.

### Reabertura delimitada — prova MSIX/AppContainer (2026-10-16)

O proprietário reabriu esta alternativa **apenas** para planeamento e uma prova técnica descartável
numa VM isolada, com autorização dada em 2026-10-16. Esta autorização não seleciona MSIX, não muda a
distribuição MSI, os caminhos persistentes, as ACLs do produto, o modelo de suporte ou a direção de
ADR-0037. Não autoriza instalar/ativar hipervisor no host, alterar o instalador existente, executar
migração, usar um cofre real, assinar/publicar pacote ou fechar o gate same-user sem evidência.

A prova deve usar pacote/manifesto e dados sintéticos temporários dentro da VM, testar identidade
real de pacote, isolamento contra sibling da mesma conta, persistência e fluxos mínimos relevantes
(WPF, SQLite/WAL/SHM, TEMP/documentos, DPAPI sintética, clipboard sintético e shell/IPC). Nenhuma
alteração de ACL em `%LOCALAPPDATA%\PocketVault` real é permitida. O relatório da prova deve separar
comportamento observado de garantias documentadas e declarar qualquer fluxo incompatível. Se uma VM
isolada e descartável não estiver disponível, a execução fica suspensa; a alternativa MSIX continua
rejeitada e a arquitetura aprovada não muda.
