# Security policy

## Supported versions

| Version | Supported |
| ------- | --------- |
| 0.x (current) | ✓ |

Only the latest release receives fixes. Pre-release builds (untagged commits,
`0.0.0-alpha.*`) are best-effort.

## Reporting a vulnerability

Please do not open a public issue. Report it privately through
[GitHub private vulnerability reporting](https://docs.github.com/en/code-security/security-advisories/guidance-on-reporting-and-writing-information-about-vulnerabilities/privately-reporting-a-security-bug)
on this repository (Security tab → "Report a vulnerability"). Expect a first reply within a week.

## What counts

Razorpier parses and rewrites source files, so treat its input as untrusted:

- a `.razor`/`.cshtml` file that makes format/check crash, hang, or consume unbounded
  CPU or memory (a crafted file should cost a `RZP0001`/`RZP0003` skip at worst);
- **the core invariant**: any way `format` (or the MSBuild package) writes a file whose
  rendered output differs from the input despite passing Razorpier's own verification —
  the verifier's job is exactly this, so a bypass is a vulnerability, not a style bug;
- path handling that lets a configured ignore or a symlink escape the target directory,
  or file replacement that loses content on failure.

Style disagreements (a file left unformatted, an unexpected but rendering-identical layout)
are ordinary bugs — file a normal issue.
