// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const DIGIT_CELLS = "[data-otp-digit]";
const OTP_LENGTH = 6;

// The native textbox remains the single accessible/autofill control; these cells only mirror its value.
// Decision (2026-11-04): six independent <input> elements break `autocomplete="one-time-code"` on iOS/Android
// (the SMS/Authenticator suggestion fills only one box on several browsers) and read as six unrelated edit fields
// to screen readers. One real control with six mirrored cells keeps the visual layout, native paste, arrow keys,
// Backspace and autofill, and validates as a single six-digit value.
export function renderOtpCode(input) {
    const cells = input?.parentElement?.querySelectorAll?.(DIGIT_CELLS);
    if (!cells || cells.length !== OTP_LENGTH) return;

    const digits = typeof input.value === "string" ? input.value.replace(/\D/g, "").slice(0, OTP_LENGTH) : "";
    const focused = input.matches?.(":focus") === true;
    const caret = Number.isInteger(input.selectionStart) && typeof input.value === "string"
        ? input.value.slice(0, input.selectionStart).replace(/\D/g, "").length
        : digits.length;
    const activeIndex = Math.min(OTP_LENGTH - 1, caret);

    if (focused) input.parentElement.setAttribute?.("data-otp-focused", "true");
    else input.parentElement.removeAttribute?.("data-otp-focused");

    for (let index = 0; index < cells.length; index += 1) {
        cells[index].textContent = digits[index] ?? "";
        if (focused && index === activeIndex) cells[index].setAttribute?.("data-otp-active", "true");
        else cells[index].removeAttribute?.("data-otp-active");
    }
}

/// The digits a pasted text contributes: everything that is not a digit is dropped ("123 456", "Code: 123456").
export function otpDigitsFromText(text) {
    return typeof text === "string" ? text.replace(/\D/g, "") : "";
}

/// Inserts pasted digits at the selection without losing the ones already typed and never beyond six digits.
export function mergePastedDigits(current, selectionStart, selectionEnd, pasted) {
    const value = typeof current === "string" ? current : "";
    const start = Number.isInteger(selectionStart) ? selectionStart : value.length;
    const end = Number.isInteger(selectionEnd) ? selectionEnd : start;
    const before = otpDigitsFromText(value.slice(0, start));
    const after = otpDigitsFromText(value.slice(end));
    return (before + otpDigitsFromText(pasted) + after).slice(0, OTP_LENGTH);
}

/// Marks the field as rejected for assistive technology and for the cells' error styling; cleared on the next edit.
export function setOtpInvalid(input, invalid) {
    if (invalid) input.setAttribute?.("aria-invalid", "true");
    else input.removeAttribute?.("aria-invalid");
    if (invalid) input.parentElement?.setAttribute?.("data-otp-invalid", "true");
    else input.parentElement?.removeAttribute?.("data-otp-invalid");
}

/// Wires one OTP input: mirrors it into the cells, merges pasted text and clears the error state on edit.
export function bindOtpCodeField(input) {
    const update = () => renderOtpCode(input);
    for (const name of ["input", "focus", "blur", "keyup", "click", "select"]) input.addEventListener(name, update);
    input.addEventListener("input", () => setOtpInvalid(input, false));
    input.addEventListener("paste", event => {
        const text = event.clipboardData?.getData?.("text");
        if (typeof text !== "string") return;
        event.preventDefault();
        input.value = mergePastedDigits(input.value, input.selectionStart, input.selectionEnd, text);
        input.dispatchEvent(new Event("input", { bubbles: true }));
    });
    return update;
}
