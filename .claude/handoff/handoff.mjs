#!/usr/bin/env node
// Session handoff for Claude Code.
// One script, called by hooks with the event name as its first argument:
//   session-start | user-prompt | stop | pre-compact | post-compact
// It counts compactions, watches how big the context is, and when a session
// has compacted N times and grown past the limit again, it makes Claude write
// a handoff file so a fresh session can pick the work up with a small context.
// It never throws: any problem is logged to the state folder and the hook exits 0.

import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { execFileSync } from 'node:child_process';

const DEFAULTS = {
  handoffAfterCompactions: 2,  // hand off once this many compactions have happened...
  handoffAtTokens: 300000,     // ...and the context is this big again
  hardHandoffAtTokens: 0,      // 0 = off. Hand off at this size whatever the compaction count
  renagEveryTokens: 50000,     // if a handoff was asked for and not written, ask again after this much growth
  handoffDir: '.handoff',
  lessonsFile: '.handoff/lessons.md',
  injectMaxChars: 9000,        // hooks may add at most 10,000 characters
  lessonsMaxChars: 3000,
};

const event = process.argv[2] || '';
let input = {};
let projectDir = process.cwd();
let cfg = DEFAULTS;

try {
  input = readStdin();
  projectDir = process.env.CLAUDE_PROJECT_DIR || input.cwd || process.cwd();
  cfg = loadConfig(projectDir);
  run();
} catch (err) {
  log(`${event}: ${err && err.stack || err}`);
}
process.exit(0);

function run() {
  const state = loadState();
  switch (event) {
    case 'session-start': return onSessionStart(state);
    case 'user-prompt': return onUserPrompt(state);
    case 'stop': return onStop(state);
    case 'pre-compact': return onPreCompact(state);
    case 'post-compact': return onPostCompact(state);
    case 'status': return printStatus(state);
    default: log(`unknown event "${event}"`);
  }
}

// ---------- events ----------

function onSessionStart(state) {
  const source = input.source || 'startup';
  const parts = [];
  let userNote = '';

  if (source === 'compact') {
    countCompaction(state);
    const n = state.compactions;
    const limit = cfg.handoffAfterCompactions;
    parts.push(`[handoff] Context was compacted (${n} so far in this session). Write any lesson learnt into ${cfg.lessonsFile} as you go, not at the end.`);
    if (n >= limit) {
      parts.push(`[handoff] This session has compacted ${n} times. When it reaches about ${fmt(cfg.handoffAtTokens)} tokens it will hand off to a fresh session. Keep work in small, committed steps.`);
    }
    if (state.handoffDue && !state.handoffWritten) {
      parts.push(`[handoff] A handoff is due. Before anything else, run the handoff skill and write the handoff file.`);
    }
  }

  if (source === 'startup' || source === 'clear') {
    const file = handoffFile();
    const doc = readText(file);
    if (doc && /^status:\s*open\s*$/m.test(doc)) {
      const rel = path.relative(projectDir, file);
      parts.push(
        `[handoff] A previous session handed this work over. Pick up from it. File: ${rel}\n` +
        `Read it, check "Where it stands" against the real files and git status, then carry on from "Next steps".\n\n` +
        clip(doc, cfg.injectMaxChars),
      );
      // Mark it taken so it is not injected again by the next new session.
      const stamped = doc.replace(/^status:\s*open\s*$/m, `status: picked-up ${new Date().toISOString()} by ${input.session_id || 'unknown'}`);
      fs.writeFileSync(file, stamped);
      const model = field(doc, 'next_model');
      const effort = field(doc, 'next_effort');
      if (!isRemote() && (model || effort)) {
        userNote = `Handoff picked up from ${rel}. It suggests` +
          (model ? ` /model ${model}` : '') + (model && effort ? ' and' : '') + (effort ? ` /effort ${effort}` : '') + '.';
      }
    }
  }

  if (source !== 'resume') {
    const lessons = lessonsText();
    if (lessons) parts.push(`[handoff] Lessons from earlier sessions in this project (${cfg.lessonsFile}):\n${lessons}`);
  }

  saveState(state);
  if (parts.length || userNote) {
    out({
      ...(userNote ? { systemMessage: userNote } : {}),
      hookSpecificOutput: { hookEventName: 'SessionStart', additionalContext: clip(parts.join('\n\n'), 9800) },
    });
  }
}

function onUserPrompt(state) {
  if (state.handoffWritten && !isRemote() && !state.remindedAfterWrite) {
    state.remindedAfterWrite = true;
    saveState(state);
    out({ systemMessage: `This session already wrote its handoff (${path.relative(projectDir, handoffFile())}). Type /clear to carry on in a fresh, small session.` });
  }
}

