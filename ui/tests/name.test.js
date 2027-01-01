import assert from "node:assert/strict";
import { test } from "node:test";

const { h } = await import("preact");
await import("../src/name.ts");

const tinted = (node) => {
  if (Array.isArray(node)) return node.map(tinted).join("");
  if (typeof node !== "object") return String(node);
  return node.props.class === "name" ? `[${node.props.children}]` : tinted(node.props.children);
};

test("every text an element shows tints the app's name, except what it shows about a game", () => {
  assert.equal(tinted(h("button", null, "Close Sundown")), "Close [Sundown]");
  assert.equal(tinted(h("p", null, "Sundown ", "is Sundown")), "[Sundown] is [Sundown]");
  assert.equal(tinted(h("div", { "data-own": true }, "Sundown Hills 2")), "Sundown Hills 2");
  assert.equal(tinted(h("div", { "data-own": undefined }, "Sundown is up to date")), "[Sundown] is up to date");
});
