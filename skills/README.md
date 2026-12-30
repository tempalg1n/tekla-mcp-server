# Agent Skills

Progressive-disclosure playbooks following the open [`agentskills.io`](https://agentskills.io/)
standard (`skills/<name>/SKILL.md`). Each release zip for Windows bundles this directory under
`skills\`.

## Rule: Practice Only

**Every skill in this directory must be distilled from real production Tekla Structures
sessions — never generated purely by reading the MCP server's source code.**

A good skill captures non-obvious field lessons: calls that freeze live models, version- or
locale-specific Tekla quirks, multi-user safety rules, and proven workflows that save dozens of
trial-and-error tool calls.

## Available Skills

| Skill | When to use |
|---|---|
| [`tekla-large-models`](tekla-large-models/SKILL.md) | Before running `tekla_run_csharp`, whole-model queries, filter tests, or view edits on large (50+ MB `.db1`) or multi-user Tekla models. |

## Installing

Copy any skill folder (e.g. `tekla-large-models/`) into your client's skills directory:

- **Claude Code:** `~/.claude/skills/` or `<project>/.claude/skills/`
- **Codex:** `~/.agents/skills/` or `<project>/.agents/skills/`
- **Antigravity:** `~/.gemini/config/skills/` or `<workspace>/.gemini/config/skills/`
- **Cursor / other `agentskills.io` clients:** `.agents/skills/`

## Contributing a Skill

1. Distill the workflow from real Tekla usage (include which Tekla version/locale it was verified on).
2. Keep `SKILL.md` lean and actionable (`name` in lowercase-hyphen form, explicit `description` saying **when** to trigger the skill).
3. Move bulky reference tables or scripts into `references/` or `scripts/` inside the skill folder.
4. Open a PR citing the production observations or GitHub issue that motivated each rule.
