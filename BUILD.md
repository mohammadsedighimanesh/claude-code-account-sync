# Reproducible build

## Toolchain

| Item | Pinned value |
|---|---|
| .NET SDK | 10.0.103, Windows x64 |
| C# compiler | Roslyn 5.0.0-2.26075.103 (c2435c3e), `sdk\10.0.103\Roslyn\bincore\csc.dll` |
| SHA-256 of `csc.dll` | `9b1966df145ceb997d1d151ceb654194966787fc596773ab69a81947e262f9c6` |
| Runtime that ran the compiler | Microsoft.NETCore.App 10.0.3 |
| Reference assemblies | .NET Framework 4.8 from `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319` (file versions 4.8.10001 to 4.8.10011) |
| Build system | Windows 11 Pro x64, Windows PowerShell 5.1 |

`build.ps1` stops if the SDK or the hash of `csc.dll` differs. `-AllowOtherCompiler` skips that check and gives other hashes. The reference assemblies come from Windows and are not pinned; their version is not expected to change the output, but this was not tested on another PC.

## Dependencies

| Dependency | Source | In the archive |
|---|---|---|
| `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | Part of Windows (.NET Framework 4.8) | No, Windows supplies them |
| NuGet packages, other libraries, fonts, images | None | |

Nothing is downloaded. The icon is drawn in code.

## Compiler options

`/noconfig /nostdlib+ /langversion:7.3 /deterministic+ /optimize+ /debug- /platform:x64 /codepage:65001 /warnaserror+ /pathmap:<folder>=/src /win32manifest:src\app.manifest`

## Steps

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

1. `ClaudeSidebarSync.exe` from `src\App`, `src\Core`, `src\Shared.cs`, `src\Dialog.cs`, `src\Lang.cs`.
2. `Setup.exe` from `src\Setup`, `src\Core`, `src\Shared.cs`, `src\Dialog.cs`, `src\Lang.cs`, with the file of step 1 embedded as a resource. There is no separate installer tool.
3. `Tests.exe` from `tests` and the same sources. It is not shipped.

## Expected SHA-256

```
098a49f867d92fc4710cb92bfe7db2dc2a8b2ef223b93ebee0474bb22383ff97  ClaudeSidebarSync.exe
e0ce6377af12f882d92641fcc17a6a1b10fbdca739aa0320e555ceb7d6eb9214  Setup.exe
4c12ab4747eab5f7a559e7d6965996219a6c811dde49e8f41c6fff41248fdc5f  Tests.exe
```

To trace the released `Setup.exe` to this source, build it and compare the second line with `SHA256SUMS.txt`. A copy of this repository was built in another folder: all three files were identical. That was done on the same PC, not on a second one.

## Digital signature

**None.** `Setup.exe`, the app and the uninstaller are not Authenticode signed, because no code-signing certificate is available.

## Tests

They use only the folder that you name (a short path) and a redirected registry key, take about 8 minutes and briefly open windows. They never touch real Claude data. The last two arguments, installers of old versions, are optional and only needed for the upgrade tests.

```powershell
.\out\Tests.exe C:\Temp\csync-tests .\out
```

To try the program without touching real data, add `--sandbox <folder>` to `Setup.exe` or `ClaudeSidebarSync.exe`.
