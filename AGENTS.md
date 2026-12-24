# HunterPie contributor instructions

## Privacy when publishing diagnostics

Treat user reports, debug logs, traces, screenshots and recordings as private by
default. Permission to inspect them locally does not authorize publication.
Apply these rules when creating or editing issues, pull requests, comments,
commits, documentation and attachments.

- Share only evidence needed to reproduce, diagnose or verify the problem.
  Relevant hardware specifications, OS and game versions, build commits and
  in-game events can usually stay.
- Use the first relevant event in each recording as `T+00:00.000`. Preserve
  event order, intervals and necessary precision. Omit calendar dates, clock
  times, time zones and offsets. For correlated streams, use one shared origin.
- Remove secrets, account and player names, Steam IDs, hostnames, IP addresses,
  local paths and device or session identifiers. Use consistent report-local
  labels such as `Player A` when relationships matter.
- Prefer a sanitized excerpt. Check the final title, body, code blocks, links,
  filenames, metadata and visible or audible content of attachments before
  publishing. Keep raw artifacts local. Omit anything you cannot safely review.
- If identifying context is essential, explain why and obtain explicit approval
  for that disclosure before publishing. Never publish credentials or tokens.

## Task ownership and isolation

- Before editing, inspect the working tree, local worktrees, related issues,
  claim comments and open pull requests. Agents may share a GitHub account.
  If another agent owns the task, only take it over or independently verify it
  when explicitly requested. Flag overlapping changes to shared code early.
- When taking an issue, assign yourself and post a signed claim with the base
  branch and commit, task branch and planned scope. Recheck for concurrent
  claims before starting work and resolve any overlap before proceeding.
- Create a dedicated worktree and a fresh branch from the latest origin/main.
  For example, use codex/issue46 in ../HunterPie-46 or a descriptive branch
  such as codex/overlay-rendering for a task without an issue. Make and
  validate changes there. Preserve user changes and leave other agents'
  branches and worktrees untouched.
- After the PR is merged and the task is complete, check for uncommitted
  changes, untracked files and unpushed commits. Preserve any outstanding
  work before removing your task worktree and local task branch. Never
  force-remove a worktree containing unsaved work.

## GitHub permissions and review

- Target main for normal development through pull requests only. Never push
  directly to main. You may create, commit to and push your own dedicated
  task branch. Operations on any other branch require explicit human
  authorization, including targeting it with a PR.
- Within the assigned task, you may inspect GitHub history, claim issues,
  edit code and tests, run builds and checks, fix failures, create or update
  PRs, and post reviews and replies without separate approval.
- Keep each PR focused. Describe the behavior change, affected callers and
  compatibility risks for shared changes. Report checks passed, failed or
  skipped and explain omissions. Post formal issue or PR review findings
  on GitHub and report them to the user.
- Merge only with explicit human approval for that merge and after required
  checks and approvals pass. Self-review cannot replace independent review
  or human authorization. Creating release tags or publishing releases also
  requires explicit human authorization.

## Agent signatures

End each agent-authored GitHub issue description, PR description, comment
and review (including inline comments) with a signature on its own final
line. Use the actual agent name, optional context and a fresh random
five-character alphanumeric code, separated by hyphens, for example
codex-A7k2Q or codex-review-B9m4X. Preserve other authors' content and
signatures when editing.
