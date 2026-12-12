# Claude Sidebar Sync: keep your local Claude Code chats when you switch accounts

**English** | [فارسی](README.fa.md)

Do you use more than one account in the Claude desktop app for Windows? When you switch, your local **Claude Code** chats disappear from the sidebar. They are still on your computer, but the other account does not list them.

This small program lists them in **every** account on the same computer, so you can open and continue them after switching. Install it once. The rest is automatic, for any number of accounts.

<p><img src="docs/main-en.png" width="520" alt="Main window: All chats are in sync"></p>

> Unofficial. Not made, endorsed or supported by Anthropic.

## Install

1. Download **`Setup.exe`** from the [latest release](../../releases/latest).
2. Run it and press **Install**.
3. Quit Claude once, from its icon next to the clock.

No administrator rights are needed. It runs on 64-bit Windows 10 and 11 with .NET Framework 4.8, which is part of current Windows versions.

**Windows may show a warning** ("Windows protected your PC"), because the file has no paid digital signature. Before you decide to run it, you can check that your download is the published file:

```powershell
Get-FileHash .\Setup.exe
```

The result must match the line for `Setup.exe` in `SHA256SUMS.txt` on the release page. You can also [build it yourself](BUILD.md).

**Do you also have a work or school account?** Tick the box in the installer and choose the accounts yourself. The program cannot recognise such accounts.

<p><img src="docs/setup-en.png" width="440" alt="Installer window with one Install button"></p>

## Each time you switch accounts

1. **Quit** Claude from its icon next to the clock. Closing the window is not enough.
2. Wait a few seconds until you see "Synced".
3. Open Claude and sign in with the other account.

**A new account?** Sign in with it and start one short local Claude Code chat. Then quit Claude once. The program finds the account by itself.

## If the chats do not appear

Open the program from its icon next to the clock. The big line at the top says what it is waiting for.

| It says | Do this |
|---|---|
| Waiting for Claude to close | Quit Claude from its icon next to the clock |
| Only one account found | Start one local Claude Code chat in the second account |
| No local Claude Code chats found | Open the Code tab in Claude and start a local chat |
| Claude has changed | Claude was updated. Press "Accept and continue" |
| Syncing is off | Press "Start syncing" |

Still stuck? Press **Copy report** and [open an issue](../../issues). The report has no chat names and no messages. Read it before you post it: issues are public.

## Is it safe?

- It does not use the internet and does not read passwords, cookies or sign-in data.
- It never changes the text of your chats or your projects. It only writes small list entries, and only while Claude is closed.
- It makes a backup of the list before its first change, and **Undo** takes back the last sync.
- It does not change or get around usage limits.

Continuing a chat sends its history to Claude under the account you are using then. Include only accounts for which that is fine. Please check for yourself that the way you use several accounts fits Anthropic's terms.

Details: [SECURITY.md](SECURITY.md)

## What it does not do

- It does not work for cloud chats, and does not move chats between two computers.
- It cannot update the list while Claude is open.
- There is no Mac or Linux version.
- Claude's file format is not documented. An update of Claude can break this program until there is a new version.

Full list: [KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md)

## How well is it tested?

The automatic tests ([results](TEST-RESULTS.txt)) use generated data. With the real Claude app, one user has confirmed that version 5.2 works. Version 6 has the same sync engine with a new, simpler window. Windows 10 was not tested.

## Uninstall

Right-click the program's icon next to the clock and choose **Uninstall**, or use Windows Settings. Your chats and the backups stay.

## License

[MIT](LICENSE). "Claude" is a trademark of Anthropic and is used here only to say what the program works with.
