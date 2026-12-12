# Known limitations

1. **Little experience with the real Claude app.** One user confirmed version 6.1. All other tests use generated data.
2. **Unofficial format.** Any Claude update can change it. Visible changes stop the tool; changes of meaning are not detected.
3. **No live refresh.** Changes are applied only while Claude Desktop is completely closed. The user closes it; the tool never does.
4. **Any process named `claude` blocks writing**, unless it is in a known standalone CLI folder. The copy inside a VS Code extension does not block.
5. **While Claude is open** the report on screen is from the last check. Opening "Choose accounts" reads the cards once; in rare cases that read can collide with a save by Claude.
6. **Managed accounts are not detected.** The user must not approve them.
7. **CLI-only chats** have no card and are not added to the sidebar. They stay available through `claude --resume`.
8. **Archive and delete are not propagated** to the other account.
9. **Sidebar groups, pins and other state** outside the cards are not synced.
10. **Excluded chats:** cloud sessions, network paths, a missing transcript, several transcripts with one ID when it is unclear which one counts, or a transcript that nothing links to the project folder. "Copy report" describes refused chats in numbers.
    If the project folder is gone, the chat is listed anyway, as in its own account.
11. **Undo** covers the last 50 syncs, newest first. It leaves chats alone that were used after the sync, and any card whose authorship is not proven.
12. **Not signed.** Windows will warn.
13. **Tested on Windows 11 x64 only.** Windows 10 is expected to work and was not tested.
14. **Languages:** English and Persian. The technical documents are in English only.
15. **Deliberate deletion** is recognised by Claude's marker file. Without it the chat is listed as missing; it is never re-added by itself.
16. **A chat with a deletion marker cannot be restored** by this tool, not even from a backup.
17. **Two cards for one conversation that already exist** in an account are reported, not cleaned up.
18. **Cards that share only an older part** of a conversation count as separate conversations.
19. **Backups** are not encrypted and do not contain sub-agent folders. Automatic ones hold cards only.
20. **A tiny gap** remains between the last check and the rename of the file.
21. **Two computers:** chats are not moved between them.
22. **Moved data folders:** Claude's data is searched in the known install locations. A folder behind a link is not read.
