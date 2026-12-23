namespace ClashMcp.Core;

/// <summary>One thing the connector can do, said for the person at the model.</summary>
public sealed record Capability(string Area, string What, string Say, string Command = "");

/// <summary>
/// The answer to "what can you do?": what the connector does, in plain Italian, each with a sentence
/// the person can say and the ready-made request that does it. Fixed text: it needs no open model.
/// </summary>
public static class Capabilities
{
    public static readonly IReadOnlyList<Capability> All = new List<Capability>
    {
        new("Per cominciare", "Dice a che punto è il modello aperto e le prossime cose utili da fare.",
            "Da dove comincio?", "Da dove comincio?"),
        new("Per cominciare", "Dice cosa c'è di nuovo nella versione installata, o in tutte quelle uscite dopo la tua. Risponde anche con Revit chiuso.",
            "Cosa c'è di nuovo?", "Cosa c'è di nuovo?"),

        new("Controlli", "Propone i controlli di interferenza adatti al modello, anche con i modelli collegati, e li lancia dopo il tuo sì.",
            "Fai un primo controllo del modello.", "Primo controllo di un modello"),
        new("Controlli", "Controlla lo spazio che deve restare libero davanti, dietro, ai fianchi, sopra o sotto quadri e macchine. La profondità la dai tu.",
            "Controlla lo spazio libero davanti ai quadri elettrici."),
        new("Controlli", "Guarda il modello come lo mostrano le viste del progetto: fase e filtro delle fasi in uso. Gli elementi demoliti o futuri non vengono controllati.",
            "Con quale fase stai controllando?"),
        new("Controlli", "Rilancia i controlli e dice cosa è nuovo, cosa è risolto e cosa è tornato da una data.",
            "Cosa è cambiato dalla settimana scorsa?", "Controllo settimanale"),

        new("Registro", "Tiene il registro delle interferenze del modello: stato, gravità, a chi tocca, note. Le raggruppa per elemento, livello o sistema e dice sempre gli ID di Revit.",
            "Fammi vedere le interferenze gravi raggruppate per livello."),
        new("Registro", "Mostra un'interferenza in una vista 3D sezionata e, se serve, ne guarda l'immagine.",
            "Mostrami l'interferenza più grave."),

        new("Regole", "Imposta le regole base tra elettrico, meccanico, antincendio ed edile: toglie i contatti che ci sono per costruzione (raccordi, scatole nelle pareti, tubi interrati nel terreno, tubi in traccia) e mette in ordine il resto.",
            "Imposta le regole base tra le discipline.", "Imposta le regole base tra le discipline"),
        new("Regole", "Trova le interferenze non reali e propone regole o esclusioni con il motivo: per esempio la copertura dei rivelatori o il cono delle lampade. Le approvi tu nella finestra di Revit.",
            "Togli le interferenze non reali.", "Togli le interferenze non reali"),
        new("Regole", "Classifica le interferenze per gravità, con regole che spiegano il perché.",
            "Classifica le interferenze.", "Classifica le interferenze"),

        new("Soluzioni", "Propone come risolvere un gruppo di interferenze e prova lo spostamento prima di farlo. Sposta insieme quello che sta insieme: raccordi, T, scatole e tubi fissati sulla passerella, mantenendo le pendenze.",
            "Proponi una soluzione per il gruppo più grande.", "Proponi una soluzione per un gruppo"),
        new("Soluzioni", "Fa uno scavallo dell'ostacolo con passerelle, tubi protettivi, tubazioni e canali, anche su più tratti in fila e oltre più ostacoli vicini. Trova da solo lo scostamento minimo e, se vuoi, la direzione migliore; la distanza dall'ostacolo la dai tu. I nuovi pezzi prendono workset e parametri del tratto a cui si agganciano.",
            "Scavalca le due travi con la passerella, tenendoti a 100 mm, dove tocca meno."),
        new("Modifiche", "Sostituisce elementi con un altro tipo della stessa categoria, per esempio pozzetti, scatole, lampade o passerelle, uno per uno o tutti quelli di un tipo su un livello, mantenendo workset e parametri. Cambia anche la misura di passerelle, tubi protettivi, tubazioni e canali. Prima prova, poi chiede la conferma in Revit.",
            "Sostituisci i pozzetti 40x40 del piano interrato con quelli 60x60.", "Sostituisci elementi"),
        new("Modifiche", "Scrive lo stesso valore su un parametro di molti elementi insieme, per esempio la posa su tutti i tubi di un tratto, dopo una prova e la conferma in Revit.",
            "Metti Posa = interrata a tutti i tubi protettivi di questo tratto."),
        new("Impostazioni", "Usa i nomi dei parametri dello studio (impianto, posa, resistenza al fuoco, parametri da copiare negli scavalli) per regole, reti interrate e scavalli.",
            "Imposta i nomi dei parametri dello studio."),
        new("Aiuto", "Prepara la segnalazione di un problema da incollare in chat, con versione, modello, ID e ultime righe del diario.",
            "Lo scavallo è venuto staccato: prepara la segnalazione.", "Segnala un problema"),
        new("Soluzioni", "Tiene lo storico delle modifiche fatte con il connettore (spostamenti, scavalli, sostituzioni, parametri): chi, quando, cosa, quali ID.",
            "Cosa è stato modificato questa settimana?"),
        new("Soluzioni", "Annulla una modifica fatta con il connettore, anche dopo altre operazioni: l'ultima, oppure una precedente se dopo nessuno ha toccato gli stessi elementi. Lo scavallo torna un tratto dritto unito come prima, gli elementi tornano dove erano o con tipo, misura e valore di prima.",
            "Annulla l'ultima modifica."),
        new("Soluzioni", "Nei modelli condivisi controlla chi tiene gli elementi e li prende in prestito a tuo nome solo quando confermi.",
            "Posso spostare questi elementi o li tiene qualcun altro?"),

        new("Documenti", "Prepara la richiesta fori per strutturista e architetto: elemento attraversato, impianto, misura, quota. Unisce i fori vicini in asole e segnala quelli da sigillare negli elementi con resistenza al fuoco.",
            "Prepara la richiesta fori.", "Prepara la richiesta fori"),
        new("Documenti", "Scrive il verbale della riunione di coordinamento in PDF: modello di riferimento e modelli collegati, decisioni da prendere con un'immagine di ogni interferenza, gruppi principali con la loro vista nel modello.",
            "Prepara la riunione di coordinamento.", "Prepara la riunione di coordinamento"),
        new("Vista", "Colora la vista 3D del registro per gravità o per stato delle interferenze, e la ricolora a ogni controllo.",
            "Colora la vista per gravità."),
        new("Vista", "Salva nel modello una vista 3D per ogni gruppo principale, con gli stessi nomi del verbale.",
            "Salva una vista per ogni gruppo principale."),
        new("Vista", "Trova le viste dei gruppi ormai risolti e le cancella quando confermi in Revit.",
            "Cancella le viste dei gruppi risolti."),
        new("Aiuto", "Con due Revit aperti chiede su quale modello lavorare, e da lì parla con quello.",
            "Quali Revit sono aperti?"),
        new("Documenti", "Esporta le interferenze in BCF per gli altri programmi e in tabella per Excel.",
            "Esporta le interferenze critiche in BCF."),

        new("Reti interrate", "Controlla le reti interrate su distanze tra reti, profondità, pendenza e tratte tra pozzetti, con i limiti che dai tu.",
            "Controlla le reti interrate.", "Controlla le reti interrate"),
    };

    /// <summary>What it does not do: said with the rest, so that nobody expects it.</summary>
    public static readonly IReadOnlyList<string> Limits = new List<string>
    {
        "Non approva niente da solo: regole, esclusioni, accettazioni, spostamenti e scavalli li conferma la persona nella finestra di Revit.",
        "Non propone misure di norma (distanze, profondità, pendenze, margini): le chiede sempre a te.",
        "Funziona con Revit 2025 e successivi, aperto con un modello e con il pannello Clash-MCP.",
        "Non cambia mai i modelli collegati: legge la loro geometria, ma sposta solo gli elementi del modello aperto.",
    };
}
