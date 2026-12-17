---
id: PVH-ARTICLE-0009
title: Create and restore a backup
slug: local-vault/create-and-restore-a-backup
description: A tutorial with a test vault to create a Desktop backup, see where it lives and rehearse the restore without touching real data.
category: cofre-local
subcategory: copias-de-seguranca
tags: [tutorial, backup, restore, recovery]
keywords: [create backup, restore backup, backup copy]
synonyms: [vault backup, restore vault]
intent: create a copy of the vault and rehearse the restore on a test vault
type: tutorial
locale: en
platforms: [Windows Desktop]
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: "state as of 2026-12-16 (branch integracao-ux-2026-12-05): full backup, external copy, deleting backups and CSV export"
status: published
reviewed: 2026-12-16
sources:
  - path: src/PocketVault.App/Views/BackupsView.xaml
    evidence: '"Backups" page, "Criar backup" button, progress panel with "Cancelar", "Onde estão" card, list and "Restaurar…" button'
  - path: src/PocketVault.App/Presentation/BackupsViewModel.cs
    evidence: '"Restaurar" confirmation, password prompt, verification, warnings about documents and result messages'
  - path: src/PocketVault.App/Presentation/BackupsViewModel.Presentation.cs
    evidence: full backup creation, question for large backups, progress, missing-documents warning and the type of each list row
  - path: docs/full-backup-button-2026-11-11.md
    evidence: decision to connect the full backup to the button (ADR-0068), retention and error handling
  - path: src/PocketVault.App/Views/MasterPasswordPrompt.xaml
    evidence: '"Password principal" dialog, "Confirma para continuar", buttons "Cancelar" and "Continuar"'
  - path: docs/decisions/ADR-0106-exportacao-de-palavras-passe-e-janela-preta-em-partilhas-2026-12-12.md
    evidence: unencrypted CSV export, with a warning and the master password asked again; format name,url,username,password,note
  - path: docs/full-backup-design.md
    evidence: design of the full backup container (entries, notes, metadata and document content)
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0005]
prerequisites: [PocketVault Desktop with a test vault and a made-up entry; do not rehearse the restore on the main vault]
limitations: [texts were read in the code and not on an installation; the copy lives on the same computer by default; the full backup was rehearsed in automated tests with synthetic data, not on a real installation]
changes: ["2026-12-16: copy outside the computer (USB stick), deleting backups, unencrypted CSV export; old screenshots removed because they show the previous page", "2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0009","locale":"pt-PT","sha256":"4930bf05258ef7b697d15e0ec76b414c4a7e0fceb9cc28327bc2197a6d9a08bb","product_version":"estado de 2026-12-16 (ramo integracao-ux-2026-12-05): backup completo, cópia externa, apagar backups e exportação em CSV"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Goal

Create a backup of a test vault, see where it lives and rehearse the restore, so you know what happens before you need it for real.

## Availability

The description was read in the code, with no concrete installation. Button and message names (which appear in Portuguese in the app, shown here in quotes) must be confirmed in the version you use.

> **Warning.** Do this rehearsal with a disposable vault. A restore replaces the vault's current data with that of the backup. Do not try it on your main vault.

## Before you start

- A test vault open, with at least one made-up entry (see [Create your first vault and save an entry](../getting-started/create-your-first-vault.md)).
- The master password of that test vault: the restore asks for it again.

## Steps: create the backup

1. In the side menu, **FERRAMENTAS** group, choose **Backups**. The page shows the title "Backups" and, if there is none yet, "Ainda não há backups" (no backups yet) and "Cria o primeiro: fica guardado neste computador, cifrado." (create the first one: it is kept on this computer, encrypted).
2. Press **Criar backup**. The backup the button creates is always **full**: it carries passwords, notes, settings and the Documents files, all encrypted. If the vault has no documents yet, the backup carries only the database but is still of the full type.
   - If the backup is large (the code asks from about 512 MB), "Criar um backup grande?" appears with the estimated size and the number of documents. You can confirm with **Criar backup** or give up; giving up creates nothing ("Backup não criado.").
3. While it works, the button shows "A criar backup…" and a panel appears with "A criar o backup…", a percentage, a progress bar and the **Cancelar** button. Cancelling leaves no half-written file and does not change the vault ("Criação da cópia cancelada."). Locking the vault during the backup also interrupts it.
4. When it finishes, the status shows "✓ Backup completo criado" with the size and the number of documents, and the top of the page changes to "Último backup" (last backup) with the time elapsed.
5. Under **Backups neste computador** the new row appears, with the date written out, the type ("Completo"), the size and the "a mais recente" (the latest) tag. Older backups made before this change, and those PocketVault makes by itself before importing or restoring, appear as "Só a base de dados" (database only).
6. Read the **Onde estão** (where they are) card: it shows the backups folder. The text says they are kept "Neste computador, na pasta de dados do PocketVault" and warns: "Se perderes o computador, perdes também estes backups: copia-os de vez em quando para outro sítio." (if you lose the computer, you lose these backups too: copy them somewhere else now and then).

The card adds that each new backup "leva passwords, notas, definições e os ficheiros dos Documentos, tudo cifrado", that older ones marked "Só a base de dados" do not carry the documents, and it estimates how much space a new backup takes.

If a document file no longer exists on disk, the backup is still made, without that file, and the page shows the warning "Alguns documentos ficaram de fora" (some documents were left out) with the count (never the names).

PocketVault automatically keeps the most recent full backups (the last ten, one per day for the last five days and one per week for the last four weeks) and deletes the older ones. With large documents this can take a lot of space; the size of a new backup is shown on the **Onde estão** card.

## Copy the backup outside the computer (USB stick or external disk)

A backup only on the same computer does not protect you if the computer is lost. On the **Backups** page, the **Copy outside this computer** card (in the app, «Cópia fora deste computador») saves an encrypted copy on an external drive:

1. Plug in the stick or external disk.
2. Press **Choose folder…** and select a folder on the drive. PocketVault remembers the folder.
3. Press **Create external copy**. A full backup (with documents) is created in that folder. If PocketVault says "The chosen drive is not available. Plug it in or choose another folder.", plug the drive in or choose another folder; if there is no room, it says how much is needed.
4. Eject the drive safely. Keep it somewhere safe: the copy is encrypted, but it is still a copy of your vault.

To take your vault to another computer with this copy, see [Install PocketVault and take your vault to another computer](../getting-started/install-and-carry-your-vault.md).

## Delete old backups

In **Backups on this computer**, the **Delete…** button (it appears with the mouse or focus over the row, like **Restore…**) asks "Delete the backup of" followed by the date. Confirm with **Delete**: "This backup is deleted from this computer and cannot be recovered. The vault and the other backups are not changed." It only deletes backup files (`.pvbak` and `.pvbak-full`) in PocketVault's backup folder; never the vault.

## Export passwords to another manager (CSV)

The **Export to another manager** card creates an **unencrypted CSV** file with your passwords (columns `name,url,username,password,note`) so you can import them elsewhere. **It is not a backup**: anyone who opens the file reads all your passwords.

1. Press **Export…** and read the "Export the passwords?" warning. Choose **Continue**.
2. Type the **master password** again (PocketVault checks it before exporting).
3. Choose where to save the file. Neither the path nor the content is logged.
4. After importing into the other manager, **delete the CSV**: "The file is not encrypted: delete it after importing." Only passwords go in; notes and documents are left out.

## Steps: restore the backup (test vault only)

1. Change the test vault so there is a visible difference, for example add a new made-up password.
2. In **Backups**, hover over the backup's row (or focus it with the keyboard). The **Restaurar…** button only appears on that row when the mouse or focus is over it. Press it.
3. PocketVault asks "Restaurar o backup de" followed by the date. It explains that "O cofre é bloqueado e os dados atuais são substituídos por este backup. Antes, o PocketVault guarda um backup do estado atual." (the vault is locked and the current data is replaced by this backup; before that, PocketVault saves a backup of the current state). Focus starts on **Cancelar**. To continue, press **Restaurar**.
4. The **Password principal** dialog opens ("Confirma para continuar") with the text: "Para restaurar «file name» é preciso a Master Password do cofre que está nessa cópia." Enter the test vault's password and press **Continuar**. The password requested is that of the vault inside the backup, and the dialog calls it "Master Password" although the sign-in screen calls it "Password principal".
5. The status shows progress: "A verificar a cópia de segurança..." and then "A preparar o restauro..." with a percentage.
6. Extra questions may appear if documents differ:
   - **Restaurar apaga documentos mais recentes?** Appears if the current vault has documents the backup does not; the button is **Restaurar mesmo assim**. The text warns that deleting is permanent.
   - **Restaurar sem os documentos em falta?** Appears if the backup refers to documents that cannot be recovered; the button is **Restaurar parcialmente** and the vault is marked incomplete until that is resolved.
7. The vault locks and is replaced. At the end the status says "✓ Cópia restaurada. Desbloqueia novamente o cofre."
8. Open the vault with the master password (the **Abrir cofre** screen).

## Result and check

- The made-up entry added in step 1 should no longer exist, and those that existed when you created the backup should be there.
- **Backups** also shows a row tagged "guardado antes de um restauro" (saved before a restore): it is the backup of the previous state that PocketVault made before replacing the data.

## If something goes wrong

- "Restauro cancelado." or "Restauro cancelado. Nada foi alterado.": you gave up at some step; the previous vault stayed where it was.
- "A Master Password não abre o cofre desta cópia.": the password you entered is not that of the vault inside the backup.
- "Esta cópia de segurança está danificada e não pode ser restaurada. O cofre atual não foi alterado." (this backup is damaged and cannot be restored; the current vault was not changed).
- "Não foi possível criar o backup." with the hint "Confirma que há espaço livre e permissões na pasta de backups, e tenta outra vez." (check there is free space and permissions on the backups folder, and try again).
- If the disk does not have room for the full backup, PocketVault refuses before it starts writing and tells you how much space is needed and how much there is; free up space or delete old backups and try again.
- "Não foi possível ler a pasta dos backups. O cofre não foi alterado.", with the **Tentar outra vez** (try again) link.

## Limits

- The backup is on the same computer as the vault. To protect against losing the computer, copy the backups folder to another place under your control. A backup is an encrypted file, but it still asks for the master password of the vault that created it.
- A backup does not replace the master password or the recovery kit: without them, you cannot open what is inside.
- Do not send the backup or the data folder to support; see [Asking for help without sharing secrets](../security/asking-for-help-safely.md).

## What has not been rehearsed yet

- **What the backup includes for documents.** Automated tests with synthetic data show that the button creates a full backup and that restoring into a clean data folder recovers entries, notes, metadata and document content. It has not yet been rehearsed on a real installation, with a vault with many large documents, nor on an almost-full disk or a USB stick; confirm the texts of the progress panel and of the large-backup question in the version you use.
- **Restoring from a backup older than this change.** A "Só a base de dados" backup refers to the documents but does not carry them: if the files no longer exist on this computer, the restore warns and only goes ahead partially with your confirmation.
- Whether the **Restaurar…** button is still visible only on hover or focus (as the code indicates) on a real installation, and how that behaves with screen readers.
- How many backups are kept: the code talks about a retention that keeps the list under twenty rows, but this article does not state a number.
- Restoring a copy that came from another computer (for example from a USB stick) has not been tried end to end: the route in [Install PocketVault and take your vault to another computer](../getting-started/install-and-carry-your-vault.md) follows the code, not a real trial.
- The screens on this page changed (external copy and export cards, Delete… button): the old screenshots were removed until a new capture of the current version exists.

## Related articles

- [Local backups: what you should know](local-backups-explained.md)
- [Backup and sync: what changes?](backup-and-sync.md)
- [Create your first vault and save an entry](../getting-started/create-your-first-vault.md)
- [Install PocketVault and take your vault to another computer](../getting-started/install-and-carry-your-vault.md)