function onStop(state) {
  const tokens = contextTokens();
  if (tokens) state.lastTokens = tokens;

  // Did Claude write the file we asked for?
  if (state.handoffRequestedAt && !state.handoffWritten && handoffWrittenSince(state.handoffRequestedAt)) {
    state.handoffWritten = true;
    state.handoffWrittenAt = Date.now();
    saveState(state);
    const rel = path.relative(projectDir, handoffFile());
    out({
      systemMessage: isRemote()
        ? `Handoff written to ${rel}.`
        : `Handoff written to ${rel}. Type /clear and the fresh session will pick it up.`,
    });
    return;
  }

  // Never block twice in a row: if this stop is already the result of our block, let it end.
  if (input.stop_hook_active || state.handoffWritten || snoozed()) { saveState(state); return; }

  const reachedAfterCompactions = state.compactions >= cfg.handoffAfterCompactions && tokens >= cfg.handoffAtTokens;
  const reachedHard = cfg.hardHandoffAtTokens > 0 && tokens >= cfg.hardHandoffAtTokens;
  const due = state.handoffDue || reachedAfterCompactions || reachedHard;
  if (!due) { saveState(state); return; }

  // Asked before and Claude did not write it: only ask again after real growth.
  if (state.handoffRequestedAt && tokens < (state.requestedAtTokens || 0) + cfg.renagEveryTokens) {
    saveState(state); return;
  }

  state.handoffDue = true;
  state.handoffRequestedAt = Date.now();
  state.requestedAtTokens = tokens;
  saveState(state);

  const rel = path.relative(projectDir, handoffFile());
  const why = reachedHard
    ? `the context is about ${fmt(tokens)} tokens`
    : `this session has compacted ${state.compactions} times and is about ${fmt(tokens)} tokens again`;
  out({
    decision: 'block',
    reason:
      `HANDOFF DUE: ${why}. Every further message re-reads all of that, so hand over now.\n` +
      `Run the handoff skill.\n` +
      `1. Always: write ${rel} (status: open) and update ${cfg.lessonsFile}. These are local files.\n` +
      (isRemote()
        ? `2. Cloud session: if CLAUDE.md has a "Session handoff" section allowing it, commit and push those two files and start the next session as the skill says. If not, ask the user whether to push and start the next session.\n`
        : `2. Tell the user in one line to type /clear to continue in a fresh session.\n`) +
      `If the user said earlier not to hand off yet, create the empty file ${path.relative(projectDir, snoozeFile())} instead and stop.`,
  });
}

function onPreCompact(state) {
  const n = state.compactions + 1;
  const last = n > cfg.handoffAfterCompactions;
  if (last && !state.handoffWritten) { state.handoffDue = true; saveState(state); }
  // Plain stdout from PreCompact becomes extra instructions for the summary.
  process.stdout.write([
    'When you summarise, keep these and drop the rest (tool output, file dumps, dead ends already resolved):',
    '1. The task, and what "done" looks like.',
    '2. Decisions made and why.',
    '3. Files changed, and the state of each (done, half done, untested).',
    '4. Mistakes made and what fixed them, as short lessons.',
    '5. Open todos, and the exact next step.',
    '6. Build, test and run commands that worked.',
    last ? '7. This is the last compaction before a handoff: make the summary complete enough to write a handoff file from it alone.' : '',
  ].filter(Boolean).join('\n'));
}

function onPostCompact(state) {
  countCompaction(state);
  saveState(state);
}

function printStatus(state) {
  process.stdout.write(JSON.stringify({ projectDir, branch: branch(), handoffFile: handoffFile(), config: cfg, state, tokensNow: contextTokens() }, null, 2) + '\n');
}

// ---------- helpers ----------

// PostCompact and SessionStart(compact) both fire after a compaction, and two
// installs (plugin and repo kit) may both run: count once per minute at most.
function countCompaction(state) {
  const now = Date.now();
  if (state.lastCompactCountedAt && now - state.lastCompactCountedAt < 60000) return;
  state.compactions = (state.compactions || 0) + 1;
  state.lastCompactCountedAt = now;
}

