param(
    [Parameter(Mandatory = $true)]
    [string]$Version
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot

try {
    $numericVersion = ($Version -split '-')[0]
    if ($numericVersion -notmatch '^\d+\.\d+\.\d+$') {
        $numericVersion = ([xml](Get-Content (Join-Path $repoRoot "Directory.Build.props"))).Project.PropertyGroup.Version
    }

    $publishRoot = Join-Path $repoRoot "publish"
    $distRoot = Join-Path $repoRoot "dist"

    if (Test-Path $publishRoot) { Remove-Item $publishRoot -Recurse -Force }
    if (Test-Path $distRoot) { Remove-Item $distRoot -Recurse -Force }

    New-Item -ItemType Directory -Path $publishRoot | Out-Null
    New-Item -ItemType Directory -Path $distRoot | Out-Null

    $rids = @("win-x64", "win-arm64")

    foreach ($rid in $rids) {
        Write-Host "==> Publishing ClearMyWindows $Version ($rid)..."
        $outDir = Join-Path $publishRoot $rid

        dotnet publish src/ClearMyWindows.App/ClearMyWindows.App.csproj `
            --configuration Release `
            --runtime $rid `
            --self-contained true `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true `
            -p:DebugType=embedded `
            -p:Version=$numericVersion `
            -p:InformationalVersion=$Version `
            --output $outDir

        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish failed for $rid with exit code $LASTEXITCODE"
        }

        $exePath = Join-Path $outDir "ClearMyWindows.exe"
        if (-not (Test-Path $exePath)) {
            throw "Expected single-file executable not found at $exePath"
        }

        $stageDir = Join-Path $publishRoot "stage-$rid"
        New-Item -ItemType Directory -Path $stageDir | Out-Null
        Copy-Item $exePath -Destination (Join-Path $stageDir "ClearMyWindows.exe")
        Copy-Item (Join-Path $repoRoot "LICENSE") -Destination (Join-Path $stageDir "LICENSE.txt")
        Copy-Item (Join-Path $repoRoot "README.md") -Destination (Join-Path $stageDir "README.md")

        $zipName = "ClearMyWindows-$Version-$rid.zip"
        $zipPath = Join-Path $distRoot $zipName
        Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $zipPath -Force
        Write-Host "    Packaged $zipName ($((Get-Item $zipPath).Length) bytes)"
    }

    $sumsLines = @()
    Get-ChildItem -Path $distRoot -Filter "*.zip" | Sort-Object Name | ForEach-Object {
        $hash = (Get-FileHash -Path $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $sumsLines += "$hash  $($_.Name)"
    }

    $sumsPath = Join-Path $distRoot "SHA256SUMS.txt"
    [System.IO.File]::WriteAllLines($sumsPath, $sumsLines, [System.Text.UTF8Encoding]::new($false))
    Write-Host "==> Wrote SHA256SUMS.txt:"
    Get-Content $sumsPath | ForEach-Object { Write-Host "    $_" }
}
finally {
    Pop-Location
}
