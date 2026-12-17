import { generateNotes as render } from "@semantic-release/release-notes-generator";
import conventionalCommits, { DEFAULT_COMMIT_TYPES } from "conventional-changelog-conventionalcommits";

// Keep the preset's links, grouping, breaking changes and filtering. Only
// indent the parsed body under its bullet, leaving footers to the preset.
export function generateNotes({ preview = false }, context) {
  const presetConfig = {};
  if (preview) {
    presetConfig.types = DEFAULT_COMMIT_TYPES.map(type => ({ ...type, hidden: false }));
    presetConfig.types.push({ type: "other", section: "Other Changes" });
  }
  const { writer } = conventionalCommits(presetConfig);
  // Display the exact tag in the heading without changing the package version.
  const nextRelease = { ...context.nextRelease, version: context.nextRelease.gitTag };
  return render({
    preset: "conventionalcommits",
    presetConfig,
    writerOpts: {
      commitPartial: writer.commitPartial + "{{{description}}}",
      transform(commit, options) {
        // Even a push without a conventional title publishes a preview.
        const entry = writer.transform(commit, options) ??
          (preview ? writer.transform({ ...commit, type: "other" }, options) : undefined);
        if (!entry) return;
        const body = commit.body?.replace(/\r\n/g, "\n").trimEnd();
        if (body) entry.description = "\n" + body.replace(/^(?=.)/gm, "  ") + "\n";
        return entry;
      },
    },
  }, { ...context, nextRelease });
}
