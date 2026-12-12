# Squad Team

> squad-workbench

## Coordinator

| Name | Role | Notes |
|------|------|-------|
| Squad | Coordinator | Routes work, enforces handoffs and reviewer gates. |

## Members

| Name | Role | Charter | Status |
|------|------|---------|--------|
| Ripley | Lead / Architect | `.squad/agents/ripley/charter.md` | ✅ Active |
| Parker | Core Engineer | `.squad/agents/parker/charter.md` | ✅ Active |
| Lambert | UI Engineer | `.squad/agents/lambert/charter.md` | ✅ Active |
| Brett | Platform Engineer | `.squad/agents/brett/charter.md` | ✅ Active |
| Kane | Test Engineer | `.squad/agents/kane/charter.md` | ✅ Active |
| Bishop | Security Reviewer | `.squad/agents/bishop/charter.md` | ✅ Active |
| Chris Woodruff | Product Owner | — | 👤 Human |


## Built-in Support Agents

| Name | Role | Charter | Status |
|------|------|---------|--------|
| Scribe | Decision Merger | `.squad/agents/scribe/charter.md` | 📋 Silent |
| Ralph | Work Monitor | `.squad/agents/ralph/charter.md` | 🔄 Monitor |
| Rai | RAI Reviewer | `.squad/agents/rai/charter.md` | 🛡️ RAI |
| Fact Checker | Devil's Advocate & Verification Agent | `.squad/agents/fact-checker/charter.md` | 🔍 Verifier |

## Coding Agent

<!-- copilot-auto-assign: false -->

| Name | Role | Charter | Status |
|------|------|---------|--------|
| @copilot | Coding Agent | — | 🤖 Coding Agent |

### Capabilities

**🟢 Good fit — auto-route when enabled:**
- Bug fixes with clear reproduction steps
- Test coverage (adding missing tests, fixing flaky tests)
- Lint/format fixes and code style cleanup
- Dependency updates and version bumps
- Small isolated features with clear specs
- Boilerplate/scaffolding generation
- Documentation fixes and README updates

**🟡 Needs review — route to @copilot but flag for squad member PR review:**
- Medium features with clear specs and acceptance criteria
- Refactoring with existing test coverage
- API endpoint additions following established patterns
- Migration scripts with well-defined schemas

**🔴 Not suitable — route to squad member instead:**
- Architecture decisions and system design
- Multi-system integration requiring coordination
- Ambiguous requirements needing clarification
- Security-critical changes (auth, encryption, access control)
- Performance-critical paths requiring benchmarking
- Changes requiring cross-team discussion

## Project Context

- **Project:** squad-workbench
- **Created:** 2026-12-12
- **Product:** Squad-Workbench, a cross-platform desktop app that starts and supervises GitHub Copilot CLI sessions for Squad projects, shows live transcripts, and lets a human approve or deny each tool call.
- **Stack:** Avalonia 12, .NET 10, C#. Windows, macOS and Linux.
- **Specification:** `docs/spec/squad-workbench-spec.md` (changes only via `spec-change` PRs).
- **Universe:** Alien (1979).

## Sign-off Gates

Chris Woodruff (Product Owner, human) must explicitly sign off on:

- **Every milestone exit.** A milestone is not closed until he approves it.
- **Anything that publishes, tags or releases** (version tags, GitHub releases, packages, installers, signing/notarization, deploys).

A request to do gated work is not the sign-off. The coordinator stops at the gate, names this rule and asks for explicit approval; in a non-interactive run it stops and reports what is waiting.
