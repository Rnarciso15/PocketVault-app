// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createMasterKeyDeriver } from "@pocketvault/browser-core/kdf/argon2id-loader";
import { KdfAssetLoadError } from "./kdf-asset-error.js";

// Os recursos do Web mantêm os caminhos e a política de cache existentes.
export const deriveMasterKey = createMasterKeyDeriver(async simd => {
    const path = simd
        ? "/security/argon2id/dist/simd.wasm"
        : "/security/argon2id/dist/no-simd.wasm";
    const response = await fetch(path, { cache: "no-store" });
    if (!response.ok) {
        throw new KdfAssetLoadError(response.status);
    }
    return response.arrayBuffer();
});
