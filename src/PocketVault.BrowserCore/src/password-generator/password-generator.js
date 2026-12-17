// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// A password the browser generates for the user, so the F5 entry form has one before it saves anything.
// This mirrors PocketVault.Core.Cryptography.PasswordGenerator (the Desktop's own generator) byte for byte
// in its alphabets, its defaults and its length bounds, so a generated password looks like the same kind
// of password whichever side made it. Nothing here is a new algorithm: it is the same recipe, translated.
//
// Every draw comes from crypto.getRandomValues with rejection sampling, exactly the technique .NET's
// RandomNumberGenerator.GetInt32 uses internally. There is no Math.random anywhere in this file, and no
// `% length` without first rejecting the draws that would make it biased (AGENTS.md: never use Random for
// security-sensitive generation, and avoid modulo bias).

const UPPER = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
const LOWER = "abcdefghijklmnopqrstuvwxyz";
const DIGITS = "0123456789";
const SYMBOLS = "!@#$%^&*()-_=+[]{}:,.?";
const AMBIGUOUS = "Il1O0o";

export const MIN_LENGTH = 4;
export const MAX_LENGTH = 256;
export const DEFAULT_LENGTH = 20;

export class PasswordGeneratorError extends Error {
    constructor(message) { super(message); this.name = "PasswordGeneratorError"; }
}

const fail = message => { throw new PasswordGeneratorError(message); };

function filterAmbiguous(source, excludeAmbiguous) {
    return excludeAmbiguous ? [...source].filter(character => !AMBIGUOUS.includes(character)).join("") : source;
}

function defaultFill(buffer) {
    if (typeof crypto === "undefined" || typeof crypto.getRandomValues !== "function") fail("no secure random source");
    crypto.getRandomValues(buffer);
}

/// One uniformly-random integer in [0, exclusiveMax). Draws span the full 32-bit range and any draw at or
/// past the last multiple of exclusiveMax that fits is thrown away, so every remaining outcome is equally
/// likely — the draw that lands nowhere never gets to count for anything.
function randomInt(exclusiveMax, fill) {
    if (!Number.isInteger(exclusiveMax) || exclusiveMax <= 0) fail("invalid alphabet size");
    if (exclusiveMax === 1) return 0;
    const limit = Math.floor(0x1_0000_0000 / exclusiveMax) * exclusiveMax;
    const buffer = new Uint32Array(1);
    for (;;) {
        fill(buffer);
        if (buffer[0] < limit) return buffer[0] % exclusiveMax;
    }
}

const pick = (alphabet, fill) => alphabet[randomInt(alphabet.length, fill)];

/// The options mirror PasswordGeneratorOptions on the Desktop: same names (in camelCase), same defaults.
/// `deps.fill` is the one seam for tests — it takes a Uint32Array and fills it, exactly like
/// crypto.getRandomValues, so a test can feed a fixed sequence without touching the real RNG.
export function generatePassword(options = {}, deps = {}) {
    const length = options.length ?? DEFAULT_LENGTH;
    const uppercase = options.uppercase ?? true;
    const lowercase = options.lowercase ?? true;
    const digits = options.digits ?? true;
    const symbols = options.symbols ?? true;
    const excludeAmbiguous = options.excludeAmbiguous ?? true;
    const fill = deps.fill ?? defaultFill;

    if (!Number.isInteger(length) || length < MIN_LENGTH || length > MAX_LENGTH) fail("length out of range");

    const sets = [];
    if (uppercase) sets.push(filterAmbiguous(UPPER, excludeAmbiguous));
    if (lowercase) sets.push(filterAmbiguous(LOWER, excludeAmbiguous));
    if (digits) sets.push(filterAmbiguous(DIGITS, excludeAmbiguous));
    if (symbols) sets.push(SYMBOLS);
    if (sets.length === 0) fail("at least one character set must be selected");
    if (length < sets.length) fail("password length is too short for the selected character sets");

    const alphabet = sets.join("");
    const result = new Array(length);
    let index = 0;
    // One from each chosen set first, so a short password can never end up missing a class the user asked for.
    for (const set of sets) result[index++] = pick(set, fill);
    while (index < result.length) result[index++] = pick(alphabet, fill);

    // Fisher-Yates, so the guaranteed-one-of-each characters are not predictably at the front.
    for (let i = result.length - 1; i > 0; i--) {
        const j = randomInt(i + 1, fill);
        [result[i], result[j]] = [result[j], result[i]];
    }
    return result.join("");
}
