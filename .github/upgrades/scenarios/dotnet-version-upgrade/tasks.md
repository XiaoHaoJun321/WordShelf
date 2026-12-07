# Upgrade Tasks

## 01-upgrade-mywords: Upgrade MyWords to .NET 10

- Status: pending
- Scope: `MyWords.csproj` and any compatibility fixes required for the .NET 10 build.
- Steps:
  1. Retarget the project from `net8.0` to `net10.0`.
  2. Restore and build the full solution.
  3. Fix only issues introduced by the target framework change.
  4. Record the disposition of the assessed `JsonDocument` behavioral notices.
- Done when: the project targets `net10.0`, the solution builds successfully, and the behavioral API review is documented.
