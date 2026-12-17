// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import {
    generatePassword, PasswordGeneratorError, MIN_LENGTH, MAX_LENGTH, DEFAULT_LENGTH
} from "../../src/PocketVault.BrowserCore/src/password-generator/password-generator.js";

// A fixed sequence of 32-bit draws, fed to `deps.fill` in order, so a test controls exactly what the
// "random" source hands back — including drawing a value that must be rejected for bias.
function sequence(values) {
    let cursor = 0;
    return buffer => {
        if (cursor >= values.length) throw new Error("sequence exhausted");
        buffer[0] = values[cursor++];
    };
}

{
    // The default password: 20 characters, no crash, and it draws only from crypto.getRandomValues.
    let calls = 0;
    const fill = buffer => { calls++; crypto.getRandomValues(buffer); };
    const password = generatePassword({}, { fill });
    assert.equal(password.length, DEFAULT_LENGTH);
    assert.ok(calls > 0, "used the injected source, not a hidden one");
}

{
    // Every selected class is honoured even at the tightest possible length (one of each).
    const password = generatePassword({ length: 4, uppercase: true, lowercase: true, digits: true, symbols: true });
    assert.equal(password.length, 4);
    assert.ok(/[A-Z]/.test(password), "has an uppercase letter");
    assert.ok(/[a-z]/.test(password), "has a lowercase letter");
    assert.ok(/[0-9]/.test(password), "has a digit");
    assert.ok(/[!@#$%^&*()\-_=+[\]{}:,.?]/.test(password), "has a symbol");
}

{
    // A long password never contains a character the caller excluded.
    const password = generatePassword({ length: 200, symbols: false });
    assert.ok(!/[!@#$%^&*()\-_=+[\]{}:,.?]/.test(password), "no symbol when symbols is off");
}

{
    // The ambiguous set (Il1O0o) never appears when excludeAmbiguous is on, the default.
    const password = generatePassword({ length: 256 });
    assert.ok(![..."Il1O0o"].some(character => password.includes(character)), "no ambiguous character");
}

{
    // Turning exclusion off lets the ambiguous characters back in — proven with a fixed draw sequence
    // that repeatedly points at 'I' (index 8 of the unfiltered uppercase alphabet). Four picks fill the
    // password, and three more feed the Fisher-Yates shuffle that follows; their value does not matter
    // here, since every position already holds the same character.
    const fill = sequence([8, 8, 8, 8, 0, 0, 0]);
    const password = generatePassword({ length: 4, uppercase: true, lowercase: false, digits: false, symbols: false, excludeAmbiguous: false }, { fill });
    assert.equal(password, "IIII");
}

{
    // Rejection sampling in action: 26 letters means the largest fair multiple of 26 under 2^32 is
    // 4294967276 (26 * 165190664... actually 26 * 165190664 overflows; the true limit is computed the
    // same way the code does it, so the test never hard-codes a number the implementation could drift
    // from unnoticed). A draw at or past that limit is thrown away and never turns into a letter, or a
    // shuffle position, by taking its remainder anyway.
    const limit = Math.floor(0x1_0000_0000 / 26) * 26;
    const rejected = limit; // the first value the implementation must throw away
    // Length 4, one class: 4 content draws plus 3 Fisher-Yates draws for a 4-character password. Only the
    // very first draw is made to collide with the rejection boundary; every other draw succeeds at once.
    const fill = sequence([rejected, rejected, 0, 1, 2, 3, 0, 0, 0]);
    let draws = 0;
    const counting = buffer => { draws++; fill(buffer); };
    const password = generatePassword({ length: 4, uppercase: true, lowercase: false, digits: false, symbols: false, excludeAmbiguous: false }, { fill: counting });
    assert.equal(password.length, 4);
    assert.ok(/^[A-Z]+$/.test(password), "only uppercase letters, as asked");
    assert.equal(draws, 9, "the two biased draws were thrown away, not reduced with % into a letter");
}

{
    // No character class selected: refuses instead of silently drawing from nothing.
    assert.throws(() => generatePassword({ uppercase: false, lowercase: false, digits: false, symbols: false }), PasswordGeneratorError);
}

{
    // A length shorter than the number of required classes can never place one of each.
    assert.throws(() => generatePassword({ length: 2, uppercase: true, lowercase: true, digits: true, symbols: true }), PasswordGeneratorError);
}

{
    // The length bounds are enforced, not merely documented.
    assert.throws(() => generatePassword({ length: MIN_LENGTH - 1 }), PasswordGeneratorError);
    assert.throws(() => generatePassword({ length: MAX_LENGTH + 1 }), PasswordGeneratorError);
    assert.throws(() => generatePassword({ length: 3.5 }), PasswordGeneratorError);
    assert.doesNotThrow(() => generatePassword({ length: MIN_LENGTH, uppercase: true, lowercase: true, digits: true, symbols: true }));
    assert.doesNotThrow(() => generatePassword({ length: MAX_LENGTH }));
}

{
    // Two calls never draw the same password from the real RNG (astronomically unlikely otherwise).
    const a = generatePassword();
    const b = generatePassword();
    assert.notEqual(a, b);
}

console.log("Password generator tests passed.");
