## Way of working

- Docs live only in /docs: architecture.md, design-system.md, decisions.md, prd.md
- Do not create new .md files. Update the existing ones.
- Record decisions as one dated line in decisions.md
- No Code Comments unless its small explanations about complex functions that do something or smth. no justifications, no decisions inside code comments.
- Commit messages in Conventional Commits format (feat:, fix:, refactor:, style:, chore:, docs:, ...).
- New features reach main only through a pull request, never by a direct push, and are released only by a version tag.
- No project-specific memories should be saved outside the project directory. Add them to this CLAUDE.md at the Bottom. If any are already saved there, add them to this CLAUDE.md.

## Release notes

- Every release description follows the pattern of the earlier ones. Before a release, read the last few with `gh release view <tag>` and write the new one the same way: icon with the three intro lines beside it, "What's new?", the link to the issues.
- The release workflow publishes GitHub's generated notes. Replace them with `gh release edit <tag> --notes-file <file>` as soon as the release is out.
- Only list what players notice, in short lines: "added …", "improved …", "bug where … fixed". No pull request list, nothing about website or CI.
- The icon and "Refer to" stand on the same line in the source. With a blank line between them GitHub pushes the text down.

## The README contains only:

1. Name and one sentence on what it is. What it solves, not how it works internally.
2. Screenshot or GIF. For an app with a UI this is the strongest part of the whole README.
3. Features: three to six bullet points, only what is actually in, nothing planned.
4. Installation for users: link to the DMG or the releases, system requirements.
5. Development: prerequisites (Rust, Node, pnpm with versions), then the commands to copy.
6. Build: how to build a release.
7. Optional: acknowledgements etc.

### Project-specific Memories
