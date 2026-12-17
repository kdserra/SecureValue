import { execFileSync } from "node:child_process";

const stable = /^v\d+\.\d+\.\d+$/;
const preview = /^(v\d+\.\d+\.\d+)(?:\.(\d+))?-preview$/;

export function previewTag(tags, onCommit) {
  // A retry must finish the original release even after a promotion.
  const reserved = onCommit.filter(tag => preview.test(tag));
  if (reserved.length > 1) throw new Error("Multiple preview tags on this commit");
  if (reserved.length === 1) return reserved[0];

  const base = tags.filter(tag => stable.test(tag))
    .sort((a, b) => a.localeCompare(b, "en", { numeric: true })).at(-1);
  if (!base) throw new Error("No stable release tag found");

  let revision = 0;
  for (const tag of tags) {
    const match = preview.exec(tag);
    if (match?.[1] === base && match[2]) {
      revision = Math.max(revision, Number(match[2]));
    }
  }
  return base + "." + (revision + 1) + "-preview";
}

if (import.meta.main) {
  const list = (...args) => execFileSync("git", ["tag", "--list", ...args], { encoding: "utf8" })
    .trim().split(/\r?\n/);
  console.log(previewTag(list("v*"), list("--points-at", process.env.GITHUB_SHA, "v*-preview")));
}
