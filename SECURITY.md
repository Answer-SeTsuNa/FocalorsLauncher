# Security Policy

## Supported Versions

The desktop launcher uses local version information. Confirm your installed version before reporting a problem.

| Version | Supported          |
| ------- | ------------------ |
| latest  | :white_check_mark: |
| older   | :x:                |

## Reporting a Vulnerability

**Do NOT open a public GitHub issue for security problems.**

Contact the maintainer privately. If private vulnerability reporting is enabled, use
[Security](https://github.com/Answer-SeTsuNa/FocalorsLauncher/security) → Report a vulnerability.
Keep credentials, account identifiers and personal paths out of reports.

### What to Include

- The FocalorsLauncher version you are running
- Your Windows version and build number (e.g. Windows 11 23H2, Build 22631)
- Detailed steps to reproduce the issue, or a proof of concept
- The potential impact (e.g. credential disclosure, arbitrary code
  execution, privilege escalation)

### What to Expect

- Reports are reviewed on a **best-effort** basis. Whether a report is
  accepted, declined, or deferred — and whether a fix is released — is
  decided case by case, based on the severity and scope of the impact.
  No guarantee of action or remediation is made.
- There is no guaranteed response time.
- Coordinated disclosure is appreciated: please refrain from making a
  report public until it has been reviewed.
- Credit in the release notes is possible but not guaranteed, and only if
  you wish to be credited.

## Scope

In scope:

- The FocalorsLauncher desktop application in this repository
- The local release and plugin integrity checks
- Local storage and handling of account credentials and other sensitive data

Out of scope:

- Vulnerabilities in the game client itself — report them to the game vendor
- Vulnerabilities in third-party dependencies — report them upstream, but
  feel free to notify us as well
- Private plugin internals. For issues in the launcher integration, use the private reporting channel above.

## Verifying Releases

Check release information in the [launcher repository](https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases).
The launcher verifies its bundled plugin locally. This does not establish a Windows code signature on the installer.
