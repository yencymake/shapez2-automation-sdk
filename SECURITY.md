# Security Policy

## Supported Versions

| Version | Supported |
| --- | --- |
| `0.1.x` | Yes (active preview) |

## Security & Safety Boundaries

`shapez2-automation-sdk` runs locally on the user's machine and interacts with the local Shapez 2 installation and persistent data directory:

- **Fixed Test Save Write Gate**: Mutating bridge commands are denied unless the configured isolated test save (`Shapez2AutomationBridge/test-save.txt`) is loaded and the caller explicitly passes `allowWrite=true` / `--allow-write`.
- **No OS Input Injection**: The bridge exposes no active OS keyboard or mouse injection commands.
- **No Game Binary Redistribution**: This repository never distributes Shapez 2 game files or assemblies.
- **Out of Scope**: Requests to bypass the fixed-test-save safety gate, circumvent game protections, or mutate real player saves without explicit local configuration are not supported.

## Reporting a Vulnerability

Please **do not** open a public GitHub issue for security vulnerabilities, path traversal bugs, arbitrary command/file execution issues, or unsafe write-gate bypasses.

Instead, report vulnerabilities privately through **GitHub Security Advisories** ("Report a vulnerability" under the repository's **Security** tab) and include:

- A clear description of the issue and affected component (`Shapez2AutomationBridge`, `Shapez2AutomationModGate`, `Shapez2Automation.Sdk`, `Shapez2Automation.Session`, CLI, Runner, or MCP server)
- Minimal reproduction steps or proof-of-concept inputs
- Potential impact and suggested remediation, if known

You can expect an initial acknowledgment within 7 days.
