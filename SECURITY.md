# Security policy

## Status

Squad Workbench is pre-alpha (milestone M0). There is no application code and no release yet, so no version is supported. This policy covers the repository as it stands and will be updated when the first release exists.

## Reporting a problem

Report security problems privately through GitHub private vulnerability reporting:

1. Open the repository's **Security** tab.
2. Choose **Report a vulnerability**.
3. Describe the problem, how to reproduce it, and what it affects.

Do not open a public issue, pull request or discussion for a security problem.

The maintainer reviews reports in the Security tab. This is a personal project with no response-time guarantee.

## What counts

Squad Workbench will start agents that can run commands on the user's machine, so the security requirements in [specification section 2.7](docs/spec/squad-workbench-spec.md#27-security-requirements) (SEC-01 to SEC-15) define its security boundary. Anything that breaks one of them is a security problem, for example a tool approval granted without the human, an agent process started through a shell, or a Squad document read from outside the opened project.