// Context size = what the last main-thread request sent: input + cache write + cache read.
function contextTokens() {
  const file = input.transcript_path;
  if (!file || !fs.existsSync(file)) return 0;
  const size = fs.statSync(file).size;
  const want = Math.min(size, 4 * 1024 * 1024);
  const fd = fs.openSync(file, 'r');
  const buf = Buffer.alloc(want);
  fs.readSync(fd, buf, 0, want, size - want);
  fs.closeSync(fd);
  const lines = buf.toString('utf8').split('\n');
  for (let i = lines.length - 1; i >= 0; i--) {
    const line = lines[i];
    if (!line.includes('"usage"')) continue;
    let rec;
    try { rec = JSON.parse(line); } catch { continue; }
    if (rec.type !== 'assistant' || rec.isSidechain) continue;
    const u = rec.message && rec.message.usage;
    if (!u) continue;
    return (u.input_tokens || 0) + (u.cache_creation_input_tokens || 0) + (u.cache_read_input_tokens || 0);
  }
  return 0;
}

function handoffWrittenSince(ms) {
  const file = handoffFile();
  try {
    const st = fs.statSync(file);
    return st.mtimeMs >= ms - 2000 && /^status:\s*open\s*$/m.test(fs.readFileSync(file, 'utf8'));
  } catch { return false; }
}

function branch() {
  const git = a => execFileSync('git', a, { cwd: projectDir, stdio: ['ignore', 'pipe', 'ignore'], timeout: 3000 }).toString().trim();
  try { return git(['symbolic-ref', '--short', 'HEAD']); } catch { /* detached, or not a repo */ }
  try { git(['rev-parse', '--git-dir']); return 'detached'; } catch { return 'no-git'; }
}

function handoffFile() {
  const slug = branch().replace(/[^A-Za-z0-9._-]+/g, '-');
  return path.join(projectDir, cfg.handoffDir, `${slug}.md`);
}

function stateDir() {
  const dir = path.join(projectDir, cfg.handoffDir, '.state');
  if (!fs.existsSync(dir)) {
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(path.join(dir, '.gitignore'), '*\n');
  }
  return dir;
}

function stateFile() { return path.join(stateDir(), `${safe(input.session_id || 'unknown')}.json`); }
function snoozeFile() { return path.join(stateDir(), `snooze-${safe(input.session_id || 'unknown')}`); }
function snoozed() { return fs.existsSync(snoozeFile()); }

function loadState() {
  const s = readJson(stateFile()) || {};
  return { compactions: 0, ...s };
}

function saveState(state) {
  state.updatedAt = new Date().toISOString();
  fs.writeFileSync(stateFile(), JSON.stringify(state, null, 2));
}

function loadConfig(dir) {
  const user = readJson(path.join(os.homedir(), '.claude', 'handoff.json')) || {};
  const proj = readJson(path.join(dir, '.claude', 'handoff.json')) || {};
  const c = { ...DEFAULTS, ...user, ...proj };
  for (const [k, env] of [['handoffAtTokens', 'HANDOFF_AT_TOKENS'], ['handoffAfterCompactions', 'HANDOFF_AFTER_COMPACTIONS'], ['hardHandoffAtTokens', 'HANDOFF_HARD_AT_TOKENS']]) {
    if (process.env[env]) c[k] = Number(process.env[env]);
  }
  return c;
}

function lessonsText() {
  // If CLAUDE.md already imports the lessons file, Claude Code loads it itself.
  const claudeMd = readText(path.join(projectDir, 'CLAUDE.md')) || '';
  if (claudeMd.includes(`@${cfg.lessonsFile}`)) return '';
  const t = readText(path.join(projectDir, cfg.lessonsFile));
  return t ? clip(t.trim(), cfg.lessonsMaxChars) : '';
}

function isRemote() { return process.env.CLAUDE_CODE_REMOTE === 'true'; }
function field(doc, name) { const m = doc.match(new RegExp(`^${name}:\\s*([^\\n#]+)`, 'm')); return m ? m[1].trim() : ''; }
function clip(t, max) { return t.length <= max ? t : t.slice(0, max) + '\n[...cut, read the file for the rest]'; }
function fmt(n) { return n >= 1000 ? `${Math.round(n / 1000)}k` : String(n); }
function safe(s) { return String(s).replace(/[^A-Za-z0-9._-]+/g, '_'); }
function readText(f) { try { return fs.readFileSync(f, 'utf8'); } catch { return null; } }
function readJson(f) { try { return JSON.parse(fs.readFileSync(f, 'utf8')); } catch { return null; } }
function out(obj) { process.stdout.write(JSON.stringify(obj)); }

function readStdin() {
  if (process.stdin.isTTY) return {};
  try {
    const raw = fs.readFileSync(0, 'utf8');
    return raw.trim() ? JSON.parse(raw) : {};
  } catch { return {}; }
}

function log(msg) {
  try { fs.appendFileSync(path.join(stateDir(), 'errors.log'), `${new Date().toISOString()} ${msg}\n`); } catch { /* nothing more we can do */ }
}
