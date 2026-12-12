# Changelog

Versions before 6.0.0 were not published.

## 6.1.0 (2026-12-13)

- Fix: forked chats were refused ("could not prove that the text belongs to this project"). Their text starts with the records of the parent chat.
- Fix: when a chat has two text files, the one in Claude's folder for the project is used.
- A missing project folder no longer keeps a chat out of the other accounts.
- "Copy report" describes refused chats in numbers, without names or text.

## 6.0.0 (2026-12-12)

- The window shows one state line, what to do next, a short report and five buttons. Preview, manual sync, switches and the backup window are gone.
- English and Persian, in the program and in the installer. Windows' language is used first; one button changes it.
- The installer has one button. With a work or school account, the accounts are chosen by hand.
- Help window. "Copy report" for support, without chat names or messages.
- Fix: the choice of accounts also leaves out accounts that could not be read.
- The sync engine is unchanged.

## 5.2.0 (2026-12-12)

- Claude's data is found in every known install layout (installer, Microsoft Store package, Claude-Data).
- Field and file names already present at the consent are accepted as the baseline of that computer. They are never copied. Later ones stop the sync, open the window and need one click.
- Claude Code inside VS Code no longer counts as Claude Desktop.
- The window says what stands in the way. New Troubleshoot report without titles or full IDs.
