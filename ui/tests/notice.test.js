import assert from "node:assert/strict";
import { registerHooks } from "node:module";
import { test } from "node:test";

registerHooks({
  resolve: (name, context, next) =>
    next(name === "react" ? "preact/compat" : name.startsWith("./") && context.parentURL.includes("/src/") ? `${name}.ts` : name, context),
});
const { receive, scan } = await import("../src/store.ts");
const { useNotices } = await import("../src/notice.ts");

const report = (more) =>
  receive({ on: "import", active: true, scanning: true, background: false, queued: 0, processing: 0, added: 0, skipped: 0, failed: 0, outcome: "None", issues: [], ...more });
const ended = (outcome, more) => report({ active: false, scanning: false, outcome, ...more });
const cards = () => useNotices.getState().notices.filter((n) => !n.leaving).map((n) => `${n.kind}: ${n.text}`);

test("a search has one notice from its start to its result, and again for the next search", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  for (const [outcome, more, result] of [
    ["Completed", { added: 2 }, "done: Scan complete"],
    ["Incomplete", { issues: [{ name: "A", reason: "B" }] }, "warning: Scan finished with gaps"],
    ["Stopped", {}, "error: The scan failed"],
  ]) {
    scan();
    assert.deepEqual(cards(), ["working: Looking for games"]);
    report({ queued: 1, added: 1 });
    assert.deepEqual(cards(), ["working: Adding games, 50%"]);
    report({ queued: 3, added: 1 });
    assert.deepEqual(cards(), ["working: Adding games, 50%"]);
    ended(outcome, more);
    assert.deepEqual(cards(), [result]);
    assert.equal(useNotices.getState().notices.length, 1);
  }
});

test("a search in the background that finds nothing says nothing and leaves no old result", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  scan();
  ended("Completed");
  report({ background: true });
  ended("Completed", { background: true });
  assert.deepEqual(cards(), []);
});
