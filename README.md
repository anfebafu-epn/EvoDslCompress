# EvoDslCompress

EvoDslCompress is a research prototype for executable algorithmic redescription of synthetic byte sequences under explicit entropy, residual, and reproducibility controls.

This repository contains the implementation and frozen research artifacts for a truth-free exact executable redescription benchmark with post-hoc source-family identification scoring. It does not claim universal compression, general causal discovery, or evolutionary-search superiority.

The manuscript itself is not included in this public package. The public repository is intended to hold source code, frozen benchmark artifacts, executable bitstreams, corrected scoring outputs, the independent decoder, and reproducibility scripts.

## Primary Evidence

- Operational run: `research/season-07/runs/20260711-133929-c05a0c2507`
- Corrected scoring package: `research/season-07/corrections/20260711-230901-scoring-correction`
- Frozen public benchmark: `research/season-07/benchmarks/20260711-133929-c05a0c2507`
- Private-truth manifest for post-hoc scoring: `research/season-07/private_truth/20260711-133929-c05a0c2507`
- Independent decoder: `research/season-07/decoder/season7_decode.py`

## Requirements

- .NET 9 SDK
- PowerShell 7 or later
- Python 3

PowerShell 7 or later is required for the authoritative build and package-verification scripts. Bash wrapper scripts, when present, invoke `pwsh` and are not independent native Bash implementations.

## Repository Structure

- `EvoDslCompress/`: C# implementation for Seasons 2 through 7.
- `scripts/`: reproduction and verification utilities.
- `research/season-01/` through `research/season-06/`: historical development runs.
- `research/season-07/`: frozen benchmark, bitstreams, corrected scoring, decoder, and protocol documents.
- `RELEASE_MANIFEST.json`: package metadata and expected scientific counts.
- `SHA256SUMS`: deterministic checksums for the public package.

## Build

```powershell
dotnet restore .\EvoDslCompress.sln
dotnet build .\EvoDslCompress.sln -c Release --no-restore
```

## Validate Season 7

```powershell
python .\scripts\verify_season7.py --root .
```

Expected results:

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
- bitstream decode success: 4356/4356
- bitstream SHA-256 success: 4356/4356
- exact target byte match: 4356/4356

## Verify the Public Package

```powershell
.\scripts\verify-publish.ps1
```

This verifies package hygiene, `SHA256SUMS`, the clean .NET build, corrected Season 7 scientific counts, and all archived `.s7rd` bitstreams.

## Reproduce Corrected Season 7 Scoring

```powershell
.\scripts\reproduce-season7.ps1
```

The script rebuilds the project and re-runs the corrected scoring workflow for the frozen Season 7 operational run. It does not create Season 8 and does not regenerate the benchmark.

## Evaluator and Scorer Separation

The Season 7 evaluator is truth-free: public inputs contain byte sequences and split definitions, while operational claims are assigned without access to private source labels. The post-hoc scorer then compares accepted descriptors against the private-truth manifest to evaluate source-family identification separately from exact executable redescription.

This distinction is central to interpreting wrong-source-family exact redescriptions. Such rows decode the target exactly and satisfy operational criteria, but their historical source-family label does not match the generator that produced the benchmark sequence.

## AI Assistance

AI assistance is disclosed in `AI_ASSISTANCE.md`. ChatGPT and Codex were assistive tools only; the human authors retain responsibility for the research design, validation, interpretation, and conclusions.

## Contact

- Andres Bastidas-Fuertes: `andres.bastidas@smartwork.com.ec`
- Maria Perez: `maria.perez@epn.edu.ec`

## License

This project is released under the MIT License.
