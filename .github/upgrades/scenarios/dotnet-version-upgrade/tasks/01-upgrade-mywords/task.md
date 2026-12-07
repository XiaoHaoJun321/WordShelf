# Upgrade MyWords to .NET 10

## Objective
Retarget the Godot .NET project from .NET 8 to .NET 10 LTS while preserving its existing SDK and package configuration.

## Scope and assessment
- Project: `MyWords.csproj` (SDK-style, Godot.NET.Sdk 4.7.2).
- The assessment found three compatible Godot packages and no package updates.
- The assessment reported three `Api.0003` notices for `JsonDocument`.

## Behavioral API review

**Underlying change**: Starting with .NET 9, deserializing JSON `null` into `JsonDocument` returns a non-null document whose `RootElement.ValueKind` is `Null`, rather than returning a null reference.

**Documentation**: https://github.com/dotnet/docs/blob/main/docs/core/compatibility/serialization/9.0/jsondocument-props.md

**Affected scope and local evidence**: The notices point to `JsonDocument.Parse` call sites in `scripts/AiDictionary.cs` and `scripts/DictionaryStore.cs`. The project uses those APIs to parse response and import text. No code deserializes a value into `JsonDocument` or declares a `JsonDocument` model property.

**Disposition**: Not applicable. The documented behavior change is specifically for deserialization of JSON `null` into `JsonDocument`; the affected code only calls `JsonDocument.Parse`, and the repository has no deserialized `JsonDocument` properties. No code change or additional test is warranted for this notice.

## Validation
- `dotnet build .\MyWords.sln --no-restore` — succeeded, 0 warnings and 0 errors.
- `dotnet build .\MyWords.sln --no-incremental` — restored successfully and built, 0 warnings and 0 errors.
- The generated runtime configuration targets `net10.0` and `Microsoft.NETCore.App` 10.0.0.
- No test project was found in the repository.
