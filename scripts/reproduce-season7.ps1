$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

dotnet restore .\EvoDslCompress.sln
dotnet build .\EvoDslCompress.sln -c Release --no-restore
dotnet run -c Release --project .\EvoDslCompress\EvoDslCompress.csproj -- --season7-correct-score --full --run 20260711-133929-c05a0c2507
