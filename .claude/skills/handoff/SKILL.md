---
name: handoff
description: Write a handoff so a fresh Claude Code session can carry on this work with a small context. Use when a hook says HANDOFF DUE, when the user types /handoff, or when the user asks to hand over, wrap up the session or start fresh.
---

# Handoff

A handoff is a short file that lets a new session pick up exactly where this one stopped, without re-reading this whole conversation. It is the only thing the new session gets besides the project's own CLAUDE.md files and the lessons file, so it must stand on its own.

## 1. Find the paths

If the hook message named the files, use exactly those paths. Otherwise:

- Branch: `git symbolic-ref --short HEAD` (works before the first commit; detached HEAD: `detached`; not a git repo: `no-git`). Replace anything that isn't a letter, digit, `.`, `_` or `-` with `-` to get the slug.
- Handoff file: `.handoff/<slug>.md` in the project root.
- Lessons file: `.handoff/lessons.md`.
- If `.claude/handoff.json` exists, its `handoffDir` and `lessonsFile` win.

## 2. Write the handoff file

Overwrite the file with this shape. Be specific: real file paths, function names, commands, error text. No padding. Aim for 60 to 150 lines.

```
---
status: open
branch: <branch>
written: <ISO date and time>
from_session: <session id or link if known>
next_model: <opus | sonnet | haiku>
next_effort: <low | medium | high>
---
# Handoff: <the task in one line>

## The task
What was asked, in the user's terms, and what "done" looks like.

## Done so far
Short list of what is finished and verified (tests passing, pushed, deployed).

## Where it stands
Branch, uncommitted changes, files half changed and what is left in each, build and test state right now.

## Next steps
Numbered. The first one exact enough to start without thinking.

## Decisions and why
Choices made with the user or found the hard way, so the next session doesn't redo the argument.

## Mistakes and lessons
What went wrong and what fixed it. Copy the lasting ones to the lessons file too.

## Watch out for
Traps, flaky tests, things the user said not to touch, open questions for the user.

## Useful commands
Build, test, run, deploy commands that worked here.
```

`status: open` must be its own line exactly like that: the hooks look for it.

### Choosing next_model and next_effort

Pick for the work that is left, not the work already done:

| Work left | Model | Effort |
|---|---|---|
| Mechanical edits, renames, copy changes, docs | haiku | low |
| Routine features, tests, small fixes | sonnet | medium |
| Most real development | opus | medium |
| Hard debugging, design, risky migrations, security | opus | high |

## 3. Update the lessons file

`.handoff/lessons.md` is read at the start of every session, so keep it short (under about 50 lines) and useful:

- Add lessons from this session as one-line bullets: `- <rule>. (<why, a few words>) <YYYY-MM-DD>`.
- Merge duplicates, delete ones no longer true, keep the newest wording.
- A lesson about one part of the project belongs in that part's own CLAUDE.md (see the split-notes skill). Move it there instead.
- Don't record what the code or git history already says.

## 4. Hand over

### Cloud session (claude.ai/code; `CLAUDE_CODE_REMOTE` is `true`)

The container is thrown away, so the files must be pushed:

1. `git add .handoff/<slug>.md .handoff/lessons.md` and commit as `Handoff: <task in a few words>`. Push to the session's branch.
2. If the `mcp__claude-code-remote__create_session` tool is available, start the next session with it:
   - `source_url`: the repo's GitHub URL (`git remote get-url origin`, as https).
   - `source_revision` and `outcome_branch`: this branch.
   - `model` and `effort`: from the handoff file.
   - `title`: this session's title plus "(cont.)".
   - `prompt`: `Carry on from the handoff in .handoff/<slug>.md. Read it first, check it against the code, then start at Next steps.`
   Then tell the user in two lines: the handoff is pushed and the new session is running (give its id). Stop working here.
3. If that tool isn't available, tell the user to start a new session on this branch and paste that same prompt.

### VS Code, desktop app or terminal

Tell the user in one line: "Handoff saved to `<path>`. Type /clear and the fresh session will pick it up (suggested: /model <m>, /effort <e>)." Then stop. Don't start new work in this session.

Commit the handoff file only if the user commits work in this project as you go; otherwise leave it for them.

## 5. When the user says not yet

If the user wants to finish something first, create the empty file the hook named (`.handoff/.state/snooze-<session id>`) and carry on. The hook stops asking for this session.
