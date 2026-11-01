# Installable Plum agent skills

These skills teach coding agents to use Plum in their own applications. Each
skill folder is independently installable and includes its required references.
They do not depend on Plum source/test paths, sibling skills, or a specific agent's
tools. The optional `agents/openai.yaml` files provide Codex UI labels; the core
instructions use standard SKILL.md frontmatter.

| Skill | Consumer task |
| --- | --- |
| `plum-host-integration` | Connect a NativeAOT host, own sessions and handle failures. |
| `plum-contract-authoring` | Define protocols, DTOs, result unions and serializer mappings. |
| `plum-plugin-loading` | Implement managed loaders and resolve/share plugin dependencies. |
| `plum-production-validation` | Stage and qualify the consuming application's deployment. |

## Install from this repository

Once the commit containing `skills/` is pushed to the advertised `revolbeat/plum`
repository, run this in the consuming project:

```shell
npx skills add revolbeat/plum
```

Choose skills and agents interactively, or select them explicitly:

```shell
npx skills add revolbeat/plum --skill plum-host-integration plum-contract-authoring -a codex claude-code --copy
```

Use `--skill '*'` for all four skills and `-g` for a user-wide installation. The
CLI supports repository/ref URLs for a pinned revision; install the skill revision
that matches the application's Plum artifacts. See the
[official installation reference](https://github.com/vercel-labs/skills/blob/main/docs/commands.md)
for supported agents, refs and options. The CLI requires a compatible Node.js
installation (currently Node.js 22.20 or later).

The files in this checkout are not automatically available remotely. Preparing
this directory does not push a commit, publish library packages, or register a
marketplace entry.

## Install from a downloaded copy or bundle

Before remote publication, or for offline distribution, copy/download the skills
and run from a directory containing the extracted `plum` folder:

```shell
npx skills add ./plum --skill '*' -a codex claude-code --copy
```

The source folder needs only this `skills/` tree, not Plum's source/tests. To avoid
the CLI, copy an entire chosen `skills/plum-...` folder into the receiving agent's
configured skills directory. Copy its SKILL.md, references and optional metadata
together; no absolute paths or cross-skill references need rewriting. Refresh
skills according to the receiving agent's normal discovery behavior.

## What the skills do and do not install

The skills contain instructions and source examples. The application separately
supplies Plum runtime libraries, serializer, matching analyzer, SDK and managed
runtime. This baseline describes the typed net11.0 preview API and
Universe.MemoryPack 1.31.0; Windows x64 is the previously exercised native target.
SourceGenerator tooling was not publicly packaged at that baseline, so the skills
do not invent a NuGet package or assume all design goals are release-qualified.

Example requests after installation:

- "Use plum-host-integration to add a managed plugin connection to this host."
- "Use plum-contract-authoring to define a typed plugin API and serialization context."
- "Use plum-plugin-loading to share my protocol assembly with plugin load contexts."
- "Use plum-production-validation to qualify this application's staged deployment."
