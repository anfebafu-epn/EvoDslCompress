# Reproducibility

This public package supports the EvoDslCompress corrected Season 7 evidence. It contains source code, frozen benchmark artifacts, executable `.s7rd` bitstreams, corrected scoring outputs, and an independent decoder. It does not include the manuscript, manuscript PDF, or LaTeX sources.

## Requirements

- .NET 9 SDK.
- PowerShell 7 or later.
- Python 3.

PowerShell 7 or later is required for the authoritative build and package-verification scripts. Bash wrapper scripts, when present, invoke `pwsh` and are not independent native Bash implementations.

## Primary Season 7 Evidence

- Operational run: `research/season-07/runs/20260711-133929-c05a0c2507`
- Frozen benchmark: `research/season-07/benchmarks/20260711-133929-c05a0c2507`
- Private-truth manifest: `research/season-07/private_truth/20260711-133929-c05a0c2507`
- Corrected scoring: `research/season-07/corrections/20260711-230901-scoring-correction`
- Independent decoder: `research/season-07/decoder/season7_decode.py`

## Verification

```powershell
dotnet restore .\EvoDslCompress.sln
dotnet build .\EvoDslCompress.sln -c Release --no-restore
python .\scripts\verify_season7.py --root .
.\scripts\verify-publish.ps1
```

Expected Season 7 results:

- generator instances: 44
- operational rows: 4356
- exact decoded rows: 4356
- accepted rows: 352
- observable-strong rows: 256
- source-valid rows: 321
- wrong-source-family exact redescription rows: 31
- out-of-language/control accepted rows: 0
- in-language instances with acceptance: 20/24
- in-language instances with strong claim: 16/24
- LCG24 recovered instances: 0/4
- decoder success: 4356/4356
- decoder SHA-256 success: 4356/4356
- decoder target-byte match: 4356/4356

## Scope

The package supports a truth-free exact executable redescription benchmark with post-hoc source-family identification scoring. It does not claim universal compression, general causal discovery, evolutionary-search superiority, or independence of the 4356 repeated operational rows.
