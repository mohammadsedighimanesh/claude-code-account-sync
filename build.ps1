# Builds everything offline: no NuGet, no downloads, no restore step.
# Needs: .NET SDK 10.0.103 x64 (only its C# compiler is used) and .NET Framework 4.8 (part of Windows 10 1903+ and 11).
# Another compiler is refused unless -AllowOtherCompiler is given; its output will have other hashes.
param([string]$Out = (Join-Path $PSScriptRoot 'out'), [switch]$AllowOtherCompiler)
$PinnedSdk = '10.0.103'
$PinnedCsc = '9b1966df145ceb997d1d151ceb654194966787fc596773ab69a81947e262f9c6'
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = (Get-Command dotnet).Source
$sdks = Join-Path (Split-Path $dotnet) 'sdk'
$csc = Get-Item (Join-Path $sdks "$PinnedSdk\Roslyn\bincore\csc.dll") -ErrorAction SilentlyContinue
if (-not $csc -and $AllowOtherCompiler) { $csc = Get-ChildItem (Join-Path $sdks '*\Roslyn\bincore\csc.dll') | Sort-Object LastWriteTime | Select-Object -Last 1 }
if (-not $csc) { throw ".NET SDK $PinnedSdk not found" }
if ((Get-FileHash $csc.FullName -Algorithm SHA256).Hash -ne $PinnedCsc -and -not $AllowOtherCompiler) { throw 'the C# compiler is not the pinned one' }
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$src = Join-Path $PSScriptRoot 'src'
New-Item -ItemType Directory -Force $Out | Out-Null
$common = @('exec', $csc.FullName, '/nologo', '/noconfig', '/nostdlib+', '/langversion:7.3', '/deterministic+', '/optimize+', '/debug-', '/platform:x64', '/codepage:65001', '/utf8output', '/warnaserror+', "/pathmap:$PSScriptRoot=/src", "/win32manifest:$src\app.manifest")
$common += 'mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll' | ForEach-Object { "/reference:$fx\$_" }
function Invoke-Csc([string[]]$a) { & $dotnet @common @a; if ($LASTEXITCODE) { throw "compile failed: $($a[0])" } }
$core = @("$src\Core\*.cs", "$src\Shared.cs", "$src\Dialog.cs", "$src\Lang.cs")
Invoke-Csc (@("/out:$Out\ClaudeSidebarSync.exe", '/target:winexe', "$src\App\*.cs") + $core)
Invoke-Csc (@("/out:$Out\Setup.exe", '/target:winexe', "/resource:$Out\ClaudeSidebarSync.exe,ClaudeSidebarSync.exe", "$src\Setup\*.cs") + $core)
Invoke-Csc (@("/out:$Out\Tests.exe", '/target:exe', "$PSScriptRoot\tests\*.cs", "$src\App\MainForm.cs", "$src\App\Forms.cs", "$src\App\Words.cs", "$src\App\Doctor.cs", "$src\App\Help.cs", "$src\App\Monitor.cs") + $core)
Get-FileHash "$Out\*.exe" -Algorithm SHA256 | ForEach-Object { '{0}  {1}' -f $_.Hash.ToLower(), (Split-Path $_.Path -Leaf) }
