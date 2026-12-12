# Security

## Permissions

- Runs as the signed-in user (`asInvoker`). No elevation, service, driver or scheduled task.
- No network code. The assemblies reference only `mscorlib`, `System`, `System.Core`, `System.Drawing` and `System.Windows.Forms`, and contain no `System.Net` reference. No telemetry and no update check.
- Native calls: `OpenProcess` with `PROCESS_QUERY_LIMITED_INFORMATION`, `QueryFullProcessImageName`, `CloseHandle`, and `GetFileInformationByHandle` (file ID of its own cards). No memory access, injection or process termination.
- Programs started: its own uninstaller, its own app after setup. COM: `WScript.Shell`, only for the Start Menu shortcut.
- It does not read credentials, cookies, tokens, Claude's configuration, Claude's program files or project files.

## Exact access

| Location | Access |
|---|---|
| `%LOCALAPPDATA%\Claude-Data\claude_*\claude-code-sessions\<acc>\<org>\local_*.json` and the same folder under `Claude*` in Roaming, Local and the Microsoft Store package `Packages\*Claude*\LocalCache` | Approved accounts: read; create or replace in live mode. Deleted only on Undo, if this tool created the card and it is unchanged. Other accounts: read only while the user opens "Choose accounts" |
| same folder, `.css3-*` | Own temporary files |
| same folder, other names | Names only |
| `~/.claude/projects/*/<id>.jsonl` (or `CLAUDE_CONFIG_DIR`) | Names; read from the start until the project folder is confirmed, the whole file if needed. An existing file is never opened for writing; a missing one is created only when the user restores it |
| `%LOCALAPPDATA%\ClaudeSidebarSync\` | Settings, ledger, journal (last 50), log, backups |
| Clipboard | Written only when the user presses "Copy report" |
| Project folder named in a card | Checked for existence only, for the support report |
| `%LOCALAPPDATA%\Programs\ClaudeSidebarSync\` | Two program files |
| `%TEMP%\css3-uninstall-*\` | Uninstaller copy; old ones are removed by the next install |
| Start Menu shortcut | Created and removed |
| `HKCU\...\Run\ClaudeSidebarSync`, `HKCU\...\Uninstall\ClaudeSidebarSync` | Startup and uninstall entries |
| `HKLM\...\NET Framework Setup\NDP\v4\Full` | Read by the installer |

While Claude Desktop is open, the background opens none of the card or transcript files.

## Stored data

Settings contain the labels typed for accounts. The ledger contains chat titles and conversation IDs. The journal contains exact copies of replaced cards, including that account's own settings. All of it stays in the user's profile, unencrypted, like Claude's own cards. The log has no titles and no paths. Automatic backups contain all cards of the approved accounts. Versions 5.x could also back up transcripts. `--remove-state` deletes everything except the backups.

## Threat model

| Threat | Protection | Not covered |
|---|---|---|
| Damaged or malformed cards | Strict parser, size and depth limits, type checks; skipped | |
| Unsupported Claude update | Unknown layout, kind or field stops writes | Changes of meaning without a visible change |
| Permissions leaking to another account | Field allow-list with type checks | |
| Concurrent change by Claude | Desktop must be closed; hash before and after each replace | A change in the gap of the put-back step |
| Edited journal | Checksum, account binding, file ID, content checks | Another program running as the same user can edit the journal, the settings and Claude's own files directly. That is the same trust boundary |
| Links redirecting writes | Links are refused at every level | |
| Managed account approved by mistake | Explicit statement in the installer or the window. In automatic mode later accounts are included too; they can be unticked | **Cannot be detected technically** |
| Tampered download | SHA-256 and reproducible build | The files are **not digitally signed** |
| DLL planted next to `Setup.exe` | | Not prevented. Run it from a folder that holds nothing else |

Continuing a chat sends its history to Claude under the account in use at that time. Approve only accounts for which that is acceptable. The tool does not change usage limits. Whether using several accounts fits Anthropic's terms is the user's responsibility.

## Reporting a problem

Use "Report a vulnerability" on the Security tab if it is available, otherwise open an issue without sensitive details.
