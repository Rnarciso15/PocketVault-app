import { AbsoluteFill } from "remotion";
// The Web's tokens, which are the Desktop design system's: one place where a colour is written.
import "../../../src/PocketVault.Web/wwwroot/tokens.css";

export function Empty() {
    return <AbsoluteFill style={{ background: "var(--bg-app)" }} />;
}
