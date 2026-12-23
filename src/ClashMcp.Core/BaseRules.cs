namespace ClashMcp.Core;

/// <summary>A ready-made rule for integrated design, where electrical, mechanical, fire and building models meet.</summary>
public sealed class BaseRule
{
    public string Code { get; init; } = "";
    public string Group { get; init; } = "";
    public string Name { get; init; } = "";
    public string Reason { get; init; } = "";
    public Severity Severity { get; init; }
    public List<Condition> Conditions { get; init; } = new();

    /// <summary>The name the rule has in the register: the code in front tells it was taken from here.</summary>
    public string RuleName => $"[{Code}] {Name}";

    public Rule ToRule() => new()
    {
        Name = RuleName, Reason = Reason, Severity = Severity,
        Conditions = Conditions.Select(c => new Condition { Side = c.Side, Field = c.Field, Op = c.Op, Value = c.Value }).ToList(),
    };
}

/// <summary>A test worth having between two disciplines.</summary>
public sealed class BaseTest
{
    public string Name { get; init; } = "";
    public string What { get; init; } = "";
    /// <summary>hard or clearance. A clearance test needs a depth, which is asked to the user.</summary>
    public string Kind { get; init; } = "hard";
    public List<string>? ClearanceFaces { get; init; }
    public List<string> CategoriesA { get; init; } = new();
    public List<string> CategoriesB { get; init; } = new();
}

/// <summary>A base rule and what it is in the register now.</summary>
public sealed class BaseRuleStatus
{
    public string Code { get; set; } = "";
    public string Group { get; set; } = "";
    public string Name { get; set; } = "";
    public string Reason { get; set; } = "";
    public Severity Severity { get; set; }
    public List<Condition> Conditions { get; set; } = new();
    /// <summary>Null when the rule is not in the register; otherwise Proposed, Approved or Rejected, with its id.</summary>
    public string? State { get; set; }
    public string? RuleId { get; set; }
    /// <summary>Open clashes it matches now.</summary>
    public int Matches { get; set; }
}

public sealed class BaseRulesOutcome
{
    public List<string> Asked { get; set; } = new();
    public List<string> AlreadyApproved { get; set; } = new();
    public string? UserDecision { get; set; }
    public bool Applied { get; set; }
    /// <summary>Open clashes that changed severity.</summary>
    public int Reclassified { get; set; }
}

/// <summary>
/// The base rules. Categories are written with the names that do not change with the language of
/// the program. None carries a measure: they only say which contacts are there by construction,
/// which crossings need a hole, and who usually gives way between two installations.
/// The most severe rule that matches a clash wins, so the "by construction" ones can never hide
/// a crossing of a structure.
/// </summary>
public static class BaseRules
{
    const string Ducts = "OST_DuctCurves;OST_DuctFitting;OST_DuctAccessory";
    const string Pipes = "OST_PipeCurves;OST_PipeFitting;OST_PipeAccessory";
    const string Trays = "OST_CableTray;OST_CableTrayFitting";
    const string Conduits = "OST_Conduit;OST_ConduitFitting";
    const string Flexes = "OST_FlexDuctCurves;OST_FlexPipeCurves";
    const string Lines = Ducts + ";" + Pipes + ";" + Trays + ";" + Conduits + ";" + Flexes;
    const string Devices = "OST_ElectricalFixtures;OST_LightingDevices;OST_DataDevices;OST_CommunicationDevices;OST_SecurityDevices;OST_FireAlarmDevices;OST_TelephoneDevices;OST_NurseCallDevices";
    const string Structure = "OST_StructuralFraming;OST_StructuralColumns;OST_StructuralFoundation";
    const string Equipment = "OST_ElectricalEquipment;OST_MechanicalEquipment";

    static Condition A(string codes) => new() { Side = "a", Field = "categoryCode", Op = "in", Value = codes };
    static Condition B(string codes) => new() { Side = "b", Field = "categoryCode", Op = "in", Value = codes };
    static Condition Any(string codes) => new() { Side = "any", Field = "categoryCode", Op = "in", Value = codes };

