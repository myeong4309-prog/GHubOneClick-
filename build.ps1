param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

try {
    Write-Host '[CHECK] Resolving canonical project files (Unicode-safe)...'
    # Never use recursive discovery: the repository may contain archived/legacy project copies.
    $source = Join-Path $root '내부파일\GHubOneClick.cs'
    $manifest = Join-Path $root '내부파일\app.manifest'
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "Canonical source file is missing: $source"
    }
    if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
        throw "Manifest file is missing: $manifest"
    }

    $outputDirectory = Join-Path $root '원클릭'
    if (-not (Test-Path -LiteralPath $outputDirectory -PathType Container)) {
        New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
    }

    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
        $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
        throw '.NET Framework C# compiler (csc.exe) was not found.'
    }

    $output = Join-Path $outputDirectory 'GHubOneClick.exe'
    $temporaryOutput = Join-Path $outputDirectory 'GHubOneClick.exe.new'
    if (Test-Path -LiteralPath $temporaryOutput) {
        Remove-Item -LiteralPath $temporaryOutput -Force
    }

    Write-Host "[BUILD] Source: $($source.FullName)"
    Write-Host "[BUILD] Output: $output"
    & $compiler /nologo /target:winexe /platform:anycpu /optimize+ "/out:$temporaryOutput" "/win32manifest:$manifest" /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll $source.FullName
    if ($LASTEXITCODE -ne 0) {
        if (Test-Path -LiteralPath $temporaryOutput) {
            Remove-Item -LiteralPath $temporaryOutput -Force
        }
        throw "C# compiler failed with exit code $LASTEXITCODE."
    }
    if (-not (Test-Path -LiteralPath $temporaryOutput -PathType Leaf)) {
        throw 'Compiler returned success but no temporary EXE was created.'
    }

    Move-Item -LiteralPath $temporaryOutput -Destination $output -Force
    $built = Get-Item -LiteralPath $output
    if ($built.Length -lt 10000) { throw "Built EXE is unexpectedly small: $($built.Length) bytes." }
    Write-Host "[BUILD OK] $($built.FullName) ($($built.Length) bytes)"

    $packageScript = Join-Path $root 'package.ps1'
    if (-not (Test-Path -LiteralPath $packageScript -PathType Leaf)) {
        throw "Release packaging script is missing: $packageScript"
    }
    Write-Host '[PACKAGE] Creating the user-facing single-folder ZIP...'
    & $packageScript
    if ($LASTEXITCODE -ne 0) {
        throw "Release packaging failed with exit code $LASTEXITCODE."
    }
    Write-Host "[PACKAGE OK] $(Join-Path $root 'dist\G HUB 원클릭 실행기.zip')"
    exit 0
}
catch {
    Write-Error $_
    exit 1
}
