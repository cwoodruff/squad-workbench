# Backlog map

Generated during bootstrap from `docs/spec/squad-workbench-spec.md`, Part 4.

WB-N is issue #N for every bootstrap item. Items added later with a suffix do not follow that rule: WB-012b is #133 and WB-024b is #132 (Product Owner rulings S1 and S4 on the M1 design review, 2026-12-13), WB-012c is #140 and WB-022b is #146 (Product Owner decisions, 2026-12-13), and WB-015b is #119 (the M0 checklist fix, given a spec block later so the section 1.9 count stays exact). WB-017 (#17) moved from M0 to M1 by Product Owner decision on 2026-12-13.

| ID | Issue number | Title | Milestone | Owner role | Team member |
|---|---|---|---|---|---|
| WB-001 | #1 | Record the decisions in section 2.4 as architecture decision records | M0 Foundations and spikes | lead | Ripley |
| WB-002 | #2 | Product Owner: confirm or change the assumed decisions | M0 Foundations and spikes | human | Chris Woodruff |
| WB-003 | #3 | Create the solution, the four projects and the build conventions | M0 Foundations and spikes | core | Parker |
| WB-004 | #4 | Add CI that builds and tests on macOS, Windows and Ubuntu | M0 Foundations and spikes | platform | Brett |
| WB-005 | #5 | Write the developer setup guide and a prerequisite check script | M0 Foundations and spikes | platform | Brett |
| WB-006 | #6 | Add a script that creates disposable Squad test repositories | M0 Foundations and spikes | tester | Kane |
| WB-007 | #7 | Spike A: hold a Copilot permission request for a human through the SDK | M0 Foundations and spikes | core | Parker |
| WB-008 | #8 | Spike B: read the session event stream and identify the working member | M0 Foundations and spikes | core | Parker |
| WB-009 | #9 | Spike C: Avalonia tray icon, hide to tray and one notification | M0 Foundations and spikes | ui | Lambert |
| WB-010 | #10 | Spike D: minimal C# client for the Agent Client Protocol | M0 Foundations and spikes | core | Parker |
| WB-011 | #11 | Record the runtime decision | M0 Foundations and spikes | lead | Ripley |
| WB-012 | #12 | Define the runtime adapter contracts and runtime events | M0 Foundations and spikes | core | Parker |
| WB-013 | #13 | Build the fake runtime and scenario scripts for tests | M0 Foundations and spikes | tester | Kane |
| WB-014 | #14 | Capture real fixtures from Squad 2.0 projects | M0 Foundations and spikes | tester | Kane |
| WB-015 | #15 | Write the threat model and the security test checklist | M0 Foundations and spikes | security | Bishop |
| WB-015b | #119 | Fix SEC-05 and SEC-07 rows in the security checklist | M0 Foundations and spikes | security | Bishop |
| WB-016 | #16 | Add license, notice, contribution and security files | M0 Foundations and spikes | docs | Ripley |
| WB-018 | #18 | Milestone M0 exit review | M0 Foundations and spikes | human | Chris Woodruff |
| WB-019 | #19 | Implement the session domain model and state machine | M1 Walking skeleton | core | Parker |
| WB-020 | #20 | Implement the per-user settings store | M1 Walking skeleton | core | Parker |
| WB-021 | #21 | Add structured logging with redaction | M1 Walking skeleton | core | Parker |
| WB-022 | #22 | Implement the journal: session events and child process records | M1 Walking skeleton | core | Parker |
| WB-023 | #23 | Detect Squad projects, repository roots and the agent to request | M1 Walking skeleton | core | Parker |
| WB-022b | #146 | Shared safe file open: move RegularFile to a shared namespace and use it for journal and process-record reads | M1 Walking skeleton | core | Parker |
| WB-012b | #133 | Approval broker: RequestAsync returns ApprovalResolution(Decision, State) | M1 Walking skeleton | core | Parker |
| WB-012c | #140 | Allow named BCL source generators in Core's compile-set guard | M1 Walking skeleton | tester | Kane |
| WB-024 | #24 | Copilot adapter: start a session with a prompt | M1 Walking skeleton | core | Parker |
| WB-024b | #132 | Runtime binary integrity: per-RID manifest, refused build inputs and CI build tests | M1 Walking skeleton | platform | Brett |
| WB-025 | #25 | Map runtime events to transcript entries with a bounded buffer | M1 Walking skeleton | core | Parker |
| WB-026 | #26 | Stop a session and end its whole process tree | M1 Walking skeleton | core | Parker |
| WB-027 | #27 | Implement the session manager | M1 Walking skeleton | core | Parker |
| WB-028 | #28 | Build the command-line harness | M1 Walking skeleton | core | Parker |
| WB-029 | #29 | Build the Avalonia app shell and composition root | M1 Walking skeleton | ui | Lambert |
| WB-030 | #30 | Add the UI thread marshaling and update batching layer | M1 Walking skeleton | ui | Lambert |
| WB-031 | #31 | Build the Sessions screen | M1 Walking skeleton | ui | Lambert |
| WB-032 | #32 | Build the New session flow | M1 Walking skeleton | ui | Lambert |
| WB-033 | #33 | Build the session detail screen with a live transcript | M1 Walking skeleton | ui | Lambert |
| WB-017 | #17 | Product Owner: tell the squad-hub maintainer and report the health bug | M1 Walking skeleton | human | Chris Woodruff |
| WB-034 | #34 | Milestone M1 exit review | M1 Walking skeleton | human | Chris Woodruff |
| WB-035 | #35 | Implement the approval domain and broker | M2 Approvals | core | Parker |
| WB-036 | #36 | Copilot adapter: route permission requests to the approval broker | M2 Approvals | core | Parker |
| WB-037 | #37 | Extract and present the literal command, paths and URLs for an approval | M2 Approvals | core | Parker |
| WB-038 | #38 | Detect awaiting input and send follow-up input | M2 Approvals | core | Parker |
| WB-039 | #39 | Aggregate everything that needs the user | M2 Approvals | core | Parker |
| WB-040 | #40 | Build the Needs you inbox and inline approval cards | M2 Approvals | ui | Lambert |
| WB-041 | #41 | Add the tray icon with three states and a menu | M2 Approvals | ui | Lambert |
| WB-042 | #42 | Hide to tray on close and add the explicit quit flow | M2 Approvals | ui | Lambert |
| WB-043 | #43 | Add the notification service and the macOS implementation | M2 Approvals | platform | Brett |
| WB-044 | #44 | Record approval requests and decisions in the journal | M2 Approvals | core | Parker |
| WB-045 | #45 | Add the optional deny-after timeout | M2 Approvals | core | Parker |
| WB-046 | #46 | Add side-effect acceptance tests for allow and deny | M2 Approvals | tester | Kane |
| WB-047 | #47 | Security review of the approval path | M2 Approvals | security | Bishop |
| WB-048 | #48 | Milestone M2 exit review | M2 Approvals | human | Chris Woodruff |
| WB-049 | #49 | Locate and safely start the Squad CLI | M3 Squad tab and health | platform | Brett |
| WB-050 | #50 | Run and parse Squad health | M3 Squad tab and health | core | Parker |
| WB-051 | #51 | Read Squad configuration: models, profile, hosts and backend | M3 Squad tab and health | core | Parker |
| WB-052 | #52 | Parse the team roster from the capabilities block or team.md | M3 Squad tab and health | core | Parker |
| WB-053 | #53 | Provide Squad documents by name with confinement | M3 Squad tab and health | core | Parker |
| WB-054 | #54 | Make decisions and history aware of the state backend | M3 Squad tab and health | core | Parker |
| WB-055 | #55 | Handle linked and external Squad teams | M3 Squad tab and health | core | Parker |
| WB-056 | #56 | Build the Squad tab | M3 Squad tab and health | ui | Lambert |
| WB-057 | #57 | Show configured hosts and warn when Copilot is not one | M3 Squad tab and health | ui | Lambert |
| WB-058 | #58 | Show which team member is working | M3 Squad tab and health | ui | Lambert |
| WB-059 | #59 | Build the Info tab with session and git context | M3 Squad tab and health | ui | Lambert |
| WB-060 | #60 | Add the fixture test suite for Squad 2.0 parsing | M3 Squad tab and health | tester | Kane |
| WB-061 | #61 | Security review of file access and process spawning | M3 Squad tab and health | security | Bishop |
| WB-062 | #62 | Milestone M3 exit review | M3 Squad tab and health | human | Chris Woodruff |
| WB-063 | #63 | Show past sessions from the journal | M4 Daily-driver hardening on macOS | core | Parker |
| WB-064 | #64 | Recover from a crash and reap orphaned agents on startup | M4 Daily-driver hardening on macOS | core | Parker |
| WB-065 | #65 | Harden multiple concurrent sessions | M4 Daily-driver hardening on macOS | core | Parker |
| WB-066 | #66 | Choose model and mode for the next message | M4 Daily-driver hardening on macOS | ui | Lambert |
| WB-067 | #67 | Build doctor as a command and a screen | M4 Daily-driver hardening on macOS | core | Parker |
| WB-068 | #68 | Enforce a single instance per user | M4 Daily-driver hardening on macOS | platform | Brett |
| WB-069 | #69 | Add start at login, macOS first | M4 Daily-driver hardening on macOS | platform | Brett |
| WB-070 | #70 | Build the Settings screen | M4 Daily-driver hardening on macOS | ui | Lambert |
| WB-071 | #71 | Design and implement user-facing failure states | M4 Daily-driver hardening on macOS | ui | Lambert |
| WB-072 | #72 | Add headless UI tests for the core flows | M4 Daily-driver hardening on macOS | tester | Kane |
| WB-073 | #73 | Performance pass on transcripts and memory | M4 Daily-driver hardening on macOS | ui | Lambert |
| WB-074 | #74 | Keyboard navigation and accessible names | M4 Daily-driver hardening on macOS | ui | Lambert |
| WB-075 | #75 | Write the user guide | M4 Daily-driver hardening on macOS | docs | Scribe |
| WB-076 | #76 | Product Owner: one week of daily use on macOS | M4 Daily-driver hardening on macOS | human | Chris Woodruff |
| WB-077 | #77 | Milestone M4 exit review and v0.1.0 tag | M4 Daily-driver hardening on macOS | human | Chris Woodruff |
| WB-078 | #78 | Windows: start the Squad CLI safely, including npm shims | M5 Windows and Linux pass | platform | Brett |
| WB-079 | #79 | Windows: start at login | M5 Windows and Linux pass | platform | Brett |
| WB-080 | #80 | Windows: notifications | M5 Windows and Linux pass | platform | Brett |
| WB-081 | #81 | Windows: tray, window and single-instance behavior | M5 Windows and Linux pass | ui | Lambert |
| WB-082 | #82 | Linux: detect a missing tray and fall back | M5 Windows and Linux pass | ui | Lambert |
| WB-083 | #83 | Linux: start at login | M5 Windows and Linux pass | platform | Brett |
| WB-084 | #84 | Linux: notifications | M5 Windows and Linux pass | platform | Brett |
| WB-085 | #85 | Fix cross-platform path, casing, line ending and locking issues | M5 Windows and Linux pass | core | Parker |
| WB-086 | #86 | Windows: manual smoke run of a full approval cycle | M5 Windows and Linux pass | tester | Kane |
| WB-087 | #87 | Linux: manual smoke run of a full approval cycle | M5 Windows and Linux pass | tester | Kane |
| WB-088 | #88 | Publish the support matrix | M5 Windows and Linux pass | docs | Scribe |
| WB-089 | #89 | Milestone M5 exit review and v0.2.0 tag | M5 Windows and Linux pass | human | Chris Woodruff |
| WB-090 | #90 | Add per-target publish profiles and version stamping | M6 Packaging and distribution | platform | Brett |
| WB-091 | #91 | macOS: app bundle and disk image | M6 Packaging and distribution | platform | Brett |
| WB-092 | #92 | macOS: sign and notarize | M6 Packaging and distribution | platform | Brett |
| WB-093 | #93 | Windows: installer | M6 Packaging and distribution | platform | Brett |
| WB-094 | #94 | Windows: code signing | M6 Packaging and distribution | platform | Brett |
| WB-095 | #95 | Linux: package | M6 Packaging and distribution | platform | Brett |
| WB-096 | #96 | Add the release workflow | M6 Packaging and distribution | platform | Brett |
| WB-097 | #97 | Decide the update strategy | M6 Packaging and distribution | lead | Ripley |
| WB-098 | #98 | Clean-machine install tests | M6 Packaging and distribution | tester | Kane |
| WB-099 | #99 | Finish release documentation | M6 Packaging and distribution | docs | Scribe |
| WB-100 | #100 | Milestone M6 exit review and v0.3.0 tag | M6 Packaging and distribution | human | Chris Woodruff |
| WB-101 | #101 | Design spike: approvals from a phone | M7 Optional | lead | Ripley |
| WB-102 | #102 | Spike: a second runtime adapter for Claude Code | M7 Optional | core | Parker |
| WB-103 | #103 | MCP server that exposes sessions read-only | M7 Optional | core | Parker |
| WB-104 | #104 | Spec Kit artifacts panel | M7 Optional | ui | Lambert |
| WB-105 | #105 | OpenTelemetry export | M7 Optional | core | Parker |
| WB-106 | #106 | Design: scoped approval rules | M7 Optional | security | Bishop |
| WB-107 | #107 | Link pull requests to sessions | M7 Optional | core | Parker |
| WB-108 | #108 | Safe Markdown rendering for transcripts | M7 Optional | ui | Lambert |
