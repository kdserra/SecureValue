import assert from "node:assert/strict";
import test from "node:test";
import { previewTag } from "./preview-version.mjs";

const history = ["v3.1.4", "v3.1.5-preview", "v3.1.8-preview", "dev-v3.1.9-preview"];

test("start at revision one despite higher legacy previews", () => {
  assert.equal(previewTag(history, []), "v3.1.4.1-preview");
  assert.equal(previewTag([...history, "v3.1.4.1-preview"], []), "v3.1.4.2-preview");
});

test("advance the highest revision numerically even with gaps or unrelated tags", () => {
  const tags = ["v3.1.10", ...history, "v3.1.10.10-preview", "v3.1.10.9-preview",
    "v3.1.4.99-preview", "v4.0.0-rc.1"];
  assert.equal(previewTag(tags, []), "v3.1.10.11-preview");
});

test("patch, minor and major promotions each reset the revision", () => {
  for (const stable of ["v3.1.5", "v3.2.0", "v4.0.0"]) {
    assert.equal(previewTag([...history, "v3.1.4.9-preview", stable], []), stable + ".1-preview");
  }
});

test("retry existing reservations without renumbering after promotion", () => {
  for (const tag of ["v3.1.5-preview", "v3.1.4.2-preview"]) {
    assert.equal(previewTag([...history, "v4.0.0"], [tag]), tag);
  }
  assert.throws(() => previewTag([], []), /No stable/);
  assert.throws(() => previewTag(history, ["v3.1.5-preview", "v3.1.8-preview"]), /Multiple/);
});
