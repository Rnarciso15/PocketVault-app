// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const CHARACTER_SETS = Object.freeze({
    upper: "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
    lower: "abcdefghijklmnopqrstuvwxyz",
    digits: "0123456789",
    symbols: "!@#$%^&*()-_=+[]{};:,.?"
});
const AMBIGUOUS = new Set(["I", "l", "1", "O", "0"]);

function randomByte(randomBytes) {
    const value = randomBytes(1);
    if (!(value instanceof Uint8Array) || value.length !== 1) throw new Error("CSPRNG_UNAVAILABLE");
    return value[0];
}

function randomIndex(maximum, randomBytes) {
    if (!Number.isSafeInteger(maximum) || maximum < 1 || maximum > 256) throw new Error("INVALID_CHARACTER_SET");
    const accepted = Math.floor(256 / maximum) * maximum;
    let byte;
    do { byte = randomByte(randomBytes); } while (byte >= accepted);
    return byte % maximum;
}

export function generatePassword({ length, excludeAmbiguous = false, randomBytes = size => crypto.getRandomValues(new Uint8Array(size)) }) {
    if (!Number.isSafeInteger(length) || length < 12 || length > 64) throw new RangeError("INVALID_PASSWORD_LENGTH");
    const sets = Object.values(CHARACTER_SETS).map(set => [...set].filter(character => !excludeAmbiguous || !AMBIGUOUS.has(character)));
    if (sets.some(set => set.length === 0)) throw new Error("INVALID_CHARACTER_SET");
    const all = sets.flat();
    const chars = sets.map(set => set[randomIndex(set.length, randomBytes)]);
    while (chars.length < length) chars.push(all[randomIndex(all.length, randomBytes)]);
    for (let index = chars.length - 1; index > 0; index--) {
        const swap = randomIndex(index + 1, randomBytes);
        [chars[index], chars[swap]] = [chars[swap], chars[index]];
    }
    return chars.join("");
}
