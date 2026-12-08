; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
OE0001 | Replication | Error | ReplicatedGenerator: a field type the delta codec cannot write
OE0002 | Replication | Error | ReplicatedGenerator: more than 128 fields
OE0003 | Replication | Error | ReplicatedGenerator: the struct is not partial, or is nested
