param(
    [string]$Path = ""
)

$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Path)) {
    $Path = $Root
}
$Publish = (Resolve-Path -LiteralPath $Path).Path
$TempParent = Join-Path ([System.IO.Path]::GetTempPath()) ("EvoDslCompress-publish-check-" + [Guid]::NewGuid().ToString("N"))

function Get-RelativePathCompat([string]$Base, [string]$Path) {
    $baseResolved = (Resolve-Path -LiteralPath $Base).Path.TrimEnd('\') + '\'
    $pathResolved = (Resolve-Path -LiteralPath $Path).Path
    $baseUri = New-Object System.Uri($baseResolved)
    $pathUri = New-Object System.Uri($pathResolved)
    return [System.Uri]::UnescapeDataString($baseUri.MakeRelativeUri($pathUri).ToString()).Replace('/', '\')
}

function Fail([string]$Message) {
    throw $Message
}

if (-not (Test-Path $Publish)) { Fail "publish path does not exist: $Publish" }

try {
    $forbiddenPathPatterns = @(
        '(^|[\\/])\.git([\\/]|$)',
        '(^|[\\/])paper([\\/]|$)',
        '(^|[\\/])submission([\\/]|$)',
        '(^|[\\/])publish([\\/]|$)',
        '(^|[\\/])publish\.tmp([\\/]|$)',
        '(^|[\\/])submission\.tmp([\\/]|$)',
        '(^|[\\/])bin([\\/]|$)',
        '(^|[\\/])obj([\\/]|$)',
        '(^|[\\/])\.vs([\\/]|$)',
        '(^|[\\/])\.idea([\\/]|$)',
        '(^|[\\/])\.vscode([\\/]|$)',
        '(^|[\\/])TestResults([\\/]|$)',
        '(^|[\\/])coverage([\\/]|$)',
        '(^|[\\/])__pycache__([\\/]|$)',
        '(^|[\\/])research[\\/]article([\\/]|$)',
        '(^|[\\/])research[\\/]inner-review-',
        '(^|[\\/])AGENTS\.md$',
        '(^|[\\/])scripts[\\/]finalize-public-git\.ps1$'
    )

    Get-ChildItem -LiteralPath $Publish -Recurse -Force | ForEach-Object {
        $rel = Get-RelativePathCompat $Publish $_.FullName
        foreach ($pattern in $forbiddenPathPatterns) {
            if ($rel -match $pattern) { Fail "Forbidden path in publish package: $rel" }
        }
        if (-not $_.PSIsContainer) {
            if ($_.Extension -in @(".zip",".pyc",".tmp",".user",".suo")) { Fail "Forbidden file extension in publish package: $rel" }
            if ($_.Name -in @("main.pdf","main.tex","content.zip")) { Fail "Forbidden manuscript or archive file in publish package: $rel" }
            if ($_.Name -match '^main_(minor|corrected)\.') { Fail "Forbidden article draft artifact in publish package: $rel" }
        }
    }

    $corrections = Get-ChildItem -LiteralPath (Join-Path $Publish "research\season-07\corrections") -Directory
    if ($corrections.Count -ne 1 -or $corrections[0].Name -ne "20260711-230901-scoring-correction") {
        Fail "publish package must contain only the final Season 7 correction folder."
    }

    $activeDocs = @(
        "README.md",
        "REPRODUCIBILITY.md",
        "AI_ASSISTANCE.md",
        "CITATION.cff",
        "RELEASE_MANIFEST.json",
        "RELEASE_VALIDATION.md",
        "research/season-07/HISTORICAL_PATHS_NOTE.md",
        "scripts/verify-publish.ps1",
        "scripts/verify_season7.py",
        "scripts/reproduce-season7.ps1"
    )
    $forbiddenText = @(
        ("TO" + "DO"),
        ("PLACE" + "HOLDER"),
        ("PEND" + "ING"),
        ("planned to be made " + "publicly available"),
        ("should be updated " + "before submission")
    )
    foreach ($relative in $activeDocs) {
        $file = Join-Path $Publish $relative
        if (-not (Test-Path $file)) { Fail "Missing active documentation file: $relative" }
        $text = Get-Content -LiteralPath $file -Raw
        foreach ($needle in $forbiddenText) {
            if ($text.Contains($needle)) { Fail "Forbidden text '$needle' found in $relative" }
        }
        if ($text -match 'C:\\Users\\') { Fail "Local user path found in active documentation: $relative" }
    }

    $manifestPath = Join-Path $Publish "RELEASE_MANIFEST.json"
    $manifestBytes = [System.IO.File]::ReadAllBytes($manifestPath)
    if ($manifestBytes.Length -ge 3 -and $manifestBytes[0] -eq 0xEF -and $manifestBytes[1] -eq 0xBB -and $manifestBytes[2] -eq 0xBF) {
        Fail "RELEASE_MANIFEST.json contains UTF-8 BOM."
    }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    if ($manifest.article_included -ne $false) { Fail "RELEASE_MANIFEST.json must declare article_included=false." }
    if ($manifest.repository_url -ne "https://github.com/anfebafu-epn/EvoDslCompress") { Fail "Repository URL mismatch." }
    if ($manifest.archival_doi -ne $null) { Fail "Archival DOI must be null." }

    $checksum = Join-Path $Publish "SHA256SUMS"
    if (-not (Test-Path $checksum)) { Fail "Missing SHA256SUMS." }
    foreach ($line in Get-Content -LiteralPath $checksum) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $parts = $line -split "\s+", 2
        if ($parts.Count -ne 2) { Fail "Improperly formatted checksum line: $line" }
        $expected = $parts[0].ToLowerInvariant()
        $relative = $parts[1].Trim()
        if ($relative -eq "SHA256SUMS") { Fail "SHA256SUMS must not include itself." }
        if ($relative -match '(^|/)paper(/|$)|(^|/)\.git(/|$)') { Fail "Forbidden checksum path: $relative" }
        $target = Join-Path $Publish $relative
        if (-not (Test-Path $target)) { Fail "Checksum target missing: $relative" }
        $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $target).Hash.ToLowerInvariant()
        if ($actual -ne $expected) { Fail "Checksum mismatch: $relative" }
    }

    $env:PYTHONDONTWRITEBYTECODE = "1"
    python (Join-Path $Publish "scripts\verify_season7.py") --root $Publish | Out-Host
    Get-ChildItem -LiteralPath $Publish -Recurse -Directory -Force -Filter "__pycache__" -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force

    New-Item -ItemType Directory -Force -Path $TempParent | Out-Null
    $TempCopy = Join-Path $TempParent "EvoDslCompress-publish"
    Copy-Item -LiteralPath $Publish -Destination $TempCopy -Recurse

    Push-Location $TempCopy
    try {
        dotnet restore .\EvoDslCompress.sln
        dotnet build .\EvoDslCompress.sln -c Release --no-restore
        python .\scripts\verify_season7.py --root .
        Get-ChildItem -LiteralPath . -Recurse -Directory -Force -Filter "__pycache__" -ErrorAction SilentlyContinue |
            Remove-Item -Recurse -Force
    } finally {
        Pop-Location
    }
} finally {
    if (Test-Path $TempParent) {
        Remove-Item -LiteralPath $TempParent -Recurse -Force
    }
}

Write-Host "publish verification passed"
