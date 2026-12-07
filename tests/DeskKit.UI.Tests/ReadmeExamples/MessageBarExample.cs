using DeskKit.UI;

namespace MyApp;

internal sealed class NotesPage
{
    // 視窗下方放 <ui:MessageBar x:Name="UndoBar" />
    private readonly MessageBar _undoBar = new();

    public void ArchiveNote(Note note)
    {
        Archive(note);
        _undoBar.Show("已封存", "復原", () => Restore(note));
    }

    private static void Archive(Note note)
    {
    }

    private static void Restore(Note note)
    {
    }
}

internal sealed record Note(string Title);
