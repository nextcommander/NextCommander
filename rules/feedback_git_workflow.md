---
name: Git Workflow and Commit Rules
description: Before every commit, branch off development, commit, and merge back into development only. The Conventional Commits standard is mandatory. A release runs the tests on development, merges development into main and tags it with the version.
type: feedback
---
Every commit is done in the following order:

1. `git checkout development && git pull` — update development
2. `git checkout -b <type>/<scope>-<short-description>` — create a new branch
3. Stage the changes and commit
4. `git checkout development && git merge --no-ff <branch>` — merge into development (**only** development: a work branch never goes into main)
5. Push the branch (`-u`) and development; the branch stays on origin

## Release (since 28 November 2026)

`main` holds released versions only. When a version is released:

1. On an up-to-date `development`, run the tests (a build without warnings, the Core and App test suites).
2. `git checkout main && git merge --no-ff development -m "Merge branch 'development'"` and push `main`.
3. Tag that merge commit with its version, `v<YY.MM.NNN>` (`dotnet msbuild -t:NcVersion -getProperty:Version` on the
   commit), annotated `NextCommander <version>`, and push the tag (`build/release.ps1` makes the same tag, or finds it).
4. Back to `development`: `git checkout development && git merge --ff-only main`, push `development`. The build number
   counts only the commit's own history (since 7 December 2026, so every machine gives a commit the same number); the
   release's merge commit has to be in `development`'s history, else `development` would count fewer and come back to
   a number already released.

**Why:** Branch-based work is mandatory to keep the history readable and make bug tracking easier.

**How to apply:** Applies before every commit. This holds for everything, including one-line fixes.

---

## Conventional Commits Format

```
<type>(<scope>): <short description>

[optional body: why the change was made]

[optional footer: closed issue numbers]
```

### Type Labels

| Label | Usage |
|--------|---------|
| `feature` | New feature |
| `fix` | Bug fix |
| `docs` | Documentation change |
| `style` | Visual changes that don't affect how the code runs |
| `refactor` | Neither a bug fix nor a new feature — code restructuring |
| `test` | Adding or fixing tests |
| `chore` | Build, dependency, or tooling changes |

### Golden Rules

- **Imperative mood:** "Fix the bug" ✅ — "Fixed the bug" ❌
- **Subject line ≤ 50 characters**
- **Explain the "why" in the body**, not the "what"
- **Atomic commits:** One logical change per commit
- **Subject starts with a capital letter and doesn't end with a period**

### Good Examples

```
feat(inventory): Add stock reservation endpoint

fix(shipping): Fix Aras Kargo tracking URL

chore(infra): Read etcd from environment variables
```