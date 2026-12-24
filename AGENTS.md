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
