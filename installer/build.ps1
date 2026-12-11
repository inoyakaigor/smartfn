# Publishes the app and compiles the installer. Output lands in dist\.
#
#   pwsh installer\build.ps1
#
# The app is published framework-dependent: the installer downloads the .NET 10
# Runtime and the Windows App Runtime 2.0 only on machines that lack them.

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repo 'bin\Release\net10.0-windows10.0.19041.0\win-x64\publish'

# A running tray app holds its own files open and breaks the publish with MSB3027.
Get-Process -Name 'SmartFnKeys' -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "Stopping running SmartFnKeys (pid $($_.Id))"
    $_.Kill()
    $_.WaitForExit(5000) | Out-Null
}

# Stale files from an earlier publish would be packed into the installer.
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

Write-Host 'Publishing...'
# PublishDir задаём явно. Иначе путь берётся из Properties\PublishProfiles\win-x64.pubxml,
# а он игнорируется гитом (*.pubxml) и до CI не доезжает: там publish уходит в
# bin\x64\Release\... мимо пути, который ждёт SmartFnKeys.iss. Слеш в конце прямой —
# обратный съел бы закрывающую кавычку при передаче аргумента.
dotnet publish (Join-Path $repo 'SmartFnKeys.csproj') `
    -c Release -r win-x64 --self-contained false -p:Platform=x64 `
    "-p:PublishDir=$publishDir/" `
    --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    throw 'ISCC.exe not found. Install Inno Setup 6: winget install -e --id JRSoftware.InnoSetup'
}

Write-Host 'Compiling installer...'
& $iscc (Join-Path $PSScriptRoot 'SmartFnKeys.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }

Get-ChildItem (Join-Path $repo 'dist') -Filter '*.exe' |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1 Name, @{ n = 'Size'; e = { '{0:N1} MB' -f ($_.Length / 1MB) } }, FullName
