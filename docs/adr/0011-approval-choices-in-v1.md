# ADR-0011: Approval choices in v1

- Specification decision: D11
- Status: **Decided** (section 2.4: "Decided in this spec")
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D11

## Context

The app starts agents that can run commands on the user's machine ([2.7](../spec/squad-workbench-spec.md#27-security-requirements)). Goal 2 is to put every tool approval in front of a human, with the literal command and the paths it touches, and never approve on the human's behalf ([2.3](../spec/squad-workbench-spec.md#23-goals-and-non-goals)). "Always allow" approval rules and any automatic approval are non-goals for v1.

## Decision

"Allow once" and "Deny" only. Pending approvals never time out into an allow.

## Status

Decided in this spec, as recorded in section 2.4. Changing it requires a `spec-change` pull request approved by the Product Owner.

## Consequences

- The user answers an approval with "Allow once" or "Deny", and a denied command produces no side effect (FR-08, [2.5](../spec/squad-workbench-spec.md#25-functional-requirements)).
- The app never approves a permission request on its own. There is no "allow all" mode, no "always allow", and no default that approves (SEC-01, [2.7](../spec/squad-workbench-spec.md#27-security-requirements)).
- A pending approval that is never answered stays pending or is denied. It is never allowed by timeout (SEC-03).
- In the approval state machine, `Expired` exists only when the optional deny-after timeout is set, and is treated as `Denied` ([2.9](../spec/squad-workbench-spec.md#29-domain-model-and-state-machines)). The timeout is a user setting (FR-27).
- Scoped "always allow" rules are left to a design exercise outside v1 (WB-106).

## References

- [2.3 Goals and non-goals](../spec/squad-workbench-spec.md#23-goals-and-non-goals)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.5 Functional requirements](../spec/squad-workbench-spec.md#25-functional-requirements)
- [2.7 Security requirements](../spec/squad-workbench-spec.md#27-security-requirements)
- [2.9 Domain model and state machines](../spec/squad-workbench-spec.md#29-domain-model-and-state-machines)
