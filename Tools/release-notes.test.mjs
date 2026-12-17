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

test("title-only stable notes match the stock preset", async () => {
  const input = context("fix(unity): handle nested values");
  assert.equal(await generateNotes({}, input), await original({ preset: "conventionalcommits" }, input));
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
