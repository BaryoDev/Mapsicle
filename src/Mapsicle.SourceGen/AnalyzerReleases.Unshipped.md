; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
MSG001 | Mapsicle | Warning | A declared pair could not be generated and falls back to the runtime engine.
MSG002 | Mapsicle | Info | MapperGenerator
MSG003 | Mapsicle | Warning | The project compiles with a C# version older than 9, so nothing is generated and the engine maps every pair.
MSG004 | Mapsicle | Warning | The referenced Mapsicle is older than 2.7.1, so what generated mappers build inside their own object does not count toward MaxObjectsPerCall.