    public static readonly IReadOnlyList<BaseRule> All = new List<BaseRule>
    {
        // ---- contacts that are there by construction
        new() { Code = "B01", Group = "Contatti per costruzione", Severity = Severity.Negligible,
            Name = "Elementi collegati o ospitati",
            Reason = "I due elementi sono collegati tra loro o uno è fissato sull'altro: si toccano per costruzione, non è un'interferenza.",
            Conditions = { new Condition { Field = "relation", Op = "exists" } } },
        new() { Code = "B02", Group = "Contatti per costruzione", Severity = Severity.Negligible,
            Name = "Apparecchi nel controsoffitto",
            Reason = "Lampade, diffusori, testine sprinkler, rivelatori e dispositivi sono incassati o fissati nel controsoffitto: lo attraversano per costruzione.",
            Conditions = { A("OST_LightingFixtures;OST_DuctTerminal;OST_Sprinklers;" + Devices), B("OST_Ceilings") } },
        new() { Code = "B03", Group = "Contatti per costruzione", Severity = Severity.Negligible,
            Name = "Dispositivi a parete",
            Reason = "Prese, comandi, pulsanti, rivelatori e lampade a parete sono incassati o fissati alla parete: la toccano per costruzione.",
            Conditions = { A("OST_LightingFixtures;" + Devices), B("OST_Walls") } },
        new() { Code = "B04", Group = "Contatti per costruzione", Severity = Severity.Negligible,
            Name = "Sanitari su parete o pavimento",
            Reason = "I sanitari sono appoggiati o fissati a pareti e pavimenti: li toccano per costruzione.",
            Conditions = { A("OST_PlumbingFixtures"), B("OST_Walls;OST_Floors") } },
        new() { Code = "B05", Group = "Contatti per costruzione", Severity = Severity.Negligible,
            Name = "Tubi protettivi sottotraccia",
            Reason = "Il tubo protettivo è posato sottotraccia (parametro Posa): sta dentro pareti e massetti per costruzione.",
            Conditions = { A(Conduits), new Condition { Side = "a", Field = "param:Posa", Op = "contains", Value = "tracc" }, B("OST_Walls;OST_Floors") } },
        new() { Code = "B06", Group = "Contatti per costruzione", Severity = Severity.Negligible,
            Name = "Tubi protettivi incassati",
            Reason = "Il tubo protettivo è posato incassato (parametro Posa): sta dentro pareti e solai per costruzione.",
            Conditions = { A(Conduits), new Condition { Side = "a", Field = "param:Posa", Op = "contains", Value = "incass" }, B("OST_Walls;OST_Floors") } },
        new() { Code = "B07", Group = "Contatti per costruzione", Severity = Severity.Negligible,
            Name = "Elementi nel terreno",
            Reason = "Un tubo interrato, un pozzetto o una fondazione stanno dentro il terreno per costruzione: il terreno li avvolge, non è un'interferenza.",
            Conditions = { Any("OST_Toposolid;OST_Topography;OST_BuildingPad") } },

        // ---- soft contacts
        new() { Code = "B10", Group = "Contatti da verificare", Severity = Severity.Minor,
            Name = "Coibentazioni",
            Reason = "Il contatto riguarda l'isolante di un tubo o di un canale, non il tubo: spesso basta uno spostamento minimo, ma lo spessore dell'isolante va garantito.",
            Conditions = { Any("OST_PipeInsulations;OST_DuctInsulations;OST_DuctLinings") } },
        new() { Code = "B11", Group = "Contatti da verificare", Severity = Severity.Minor,
            Name = "Flessibili",
            Reason = "Canali e tubi flessibili si adattano in cantiere: il contatto va verificato ma di rado richiede di ridisegnare.",
            Conditions = { Any(Flexes) } },
        new() { Code = "B12", Group = "Contatti da verificare", Severity = Severity.Minor,
            Name = "Impianti elettrici tra loro",
            Reason = "Passerelle e tubi protettivi che si toccano tra loro: è la stessa disciplina, si coordina al suo interno, di solito con uno scavallo.",
            Conditions = { A(Trays + ";" + Conduits), B(Trays + ";" + Conduits) } },

        // ---- crossings of the building
        new() { Code = "B20", Group = "Attraversamenti", Severity = Severity.Critical,
            Name = "Impianti contro strutture",
            Reason = "Un impianto attraversa una trave, un pilastro o una fondazione: serve un foro previsto dallo strutturista, oppure l'impianto va spostato.",
            Conditions = { A(Lines), B(Structure) } },
        new() { Code = "B21", Group = "Attraversamenti", Severity = Severity.Major,
            Name = "Impianti contro solai",
            Reason = "Un canale, una tubazione o una passerella attraversa un solaio: serve un foro o un cavedio, e la chiusura se il solaio separa due compartimenti.",
            Conditions = { A(Ducts + ";" + Pipes + ";" + Trays), B("OST_Floors") } },
        new() { Code = "B22", Group = "Attraversamenti", Severity = Severity.Major,
            Name = "Impianti contro pareti",
            Reason = "Un canale, una tubazione o una passerella attraversa una parete: serve un foro o un'asola. Se la parete è portante o tagliafuoco va trattata come critica.",
            Conditions = { A(Ducts + ";" + Pipes + ";" + Trays), B("OST_Walls") } },
        new() { Code = "B23", Group = "Attraversamenti", Severity = Severity.Critical,
            Name = "Impianti contro elementi con resistenza al fuoco",
            Reason = "Un impianto attraversa una parete, un solaio o una copertura che ha una resistenza al fuoco: l'attraversamento va sigillato con un sistema certificato per quella resistenza, e va deciso con chi progetta l'antincendio.",
            Conditions = { A(Lines), B("OST_Walls;OST_Floors;OST_Roofs"), new Condition { Side = "b", Field = "fireRating", Op = "exists" } } },

        // ---- installations against each other: who usually gives way
        new() { Code = "B30", Group = "Tra impianti", Severity = Severity.Major,
            Name = "Reti di scarico a gravità",
            Reason = "Una rete di scarico ha la pendenza obbligata: di norma resta dov'è e si sposta l'altro impianto.",
            Conditions = { A(Pipes), new Condition { Side = "a", Field = "system", Op = "contains", Value = "scaric" }, B(Lines) } },
        new() { Code = "B31", Group = "Tra impianti", Severity = Severity.Major,
            Name = "Canali aria contro altri impianti",
            Reason = "Il canale è l'elemento più ingombrante e meno deviabile: di norma resta dov'è e si spostano tubazioni, passerelle o tubi protettivi.",
            Conditions = { A(Ducts), B(Pipes + ";" + Trays + ";" + Conduits) } },
        new() { Code = "B32", Group = "Tra impianti", Severity = Severity.Major,
            Name = "Elettrico contro tubazioni",
            Reason = "Una passerella o un tubo protettivo interferisce con una tubazione: di norma si sposta l'elettrico, che è più facile da deviare.",
            Conditions = { A(Trays + ";" + Conduits), B(Pipes) } },
        new() { Code = "B33", Group = "Tra impianti", Severity = Severity.Major,
            Name = "Testine sprinkler ostruite",
            Reason = "Una testina sprinkler tocca un altro impianto o una lampada: deve restare libera per erogare, quindi si sposta l'altro elemento.",
            Conditions = { A("OST_Sprinklers"), B(Lines + ";OST_LightingFixtures;" + Equipment) } },
        new() { Code = "B34", Group = "Tra impianti", Severity = Severity.Major,
            Name = "Apparecchiature contro impianti",
            Reason = "Un quadro o una macchina interferisce con una linea di impianto: l'apparecchiatura ha la precedenza, si sposta la linea.",
            Conditions = { A(Equipment), B(Lines) } },
    };

