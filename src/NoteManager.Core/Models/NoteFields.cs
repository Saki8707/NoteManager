namespace NoteManager.Core.Models;

/// <summary>Vrednosti jednog unosa (ono što korisnik unosi u glavnom prozoru).</summary>
public sealed class NoteFields
{
    public string User { get; set; } = "";
    public string Inc { get; set; } = "";
    public string Category { get; set; } = "";
    public string Status { get; set; } = "";
    public string Called { get; set; } = "";
    public string Problem { get; set; } = "";
    public string KayakoNote { get; set; } = "";
    public string PortalNote { get; set; } = "";
    public string Paste { get; set; } = "";

    public NoteFields Clone() => (NoteFields)MemberwiseClone();

    /// <summary>Da li je bilo koje polje popunjeno (polje za lepljenje se ne računa).</summary>
    public bool HasContent =>
        !string.IsNullOrWhiteSpace(User) || !string.IsNullOrWhiteSpace(Inc) ||
        !string.IsNullOrWhiteSpace(Category) || !string.IsNullOrWhiteSpace(Status) ||
        !string.IsNullOrWhiteSpace(Called) || !string.IsNullOrWhiteSpace(Problem) ||
        !string.IsNullOrWhiteSpace(KayakoNote) || !string.IsNullOrWhiteSpace(PortalNote);

    public bool HasAnyInput => HasContent || !string.IsNullOrWhiteSpace(Paste);

    public IReadOnlyDictionary<string, string> ToVariables() => new Dictionary<string, string>
    {
        ["user"] = User,
        ["inc"] = Inc,
        ["category"] = Category,
        ["status"] = Status,
        ["called"] = Called,
        ["problem"] = Problem,
        ["kayako_note"] = KayakoNote,
        ["portal_note"] = PortalNote,
    };

    public bool ContentEquals(NoteFields o) =>
        User == o.User && Inc == o.Inc && Category == o.Category && Status == o.Status &&
        Called == o.Called && Problem == o.Problem && KayakoNote == o.KayakoNote &&
        PortalNote == o.PortalNote && Paste == o.Paste;
}

public enum CopyKind { Crm, Kayako, Excel }

public static class CopyKindNames
{
    public static string Display(CopyKind k) => k switch
    {
        CopyKind.Crm => "CRM",
        CopyKind.Kayako => "Kayako",
        CopyKind.Excel => "Excel",
        _ => k.ToString()
    };
    public static readonly CopyKind[] All = { CopyKind.Crm, CopyKind.Kayako, CopyKind.Excel };
}

/// <summary>Stanje pre Clear-a, za Undo Clear.</summary>
public sealed class UndoSnapshot
{
    public NoteFields Fields { get; set; } = new();
    public string EntryId { get; set; } = "";
    public bool Counted { get; set; }
    public string? CustomTitle { get; set; }
    public Dictionary<string, string> CopiedHashes { get; set; } = new();
    public bool AutoNewTabDone { get; set; }
    public DateTimeOffset TakenAt { get; set; }
}

/// <summary>Kompletno stanje jednog taba (čuva se šifrovano).</summary>
public sealed class TabState
{
    public string TabId { get; set; } = Guid.NewGuid().ToString("N");
    public string EntryId { get; set; } = Guid.NewGuid().ToString("N");
    public NoteFields Fields { get; set; } = new();
    public string? CustomTitle { get; set; }
    /// <summary>Hash poslednjeg uspešno kopiranog izlaza po formatu (crm/kayako/excel).</summary>
    public Dictionary<string, string> CopiedHashes { get; set; } = new();
    /// <summary>Unos je uračunat u brojač (posle prvog glavnog Copy).</summary>
    public bool Counted { get; set; }
    /// <summary>Automatski novi tab je već otvoren za ovaj unos.</summary>
    public bool AutoNewTabDone { get; set; }
    public UndoSnapshot? Undo { get; set; }
    public DateTimeOffset LastActivity { get; set; } = DateTimeOffset.Now;

    public static TabState CreateEmpty() => new();

    public TabState Duplicate() => new()
    {
        Fields = Fields.Clone(),
        CustomTitle = CustomTitle,
    };

    public string AutoTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(CustomTitle)) return CustomTitle!.Trim();
            if (!string.IsNullOrWhiteSpace(Fields.User)) return Fields.User.Trim();
            if (!string.IsNullOrWhiteSpace(Fields.Inc)) return Fields.Inc.Trim();
            return "Novi unos";
        }
    }
}

public sealed class HistoryEntry
{
    public string EntryId { get; set; } = "";
    public NoteFields Fields { get; set; } = new();
    public Dictionary<string, string> CopiedHashes { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class ClosedTab
{
    public long Id { get; set; }
    public TabState State { get; set; } = new();
    public DateTimeOffset ClosedAt { get; set; }
}
