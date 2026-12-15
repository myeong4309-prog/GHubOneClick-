param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

try {
    Write-Host '[CHECK] Resolving project files with PowerShell (Unicode-safe)...'
    $source = Get-ChildItem -LiteralPath $root -Filter 'GHubOneClick.cs' -File -Recurse |
        Select-Object -First 1
    if (-not $source) { throw 'GHubOneClick.cs was not found under the project folder.' }

    $manifest = Join-Path $source.DirectoryName 'app.manifest'
    if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
        throw "Manifest file is missing: $manifest"
    }

    $marker = Get-ChildItem -LiteralPath $root -Filter '.ghub-output-folder' -File -Recurse |
        Select-Object -First 1
    if (-not $marker) { throw 'Output-folder marker was not found.' }

    $outputDirectory = $marker.Directory.FullName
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
    exit 0
}
catch {
    Write-Error $_
    exit 1
}
