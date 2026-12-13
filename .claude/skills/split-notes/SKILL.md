---
name: split-notes
description: Split a project's notes into a short root CLAUDE.md plus one CLAUDE.md per area (folder), so each session only loads the notes for the part it works on. Use when the user asks to split, slim or organise CLAUDE.md, or when the root CLAUDE.md is over about 150 lines.
---

# Split notes by area

Claude Code always loads the root `CLAUDE.md`. A `CLAUDE.md` inside a folder is loaded only when Claude reads files in that folder. So rules that only matter for one area should live in that area's folder, and the root file stays small. That is what keeps the starting context low.

## Steps

1. Read the root `CLAUDE.md`, any files it imports with `@`, and `.handoff/lessons.md`.
2. List the project's areas from the folder layout. Typical splits:
   - .NET / C#: one per project under `src/` (core logic, UI, data, services), plus `tests/`.
   - Websites: `theme/` or `src/` front end, `api/` or server code, `content/`, build and deploy config.
   - Android / mobile: app shell, screens, platform glue, build (Gradle or workload) setup.
   - Non-code work: one per folder of documents, clients or campaigns, plus a style guide.
   The templates in this plugin's repo under `templates/area-notes/` show a starting shape for each.
3. Sort every rule into one of:
   - **Root**: true everywhere (what the project is, how to build and test, naming, language and tone rules, git rules).
   - **Area**: only true inside one folder. Move it to `<folder>/CLAUDE.md`.
   - **Gone**: says what the code already shows, or is no longer true. Drop it.
4. Write the area files. Each starts with one line saying what the folder is, then short rules. No repeats of root rules.
5. Leave a short "Areas" list in the root file: folder, one line each, so a session knows where to look.
6. Show the user the before and after line counts and the list of files changed. Don't commit unless they ask.

Keep the meaning of every rule exactly. If a rule's area is unclear, leave it in the root.
