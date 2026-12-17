import { execFileSync } from "node:child_process";
import { generateNotes } from "./release-notes.mjs";

const { GITHUB_SHA, GITHUB_SERVER_URL, GITHUB_REPOSITORY } = process.env;
const tag = process.argv[2];
const git = (...args) => execFileSync("git", args, { encoding: "utf8" });
// Use the pushed commit, excluding local format/staging commits and this
// preview's own tag on retry. Only compare against reachable releases.
const previous = git("describe", "--tags", "--abbrev=0", "--match", "v[0-9]*",
  "--match", "dev-v*-preview", "--exclude", tag, GITHUB_SHA).trim();
const fields = git("log", "--no-merges", "-z", "--format=%H%x00%B", previous + ".." + GITHUB_SHA).split("\0");
const commits = [];
for (let i = 0; i + 1 < fields.length; i += 2) {
  const message = fields[i + 1];
  if (!/^chore\((format|unity|release)\): .*\[skip ci\]/.test(message)) {
    commits.push({ hash: fields[i], message });
  }
}
const notes = await generateNotes({ preview: true }, {
  cwd: process.cwd(),
  options: { repositoryUrl: GITHUB_SERVER_URL + "/" + GITHUB_REPOSITORY },
  lastRelease: { gitTag: previous },
  nextRelease: { gitTag: tag, version: tag.slice("dev-v".length) },
  commits,
});
console.log(notes.trim() || "Preview of dev at " + GITHUB_SHA + ".");
