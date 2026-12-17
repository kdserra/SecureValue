import assert from "node:assert/strict";
import test from "node:test";
import { generateNotes as original } from "@semantic-release/release-notes-generator";
import { generateNotes } from "./release-notes.mjs";

function context(message) {
  return {
    cwd: process.cwd(),
    options: { repositoryUrl: "https://github.com/kdserra/SecureValue.git" },
    lastRelease: { gitTag: "v3.1.4" },
    nextRelease: { gitTag: "v3.1.5", version: "3.1.5" },
    commits: [{ hash: "abcdef123456", message }],
  };
}

test("stable notes only add the tag prefix to the stock heading", async () => {
  const input = context("fix(unity): handle nested values");
  const stock = await original({ preset: "conventionalcommits" }, input);
  assert.equal(await generateNotes({}, input), stock.replace("[3.1.5]", "[v3.1.5]"));
  assert.equal(input.nextRelease.version, "3.1.5");
});

test("preview headings and comparison links use tags while package versions stay bare", async () => {
  const input = context("perf: optimize serialization");
  input.lastRelease.gitTag = "v3.1.5-preview";
  input.nextRelease = { gitTag: "v3.1.4.1-preview", version: "3.1.4.1-preview" };
  const notes = await generateNotes({ preview: true }, input);
  assert.ok(notes.startsWith("## [v3.1.4.1-preview](https://github.com/kdserra/SecureValue/compare/v3.1.5-preview...v3.1.4.1-preview)"));
  assert.equal(input.nextRelease.version, "3.1.4.1-preview");
});

test("preserve Markdown, links and breaking changes without repeating footers", async () => {
  const input = context("feat: add overload\n\n- Use `Span<T>`\n- Keep **arrays**\n\nMore details.\n\nCloses #42\nBREAKING CHANGE: renamed method");
  for (const preview of [false, true]) {
    const notes = await generateNotes({ preview }, input);
    assert.ok(notes.includes("\n  - Use `Span<T>`\n  - Keep **arrays**\n\n  More details."));
    assert.ok(notes.includes("/issues/42"));
    assert.ok(notes.includes("/commit/abcdef123456"));
    assert.equal(notes.match(/renamed method/g)?.length, 1);
    assert.ok(!notes.includes("Closes #42"));
  }
});

test("preview-only entries do not change stable filtering", async () => {
  for (const title of ["ci: update workflow", "Update workflow"]) {
    const input = context(title + "\n\nPreview details.");
    assert.ok(!(await generateNotes({}, input)).includes("Preview details."));
    assert.ok((await generateNotes({ preview: true }, input)).includes("Preview details."));
  }
});
