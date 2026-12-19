# DIST-001: builds the hand-over zip (MCP server, CLI and skill as binaries, no source) for Windows x64.
# From the repo root:  powershell -ExecutionPolicy Bypass -File tools\pack-handover.ps1
# Result: dist\archify-net-win-x64.zip and the same content unpacked in dist\archify-net-win-x64. ASCII only (PowerShell 5.1).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'dist\archify-net-win-x64'
$zip = "$out.zip"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
if (Test-Path $zip) { Remove-Item -Force $zip }
$app = Join-Path $out 'app'

# Both programs go into one folder: the server references the CLI, so they share every library and the runtime.
foreach ($project in 'Archify.Net.Cli', 'Archify.Net.Mcp') {
    dotnet publish "$root\src\$project" -c Release -r win-x64 --self-contained -p:DebugType=none -p:DebugSymbols=false -o $app -nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "publish of $project failed" }
}
# An apphost finds its dll by the name built into it, so it can be renamed to the command names the docs use.
Move-Item "$app\Archify.Net.Cli.exe" "$app\archify.exe"
Move-Item "$app\Archify.Net.Mcp.exe" "$app\archify-mcp.exe"

# Playwright's helpers for branded browsers and WebKit; install-browser needs none, and a work PC may refuse a zip with scripts.
Get-ChildItem -Recurse -Force $app -Filter *.ps1 | Remove-Item

New-Item -ItemType Directory -Force "$out\skill" | Out-Null
Copy-Item -Recurse "$root\skill\archify" "$out\skill\archify"
Copy-Item "$root\tools\handover\README.txt" $out
foreach ($file in 'LICENSE', 'NOTICE', 'LICENSE-MIT', 'THIRD_PARTY_NOTICES.md') { Copy-Item "$root\$file" $out }

$source = Get-ChildItem -Recurse -Force $out -Include *.cs, *.csproj, *.pdb, *.sln, *.ps1
if ($source) { throw "source, symbols or scripts in the package: $($source.Name -join ', ')" }

# Windows' own tar: PowerShell 5.1's ZipFile writes backslashes in the entry names.
& "$env:SystemRoot\System32\tar.exe" -a -c -f $zip -C $out (Get-ChildItem -Force $out).Name
if ($LASTEXITCODE -ne 0) { throw 'zip failed' }
"{0}  {1:N0} MB, {2} files" -f $zip, ((Get-Item $zip).Length / 1MB), (Get-ChildItem -Recurse -Force -File $out).Count
