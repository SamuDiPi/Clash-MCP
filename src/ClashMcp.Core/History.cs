namespace ClashMcp.Core;

/// <summary>One change made to the model through the register: who, when, what, on which elements, and how to undo it.</summary>
public sealed class ChangeRecord
{
    public int Number { get; set; }
    /// <summary>move, bypass, replace, parameter or undo.</summary>
    public string Kind { get; set; } = "";
    /// <summary>What was done, in Italian, in one line.</summary>
    public string Summary { get; set; } = "";
    public string By { get; set; } = "";
    public DateTime At { get; set; }
    /// <summary>Existing elements that were changed.</summary>
    public List<long> Changed { get; set; } = new();
    /// <summary>Elements that the change made.</summary>
    public List<long> Created { get; set; } = new();
    /// <summary>Elements that the change deleted.</summary>
    public List<long> Deleted { get; set; } = new();
    /// <summary>What is needed to put the model back; null when this change cannot be undone by the register.</summary>
    public UndoData? Undo { get; set; }
    public bool Undone { get; set; }
    public string? UndoneBy { get; set; }
    public DateTime? UndoneAt { get; set; }
    /// <summary>For an undo: the number of the change it took back.</summary>
    public int? UndoOf { get; set; }
}

/// <summary>
/// How to put the model back as it was before one change. Filled by the model source when it makes the
/// change; points and vectors are in the units of the modelling program and only it reads them.
/// </summary>
public sealed class UndoData
{
    /// <summary>move, bypass, replace or parameter.</summary>
    public string Kind { get; set; } = "";

    // ---- move: the same elements moved back
    public List<long>? Moved { get; set; }
    public double DxMm { get; set; }
    public double DyMm { get; set; }
    public double DzMm { get; set; }

    // ---- bypass: the new pieces go, the first piece gets its whole length again and is joined where the last one was
    public long Piece { get; set; }
    /// <summary>The piece at the far end of the jump: joined to what came after the original piece.</summary>
    public long Tail { get; set; }
    /// <summary>The new pieces and fittings, and the tail: all deleted.</summary>
    public List<long>? Remove { get; set; }
    public double[]? Stays { get; set; }
    public double[]? End { get; set; }
    /// <summary>Elements carried on the raised part, and how far they went.</summary>
    public List<long>? Carried { get; set; }
    public double[]? Aside { get; set; }

    // ---- replace: each element gets its old type and size back
    public List<ReplaceUndoItem>? Replaced { get; set; }

    // ---- parameter: each element gets its old value back
    public string? Parameter { get; set; }
    public List<ParameterUndoItem>? Values { get; set; }

    /// <summary>The elements that must still be in the model for the undo to work.</summary>
    public IEnumerable<long> Needed() => Kind switch
    {
        "move" => Moved ?? new(),
        "bypass" => new[] { Piece }.Concat(Remove ?? new()),
        "replace" => (Replaced ?? new()).Select(r => r.Id),
        "parameter" => (Values ?? new()).Select(v => v.Id),
        _ => Array.Empty<long>(),
    };
}

public sealed class ReplaceUndoItem
{
    /// <summary>The element now: for a family of another category, the new element.</summary>
    public long Id { get; set; }
    /// <summary>The type it had before.</summary>
    public long TypeId { get; set; }
    /// <summary>The size parameters it had before, by built-in parameter, in internal units.</summary>
    public List<SizeValue> Sizes { get; set; } = new();
}

public sealed class SizeValue
{
    public int Parameter { get; set; }
    public double Value { get; set; }
}

public sealed class ParameterUndoItem
{
    public long Id { get; set; }
    /// <summary>String, Integer, Double or ElementId.</summary>
    public string Storage { get; set; } = "";
    public string? Text { get; set; }
    public double? Number { get; set; }
    /// <summary>False when the parameter had no value: a text goes back empty, a number cannot go back.</summary>
    public bool HadValue { get; set; } = true;
}

/// <summary>What the model source says before undoing: problems that stop it, and things to look at.</summary>
public sealed class UndoCheck
{
    /// <summary>Elements no longer in the model: the undo cannot be done.</summary>
    public List<long> Missing { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    /// <summary>Elements the undo touches, to borrow in a workshared model.</summary>
    public List<long> Touched { get; set; } = new();
}

public sealed class UndoResult
{
    public List<long> Restored { get; set; } = new();
    public List<long> Removed { get; set; } = new();
    /// <summary>"old id → new id" for elements placed again.</summary>
    public List<string> NewIds { get; set; } = new();
    /// <summary>"id: reason".</summary>
    public List<string> Failed { get; set; } = new();
    /// <summary>Elements to join again by hand.</summary>
    public List<long> Reconnect { get; set; } = new();
}

/// <summary>What undoing the last change would do, and what it did.</summary>
public sealed class UndoOutcome
{
    public ChangeRecord? Change { get; set; }
    /// <summary>Why it cannot be undone, when it cannot.</summary>
    public string? Refused { get; set; }
    public UndoCheck? Check { get; set; }
    public EditStatus? Edit { get; set; }
    public bool Applied { get; set; }
    public string? UserDecision { get; set; }
    public UndoResult? Done { get; set; }
    public int? Record { get; set; }
}

/// <summary>The words of the history, in Italian.</summary>
public static class HistoryText
{
    public static string KindName(string kind) => kind switch
    {
        "move" => "Spostamento",
        "bypass" => "Scavallo",
        "replace" => "Sostituzione",
        "parameter" => "Parametro",
        "undo" => "Annullamento",
        "views" => "Viste",
        _ => kind,
    };

    public static string Ids(IEnumerable<long> ids)
    {
        List<long> list = ids.ToList();
        return list.Count <= 6 ? string.Join(", ", list) : string.Join(", ", list.Take(6)) + $" e altri {list.Count - 6}";
    }
}
