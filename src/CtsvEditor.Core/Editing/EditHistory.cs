namespace CtsvEditor.Core.Editing;

public sealed class HistoryChangedEventArgs(IEditCommand command, bool isUndo) : EventArgs
{
    public IEditCommand Command { get; } = command;
    public bool IsUndo { get; } = isUndo;
}

/// <summary>Undo/redo stacks for one document, plus the point at which it was last saved.</summary>
public sealed class EditHistory(CsvDocument doc)
{
    private readonly Stack<(IEditCommand Command, long Version)> _undo = new();
    private readonly Stack<(IEditCommand Command, long Version)> _redo = new();
    private long _nextVersion = 1;
    private long _savedVersion;

    /// <summary>Raised after a command is executed, undone or redone.</summary>
    public event EventHandler<HistoryChangedEventArgs>? Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoName => CanUndo ? _undo.Peek().Command.Name : null;
    public string? RedoName => CanRedo ? _redo.Peek().Command.Name : null;

    private long CurrentVersion => _undo.Count == 0 ? 0 : _undo.Peek().Version;

    /// <summary>True when the document is in the state it was in when last saved (or loaded).</summary>
    public bool IsAtSavePoint => CurrentVersion == _savedVersion;

    public void MarkSaved() => _savedVersion = CurrentVersion;

    public void Execute(IEditCommand command)
    {
        command.Apply(doc);
        _undo.Push((command, _nextVersion++));
        _redo.Clear();
        Changed?.Invoke(this, new HistoryChangedEventArgs(command, isUndo: false));
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        var entry = _undo.Pop();
        entry.Command.Revert(doc);
        _redo.Push(entry);
        Changed?.Invoke(this, new HistoryChangedEventArgs(entry.Command, isUndo: true));
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        var entry = _redo.Pop();
        entry.Command.Apply(doc);
        _undo.Push(entry);
        Changed?.Invoke(this, new HistoryChangedEventArgs(entry.Command, isUndo: false));
        return true;
    }
}
