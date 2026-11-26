# Builds SuperSpec Rallycross VR into .\build: SuperSpecVR.dll (the BepInEx plugin) and SuperSpec-VR-Setup.exe (the
# installer, with BepInEx and the mod embedded). With -Deploy it also copies the plugin into the game folder's
# BepInEx\plugins\SuperSpecVR (for testing). -GameDir must point at a copy of the game with BepInEx 6 (IL2CPP) installed
# that has been started once (that generates BepInEx\interop, which the plugin compiles against).
# Run fetch-deps.ps1 first.
param([Parameter(Mandatory = $true)][string]$GameDir, [switch]$Deploy)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$build = "$root\build"
New-Item -ItemType Directory -Force $build | Out-Null
if (-not (Test-Path "$GameDir\BepInEx\interop\Assembly-CSharp.dll")) { throw "No BepInEx interop assemblies in $GameDir. Install BepInEx 6 IL2CPP there and start the game once." }

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "C:\Program Files\dotnet\dotnet.exe" }
& $dotnet build "$root\src\SuperSpecVR.csproj" -c Release -nologo -v q "-p:GameDir=$GameDir"
if ($LASTEXITCODE -ne 0) { throw "Plugin build failed." }
Copy-Item "$root\src\bin\Release\net6.0\SuperSpecVR.dll" $build -Force

$version = [regex]::Match((Get-Content "$root\src\Plugin.cs" -Raw), 'const string Version = "([^"]+)"').Groups[1].Value
# The installer uses the C# compiler that comes with Windows (.NET Framework 4).
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

# Installer: BepInEx 6 (embedded as its zip) + everything for <game>\BepInEx\plugins\SuperSpecVR as "payload/<path>".
$payload = "$build\payload"
Remove-Item $payload -Recurse -Force -ErrorAction SilentlyContinue
$pd = "$payload\BepInEx\plugins\SuperSpecVR"
New-Item -ItemType Directory -Force "$pd\input" | Out-Null
Copy-Item "$build\SuperSpecVR.dll", "$root\deps\openvr\openvr_api.dll" $pd
Copy-Item "$root\input\*.json" "$pd\input"
Copy-Item "$root\LICENSE" "$pd\LICENSE.txt"
$resArgs = @("/resource:$root\deps\BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793.zip,bepinex.zip")
$resArgs += Get-ChildItem $payload -Recurse -File | ForEach-Object { "/resource:$($_.FullName),payload/" + $_.FullName.Substring($payload.Length + 1).Replace('\', '/') }
"static partial class SsvrSetup { internal const string ModVersion = `"$version`"; }" | Set-Content "$build\SetupVersion.cs" -Encoding ASCII
@"
using System.Reflection;
[assembly: AssemblyTitle("SuperSpec Rallycross VR $version Setup")]
[assembly: AssemblyProduct("SuperSpec Rallycross VR")]
[assembly: AssemblyDescription("Installs the SuperSpec Rallycross VR mod")]
[assembly: AssemblyFileVersion("$version.0")]
"@ | Set-Content "$build\SetupAssemblyInfo.cs" -Encoding ASCII
& $csc /nologo /target:winexe /optimize+ /main:SsvrSetup /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    "/out:$build\SuperSpec-VR-Setup.exe" "$root\installer\Setup.cs" "$root\installer\SteamVRTag.cs" "$build\SetupVersion.cs" "$build\SetupAssemblyInfo.cs" $resArgs
if ($LASTEXITCODE -ne 0) { throw "Installer build failed." }
Write-Host "Built $build\SuperSpec-VR-Setup.exe ($([math]::Round((Get-Item "$build\SuperSpec-VR-Setup.exe").Length / 1MB, 1)) MB)"

if ($Deploy) {
    $dd = "$GameDir\BepInEx\plugins\SuperSpecVR"
    New-Item -ItemType Directory -Force "$dd\input" | Out-Null
    Copy-Item "$build\SuperSpecVR.dll", "$root\deps\openvr\openvr_api.dll" $dd -Force
    Copy-Item "$root\input\*.json" "$dd\input" -Force
    Write-Host "Deployed to $dd"
}
Write-Host "Built into $build"
