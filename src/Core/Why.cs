// Every reason the tool can give for leaving something alone. The window translates each of them (a test checks that none is missing).
// A reason may carry a detail after '|', for example a file name.
namespace SidebarSync.Core
{
    public static class Why
    {
        public const string
            Deleted = "deleted in this account", Dismissed = "marked as deliberately removed", Archived = "archived in the other account",
            Missing = "card disappeared; another account still has the chat", MissingAll = "card disappeared from every account",
            Listed = "the same conversation is already listed", ListedTwice = "this conversation is listed twice in this account",
            Titles = "different titles; both kept", Conversations = "copies point to different conversations", Folders = "copies name different project folders", MixedRemote = "another copy of this record is a cloud or remote session",
            Remote = "cloud or remote session", DeletedHere = "deleted in its own account", NoText = "no local transcript", ManyTexts = "more than one transcript has this ID",
            TextUnreadable = "transcript not readable", Unproven = "no single record of the transcript links this conversation to this project folder", NoFolder = "project folder not found",
            Unreadable = "record cannot be read", Format = "record has an unsupported structure", UnknownFile = "unknown file", UnknownFolder = "unknown folder", Link = "folder or file is a link",
            SourceChanged = "source changed after the decision", SourceDeleted = "source was deleted after the decision", TargetChanged = "target changed after the decision", TargetAppeared = "a card appeared in the target after the decision", Decision = "the facts behind the decision changed",
            PutBack = "target changed during the write; its version was put back", BadPath = "path is outside the sidebar folder",
            NotOurs = "this file was not written by this tool", JournalDamaged = "undo record is damaged", BackupDamaged = "backup copy is damaged", NotInBackup = "not in any backup", TextExists = "a transcript with this ID already exists", TextChanged = "transcript changed during the copy", Locked = "file is locked or access was refused";
    }
}
