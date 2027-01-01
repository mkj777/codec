import assert from "node:assert/strict";
import { registerHooks } from "node:module";
import { test } from "node:test";

registerHooks({
  resolve: (name, context, next) =>
    next(name === "react" ? "preact/compat" : name.startsWith("./") && context.parentURL.includes("/src/") ? `${name}.ts` : name, context),
});
const { h } = await import("preact");
await import("../src/name.ts");
const { useApp } = await import("../src/store.ts");

const tinted = (node) => {
  if (Array.isArray(node)) return node.map(tinted).join("");
  if (typeof node !== "object") return String(node);
  return node.props.class === "name" ? `[${node.props.children}]` : tinted(node.props.children);
};

test("every text an element shows tints the app's name, and a game's title stays as it is", () => {
  assert.equal(tinted(h("button", null, "Close Sundown")), "Close [Sundown]");
  assert.equal(tinted(h("p", null, "Sundown ", "is Sundown")), "[Sundown] is [Sundown]");
  useApp.setState({ games: [{ name: "Sundown Hills" }] });
  assert.equal(tinted(h("div", null, "Sundown Hills")), "Sundown Hills");
  assert.equal(tinted(h("div", null, "Sundown is up to date")), "[Sundown] is up to date");
});
