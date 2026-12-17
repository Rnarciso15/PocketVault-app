// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createSyntheticUnlockFixture } from "./fixture.js";

const resultElement = document.querySelector("#result");
const buttons = Array.from(document.querySelectorAll("button"));

function renderResult(result) {
    resultElement.textContent = JSON.stringify(result, null, 2);
}

async function send(operation) {
    buttons.forEach(button => { button.disabled = true; });
    resultElement.textContent = "Running synthetic runtime probe…";
    try {
        const pending = chrome.runtime.sendMessage(operation);
        if (operation.fixture) {
            operation.fixture.password = "";
        }
        const response = await pending;
        renderResult(response ?? { result: "FAIL", code: "empty_response" });
    } catch {
        renderResult({ result: "FAIL", code: "runtime_message_failed", details: "withheld" });
    } finally {
        buttons.forEach(button => { button.disabled = false; });
    }
}

document.querySelector("#run-direct").addEventListener("click", () => {
    const fixture = createSyntheticUnlockFixture();
    void send({ type: "RUN_DIRECT", fixture });
});

document.querySelector("#run-offscreen").addEventListener("click", () => {
    const fixture = createSyntheticUnlockFixture();
    void send({ type: "RUN_OFFSCREEN", fixture });
});

document.querySelector("#csp-probe").addEventListener("click", () => {
    void send({ type: "CSP_PROBE" });
});

document.querySelector("#status").addEventListener("click", () => {
    void send({ type: "CHECK_STATUS" });
});

document.querySelector("#lock").addEventListener("click", () => {
    void send({ type: "LOCK" });
});
