# Rendivo

Multi-tenant appointment booking API (.NET 10, ASP.NET Core, EF Core, SQL Server), built as a portfolio project.

- Behavior (rules, permissions, settings, error codes): @docs/specification.md
- Plan, phases, and decisions: @docs/planning/rendivo-planning-thread.md
- Running, testing, and the pre-commit checklist: [CONTRIBUTING.md](CONTRIBUTING.md). Run its § 6 checks before every commit.

## Keeping the specification current

`docs/specification.md` is the source of truth for behavior. Every change that adds, changes, or removes behavior
updates it **in the same change**, following its § 1.3:

- Add or edit the rule, feature, setting, or error code, and set its status.
- Set a rule to Implemented only when a test carries its ID: `[Trait("Rule", "BKG-004")]`.
- Never reuse or renumber IDs; mark removed rules as Removed.
- When an open question is answered, move the answer into the rule and mark the question Resolved.
- Add a change log line and update "Last updated" and "Implemented through".

If code and the specification disagree, stop and ask which one is correct before changing either.

When a decision in the planning thread is made or changed, update its Decision Log too.
