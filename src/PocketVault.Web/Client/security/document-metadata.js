// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Edição dos metadados de um documento já enviado (nome e descrição). Função pura: não toca em
// rede, DOM nem armazenamento, e nunca regista o conteúdo — só devolve o novo registo para cifrar.

// Contrato do Desktop: DocumentMetadataLimits.FileName (DocumentMetadata.cs). Partilhado com o envio.
export const MAX_DOCUMENT_FILE_NAME = 260;

/// O carimbo é Unix em milissegundos (Date.now): o descodificador dos metadados exige um inteiro seguro.
function requireUnixMs(value) {
    if (!Number.isSafeInteger(value)) throw new Error("updatedUtc");
}

/// Devolve um NOVO objeto congelado com o nome e a descrição editados; o original não é mutado.
/// Tudo o resto (contentId, tamanho, hash, blocos, ligações, criação…) é preservado tal como está.
/// Lança Error("fileName") quando o nome fica vazio após aparar ou excede 260 caracteres ou contém / \ ou :.
export function withEditedMetadata(plain, { fileName, description }, nowUnixMs) {
    requireUnixMs(nowUnixMs);
    const name = typeof fileName === "string" ? fileName.trim() : "";
    if (name.length === 0 || name.length > MAX_DOCUMENT_FILE_NAME || /[/\\:]/.test(name)) throw new Error("fileName");
    const text = typeof description === "string" ? description.trim() : "";
    return Object.freeze({ ...plain, fileName: name, description: text.length > 0 ? text : null, updatedUtc: nowUnixMs });
}

/// Devolve um NOVO objeto congelado com o conteúdo substituído (contentId, tamanho, SHA-256, blocos e
/// tipo). `uploaded.contentId` já vem em formato GUID. Mantém nome, descrição, ligações e criação: o
/// utilizador escolheu o nome, não o ficheiro novo. Mesmas formas que o envio inicial (Desktop:
/// DocumentMetadata.Validate), para a cifra dos metadados nunca falhar aqui e fechar o cofre.
/// Lança Error("contentSha256" | "sizeBytes" | "totalChunks") quando o resultado do envio é inválido.
export function withReplacedContent(plain, uploaded, file, nowUnixMs) {
    requireUnixMs(nowUnixMs);
    if (!(uploaded.plaintextSha256 instanceof Uint8Array) || uploaded.plaintextSha256.length !== 32) throw new Error("contentSha256");
    if (!Number.isSafeInteger(uploaded.totalContentBytes) || uploaded.totalContentBytes < 1) throw new Error("sizeBytes");
    if (!Number.isInteger(uploaded.totalChunks) || uploaded.totalChunks < 1) throw new Error("totalChunks");
    const mediaType = typeof file.type === "string" && file.type.length > 0 ? file.type : "application/octet-stream";
    return Object.freeze({
        ...plain,
        contentId: uploaded.contentId,
        sizeBytes: uploaded.totalContentBytes,
        contentSha256: uploaded.plaintextSha256,
        totalChunks: uploaded.totalChunks,
        mediaType,
        ciphertextBytes: 0,
        updatedUtc: nowUnixMs
    });
}

/// Decide se os metadados substituídos ainda podem ser aplicados depois de um await: o mesmo cofre
/// desbloqueado, o painel em vista (não em edição) e o mesmo documento selecionado.
export function mayApplyReplacement({ sameGeneration, state, mode, sameTarget }) {
    return sameGeneration === true && state === "unlocked" && mode === "view" && sameTarget === true;
}

/// Igual para a edição de metadados: o mesmo cofre desbloqueado, o formulário ainda aberto e o mesmo documento.
/// Se já não se aplica, o registo gravado só é juntado à lista (sem mexer na seleção nem no painel).
export function mayApplyEdit({ sameGeneration, state, mode, sameTarget }) {
    return sameGeneration === true && state === "unlocked" && mode === "edit-document" && sameTarget === true;
}

/// Revisão conhecida de cada documento desde que o cofre foi carregado ou desde a última gravação desta
/// sessão. É ela (e não uma consulta fresca) que condiciona o update, para que uma alteração feita noutro
/// dispositivo produza um 409 real em vez de ser sobrescrita em silêncio. Só guarda ids e revisões.
export function createRevisionStore() {
    const known = new Map();
    return Object.freeze({
        set(documentId, entry) {
            const { recordId, revision } = entry ?? {};
            // O recordId real é o identificador de 16 bytes do transporte (Uint8Array); aceita-se também texto não vazio.
            const validId = recordId instanceof Uint8Array ? recordId.length > 0 : typeof recordId === "string" && recordId.length > 0;
            if (!validId) throw new Error("recordId");
            if (revision === undefined || revision === null) throw new Error("revision");
            known.set(documentId, Object.freeze({ recordId, revision }));
        },
        get(documentId) { return known.get(documentId) ?? null; },
        delete(documentId) { known.delete(documentId); },
        clear() { known.clear(); }
    });
}