    static List<string> Split(string codes) => codes.Split(';').ToList();

    public static readonly IReadOnlyList<BaseTest> Tests = new List<BaseTest>
    {
        new() { Name = "elettrico-meccanico", What = "Passerelle, tubi protettivi, quadri e lampade contro canali, tubazioni e macchine.",
            CategoriesA = Split(Trays + ";" + Conduits + ";OST_ElectricalEquipment;OST_LightingFixtures"),
            CategoriesB = Split(Ducts + ";" + Pipes + ";" + Flexes + ";OST_MechanicalEquipment;OST_DuctTerminal") },
        new() { Name = "elettrico-antincendio", What = "Impianto elettrico contro testine sprinkler e dispositivi di rivelazione. Le tubazioni antincendio sono tubazioni: stanno nel controllo con il meccanico.",
            CategoriesA = Split(Trays + ";" + Conduits + ";OST_ElectricalEquipment;OST_LightingFixtures"),
            CategoriesB = Split("OST_Sprinklers;OST_FireAlarmDevices") },
        new() { Name = "meccanico-antincendio", What = "Canali, tubazioni e macchine contro testine sprinkler.",
            CategoriesA = Split(Ducts + ";" + Pipes + ";" + Flexes + ";OST_MechanicalEquipment;OST_DuctTerminal"),
            CategoriesB = Split("OST_Sprinklers") },
        new() { Name = "elettrico-elettrico", What = "Passerelle e tubi protettivi tra loro e contro i quadri.",
            CategoriesA = Split(Trays + ";" + Conduits), CategoriesB = Split(Trays + ";" + Conduits + ";OST_ElectricalEquipment") },
        new() { Name = "impianti-strutture", What = "Tutte le linee di impianto e le apparecchiature contro travi, pilastri e fondazioni.",
            CategoriesA = Split(Lines + ";" + Equipment), CategoriesB = Split(Structure) },
        new() { Name = "impianti-edile", What = "Tutte le linee di impianto e i terminali contro pareti, solai e controsoffitti.",
            CategoriesA = Split(Lines + ";" + Equipment + ";OST_LightingFixtures;OST_DuctTerminal;OST_Sprinklers;OST_PlumbingFixtures;" + Devices),
            CategoriesB = Split("OST_Walls;OST_Floors;OST_Ceilings") },
        new() { Name = "spazio-quadri", Kind = "clearance", ClearanceFaces = new() { "front" },
            What = "Lo spazio libero davanti ai quadri elettrici contro tutto il resto. La profondità va chiesta: il programma non ne propone.",
            CategoriesA = Split("OST_ElectricalEquipment"),
            CategoriesB = Split(Lines + ";OST_MechanicalEquipment;OST_PlumbingFixtures;OST_Walls;OST_StructuralColumns") },
        new() { Name = "spazio-macchine", Kind = "clearance", ClearanceFaces = new() { "front", "sides" },
            What = "Lo spazio per la manutenzione davanti e ai lati delle macchine contro impianti e strutture. La profondità va chiesta: il programma non ne propone.",
            CategoriesA = Split("OST_MechanicalEquipment"),
            CategoriesB = Split(Lines + ";OST_ElectricalEquipment;OST_Walls;OST_StructuralColumns;OST_StructuralFraming") },
    };
}
