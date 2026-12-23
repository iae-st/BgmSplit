$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$xl = Join-Path $env:APPDATA 'XIVLauncher'
$hooks = Get-ChildItem "$xl\addon\Hooks" -Directory | Where-Object { $_.Name -match '^\d' } | Sort-Object { [version]$_.Name } | Select-Object -Last 1
$net = Get-ChildItem "$xl\runtime\shared\Microsoft.NETCore.App" -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1
$sdkLine = (dotnet --list-sdks | Select-Object -Last 1)
if ($sdkLine -notmatch '^(\S+) \[(.+)\]') { throw 'No .NET SDK found.' }
$csc = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null

$rsp = @('/noconfig', '/nostdlib', '/target:library', '/unsafe', '/nullable:enable', '/optimize', '/debug:portable', '/deterministic', '/nologo', "/out:`"$dist\BgmSplit.dll`"")
foreach ($f in Get-ChildItem $net.FullName -Filter *.dll) {
    try { [void][Reflection.AssemblyName]::GetAssemblyName($f.FullName); $rsp += "/r:`"$($f.FullName)`"" } catch { }
}
foreach ($n in 'Dalamud', 'Dalamud.Bindings.ImGui', 'FFXIVClientStructs', 'InteropGenerator.Runtime', 'Serilog') { $rsp += "/r:`"$($hooks.FullName)\$n.dll`"" }
foreach ($f in (Get-ChildItem "$root\src\plugin", "$root\src\shared" -Filter *.cs)) { $rsp += "`"$($f.FullName)`"" }
$rspFile = Join-Path $env:TEMP 'bgmsplit.rsp'
$rsp | Out-File $rspFile -Encoding utf8
dotnet $csc "@$rspFile"
if ($LASTEXITCODE) { throw 'The plugin did not build.' }
Copy-Item "$root\src\plugin\BgmSplit.json" $dist -Force

dotnet publish "$root\src\player\player.csproj" -c Release -o "$dist\player" --nologo -v q
if ($LASTEXITCODE) { throw 'The player did not build. If it is open, close it and try again.' }
Write-Host "Built against Dalamud $($hooks.Name): $dist\BgmSplit.dll"
