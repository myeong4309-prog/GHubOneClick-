param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $root '원클릭\GHubOneClick.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw "빌드된 실행 파일이 없습니다: $exe"
}

$dist = Join-Path $root 'dist'
$folderName = 'G HUB 원클릭 실행기'
$packageRoot = Join-Path $dist $folderName
$zipPath = Join-Path $dist ($folderName + '.zip')
$zipTemp = Join-Path $root ($folderName + '.zip')

if (Test-Path -LiteralPath $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
if (Test-Path -LiteralPath $zipTemp) { Remove-Item -LiteralPath $zipTemp -Force }
New-Item -ItemType Directory -Path $packageRoot -Force | Out-Null

$internal = Join-Path $packageRoot '내부파일'
$dev = Join-Path $internal '_개발자료'
$sourceDir = Join-Path $dev '소스코드'
$handoffDir = Join-Path $dev '인수인계'
$reviewDir = Join-Path $dev '검토기록'
$testDir = Join-Path $dev '테스트'
New-Item -ItemType Directory -Path $sourceDir,$handoffDir,$reviewDir,$testDir,(Join-Path $internal '로그') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $internal '로그\로그 안내.txt') -Value '실행 로그는 이 폴더에 날짜별로 저장됩니다. 로그는 진단을 위해 보존됩니다.' -Encoding UTF8

Copy-Item -LiteralPath $exe -Destination (Join-Path $packageRoot ($folderName + '.exe'))
Copy-Item -LiteralPath (Join-Path $root '내부파일\README_사용방법.txt') -Destination (Join-Path $internal '사용방법.txt')
Copy-Item -LiteralPath (Join-Path $root '내부파일\GHubOneClick.cs') -Destination $sourceDir
Copy-Item -LiteralPath (Join-Path $root '내부파일\app.manifest') -Destination $sourceDir
Copy-Item -LiteralPath (Join-Path $root '내부파일\HANDOFF_KO.md') -Destination $handoffDir
Copy-Item -LiteralPath (Join-Path $root '내부파일\CHANGELOG_KO.md') -Destination $reviewDir
Copy-Item -LiteralPath (Join-Path $root '내부파일\10회_검토_수정기록.txt') -Destination $reviewDir
Copy-Item -LiteralPath (Join-Path $root 'tests\test_source_contract.py') -Destination $testDir
Copy-Item -LiteralPath (Join-Path $root '내부파일\GitHub_연동_운영안내.md') -Destination $dev

$buildInfo = @(
    'G HUB 원클릭 실행기 빌드 정보',
    ('빌드 시각(UTC): ' + [DateTime]::UtcNow.ToString('yyyy-MM-dd HH:mm:ss')),
    ('실행 파일 크기: ' + (Get-Item -LiteralPath $exe).Length + ' bytes'),
    '실행 파일은 Windows .NET Framework C# 컴파일러로 빌드되었습니다.',
    '자동화 테스트 및 Windows 빌드 결과는 해당 GitHub Actions 실행 기록을 기준으로 확인하세요.',
    '실제 G HUB 장치 연결 및 Lua 매크로 동작은 대상 PC에서 별도 확인이 필요합니다.'
) -join [Environment]::NewLine
Set-Content -LiteralPath (Join-Path $dev '빌드정보.txt') -Value $buildInfo -Encoding UTF8

$readme = Join-Path $internal '사용방법.txt'
if (-not (Test-Path -LiteralPath $readme -PathType Leaf)) { throw '사용 설명서가 패키지에 없습니다.' }
if (-not (Test-Path -LiteralPath (Join-Path $packageRoot ($folderName + '.exe')) -PathType Leaf)) {
    throw '최상위 실행 파일이 패키지에 없습니다.'
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
# Archive the clean dist parent so the ZIP contains exactly one top-level folder.
# Write the temporary archive outside dist to avoid including the archive in itself.
[System.IO.Compression.ZipFile]::CreateFromDirectory($dist, $zipTemp)
Move-Item -LiteralPath $zipTemp -Destination $zipPath -Force

$archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $entries = @($archive.Entries | ForEach-Object { $_.FullName.Replace([char]92, [char]47) })
    $expectedPrefix = $folderName + '/'
    if ($entries.Count -eq 0) { throw '배포 ZIP이 비어 있습니다.' }
    foreach ($entry in $entries) {
        if (-not $entry.StartsWith($expectedPrefix, [StringComparison]::Ordinal)) {
            throw "최상위 폴더 밖의 항목이 ZIP에 포함되었습니다: $entry"
        }
    }
    if ($entries -notcontains ($expectedPrefix + $folderName + '.exe')) {
        throw 'ZIP 최상위 폴더에 원터치 실행 파일이 없습니다.'
    }
    if (-not ($entries | Where-Object { $_ -like ($expectedPrefix + '내부파일/사용방법.txt') })) {
        throw 'ZIP 내부파일 폴더에 사용 설명서가 없습니다.'
    }
}
finally {
    $archive.Dispose()
}

Write-Host "[PACKAGE OK] $zipPath"
Write-Host '[PACKAGE LAYOUT] 단일 최상위 폴더 / 실행 파일 + 내부파일'
