import { Composition } from "remotion";
import { Empty } from "./Empty.jsx";

// No video has been decided yet. This one composition exists so the project opens, and so the
// first real one starts from the product's own tokens rather than from colours typed again.
export function Root() {
    return (
        <Composition
            id="Empty"
            component={Empty}
            width={1920}
            height={1080}
            fps={30}
            durationInFrames={30}
        />
    );
}
