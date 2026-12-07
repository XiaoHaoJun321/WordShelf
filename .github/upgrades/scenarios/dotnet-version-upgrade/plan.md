# .NET Version Upgrade Plan

## Upgrade Options

| Option | Selected | Why |
|--------|----------|-----|
| Target Framework | net10.0 | .NET 10 is the recommended LTS target, supported through November 2028. |
| Upgrade Strategy | All-at-Once | The solution contains one low-difficulty modern .NET project with no project dependency graph to migrate in stages. |
| Test Coverage | Skip | Generated tests are opt-in and add extra time; the project has no existing test project. |

### Selected Strategy
**All-At-Once** — All projects upgraded simultaneously in a single operation.
**Rationale**: 1 project, currently on .NET 8, with a clear dependency structure.

## Projects
- MyWords.csproj — Godot SDK-style project, currently targeting net8.0.

### 01-upgrade-mywords: Upgrade MyWords to .NET 10

Retarget the single SDK-style Godot project to .NET 10. The assessment reports three compatible packages and no package updates, while flagging three behavioral notices for `JsonDocument`. Review those notices against the actual call sites; make no unrelated changes and preserve the current Godot SDK configuration.

Build the complete solution after the framework change. The repository has no test project, so validation consists of the solution build and a documented disposition for the behavioral notices.

**Done when**: `MyWords.csproj` targets `net10.0`, the solution builds successfully with the installed .NET 10 SDK, and the behavioral API notices have been reviewed against the affected code.
