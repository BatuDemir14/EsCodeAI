# Slash commands and the agent to-do list

## Slash commands

Typing `/` at the start of the chat input opens the command menu (ArrowUp/ArrowDown to move, Enter to run or
complete, Tab to complete, Escape to close). Every entry shows its source.

| Kind | Commands | What happens |
|---|---|---|
| App (built-in) | `/clear`, `/compact`, `/model <model>`, `/mode <mode>`, `/index`, `/help` | Runs the existing app action (new chat, compaction, model / mode selection, code index build, show the menu). Nothing is sent to the model. |
| Prompt (built-in) | `/review`, `/init` | Sent as typed; the backend expands it into a review prompt / an `AGENTS.md` draft prompt. |
| Custom | `.escode/commands/<name>.md` in a workspace root, `commands/<name>.md` in the application data directory | Sent as typed; the backend expands it. The chat shows what you typed. |
| Skill | enabled skills | `/name` activates the skill as before. |

Text that starts with an unknown `/word` is sent as normal text. `GET /api/commands?workspaceId=` (or
`?workspacePath=`) lists the prompt commands; the command text itself is never returned.

### Custom command files

```markdown
---
description: Fix the failing tests
mode: debug
model: some-model-id
---
Fix the failing tests in $ARGUMENTS and explain the cause.
```

- The file name is the command name: lower-case letters, digits, `-`, `_`, at most 40 characters.
- `$ARGUMENTS` is replaced by everything typed after the name; without it, the arguments are appended.
- Limits: 16 KB per file (a larger file is skipped, not cut), 50 files per directory. Broken front matter,
  an empty body or a binary file skips the file with a reason shown in the API response.
- Files are read only from inside their real directory; a symbolic link that leaves the workspace root (or the
  user commands directory) is skipped.
- Unknown front matter keys (for example `allowed-tools`) are ignored and never honoured.

### Precedence

1. Built-in names (`clear`, `compact`, `model`, `mode`, `index`, `help`, `review`, `init`) always win; a file
   with one of these names is skipped.
2. On a collision between a user command and a workspace command, the user command keeps the name. The
   workspace command stays listed as shadowed and is reachable only as `/workspace:<name>`.
3. Among several workspace roots, the first root wins.

### What a command may change

A command's text is treated exactly like a prompt the user typed. Every invocation is announced with its source.

| Setting | Workspace command (project content) | User command (own data directory) | Built-in |
|---|---|---|---|
| Prompt text | yes | yes | yes |
| `mode` | only a mode that grants no permission the chosen mode lacks (narrowing) | same rule | – |
| `model` | never (ignored, with a notice) | only a model the chosen provider offers; the provider never changes; a notice names the model | – |
| Provider, tools, approval policy, thinking level, turn limits | never | never | never |

## Agent to-do list (`update_todos`)

- Arguments: `{"todos":[{"id","content","status"}]}` with `status` one of `pending`, `in_progress`,
  `completed`. The whole list is sent every time and replaces the previous one.
- Rejected with an explanatory message (the previous list stays): an empty list, more than one `in_progress`,
  an unknown status, duplicate or missing ids, empty content, more than 50 items, content over 300 characters.
- Offered in every mode, read-only ones included: it reads and writes no files.
- An accepted change is streamed as a `todos` event and stored with the turn's assistant message
  (`todos` in the existing message JSON), so it survives an app restart, compaction and is rolled back by a rewind.
- The current list is put in front of the next turn's user message (never into the cached system prompt) while
  steps are open.
- Loop guard: a successful update is neither progress nor a repeated call; a round of only list updates counts
  as a round without progress; a rejected update counts as a failed call.
- The chat shows the list pinned above the input, collapsible, with completed / total.
