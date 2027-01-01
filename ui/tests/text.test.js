import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { controller, sizeOf } from "../src/text.ts";

test("US-031: the numbers of ControllerSupportLevel mean the same on a game's page", () => {
  const source = readFileSync(new URL("../../Codec.Core/Models/Game.cs", import.meta.url), "utf8");
  const [, body] = /enum ControllerSupportLevel\s*\{([^}]*)\}/.exec(source);
  const names = body.split(",").map((name) => name.trim()).filter(Boolean);
  const words = { Unknown: "", NotListed: "No support listed", Partial: "Partial support", Full: "Full support" };
  assert.deepEqual(names, Object.keys(words));
  names.forEach((name, number) => assert.equal(controller({ ControllerSupport: number }), words[name]));
});

test("US-041: a download is counted in the unit of the whole", () => {
  assert.equal(sizeOf(2.5 * 1024 ** 3, 6.3 * 1024 ** 3), "2.5/6.3 GB");
  assert.equal(sizeOf(200 * 1024 ** 2, 6.3 * 1024 ** 3), "0.2/6.3 GB");
  assert.equal(sizeOf(12 * 1024 ** 2, 63 * 1024 ** 2), "12/63 MB");
});
