namespace ClashMcp.Core;

public sealed record PromptArgument(string Name, string Description, bool Required = false);

/// <summary>
/// A ready-made request the person picks from a menu of the assistant instead of writing it.
/// In the text, ${arguments.name} stands for the value of an argument.
/// </summary>
public sealed record PromptDef(string Name, string Title, string Description, string Text, params PromptArgument[] Arguments)
{
    /// <summary>The text with the given values in place; an argument left out becomes the fallback written for it.</summary>
    public string Fill(IReadOnlyDictionary<string, string> values)
    {
        string text = Text;
        foreach (PromptArgument argument in Arguments)
        {
            values.TryGetValue(argument.Name, out string? value);
            if (string.IsNullOrWhiteSpace(value))
            {
                if (argument.Required) throw new ArgumentException($"The prompt '{Name}' needs '{argument.Name}'.");
                value = Prompts.Fallback.GetValueOrDefault(Name + "." + argument.Name, "");
            }
            text = text.Replace("${arguments." + argument.Name + "}", value.Trim());
        }
        return text;
    }
}

/// <summary>
/// The ready-made requests. They are written for people who do not know what the tools are
/// called: each one says what to do, in which order, and where to stop and ask.
/// </summary>
public static class Prompts
{
    /// <summary>What an optional argument becomes when the person leaves it empty.</summary>
    public static readonly IReadOnlyDictionary<string, string> Fallback = new Dictionary<string, string>
    {
        ["riunione-di-coordinamento.dal"] = "l'ultima sessione di lavoro",
        ["novita.da"] = "che non ricordo: dimmi solo le novità di quella installata",
        ["sostituisci-elementi.cosa"] = "alcuni elementi del modello",
        ["segnala-un-problema.cosa"] = "te lo descrivo",
        ["togli-i-falsi-clash.categorie"] = "le categorie dove di solito si trovano: rivelatori e dispositivi antincendio, apparecchi di illuminazione, dispositivi elettrici, attrezzature",
    };

    const string Ground =
        " Lavora sul modello aperto nel programma di modellazione attraverso gli strumenti del registro delle interferenze." +
        " Rispondi in italiano, con parole semplici, senza nomi di strumenti." +
        " Ogni volta che nomini un'interferenza o un elemento scrivi il suo ID di Revit, quello che si cerca con Seleziona per ID." +
        " Non approvare e non accettare niente da solo: regole, esclusioni, accettazioni e spostamenti li conferma la persona nella finestra del programma.";

    public static readonly IReadOnlyList<PromptDef> All = new List<PromptDef>
    {
        new("cosa-sai-fare", "Cosa sai fare?",
            "Elenca quello che il connettore sa fare, con la frase per chiederlo, e quello che non fa.",
            "Cosa sai fare con il registro delle interferenze?" + Ground +
            " Raggruppa per argomento: per ognuno una riga su cosa fai e una o due frasi esatte che posso scriverti per chiederlo." +
            " Poi dimmi in poche righe cosa non fai. Alla fine chiedimi se voglio partire da qualcosa sul modello aperto."),

        new("novita", "Cosa c'è di nuovo?",
            "Dice cosa è cambiato nella versione installata di Clash-MCP e, se dici da quale arrivi, in tutte quelle in mezzo.",
            "Cosa c'è di nuovo in Clash-MCP? Arrivo dalla versione ${arguments.da}." + Ground +
            " Dimmi la versione installata e, per ogni versione nuova, le novità in poche righe, la più utile per prima." +
            " Alla fine proponimi di provarne una sul modello aperto e fermati.",
            new PromptArgument("da", "La versione che avevi prima, per esempio 0.8.0-beta.1. Vuoto: solo la versione installata.")),

        new("da-dove-comincio", "Da dove comincio?",
            "Dice a che punto è il modello aperto e le prossime cose utili da fare, con la frase per chiederle.",
            "Non so da dove cominciare: guidami." + Ground +
            " 1) Guarda cosa conviene fare adesso sul modello aperto." +
            " 2) Dimmi in due righe a che punto siamo: quanti test, quante interferenze aperte, quante gravi." +
            " 3) Elenca le prossime due o tre cose utili, la più importante per prima: per ognuna il motivo in una riga e la frase esatta che posso scriverti per farla." +
            " 4) Chiedimi da quale partire e fermati." +
            " Se il programma di modellazione non risponde, non riprovare: dimmi cosa devo aprire, cioè il programma, poi un modello, e di controllare che ci sia il pannello Clash-MCP."),

        new("primo-controllo", "Primo controllo di un modello",
            "Guarda il modello aperto, propone i test di interferenza adatti e li lancia dopo il tuo sì.",
            "Fai il primo controllo delle interferenze di questo modello." + Ground +
            " 1) Leggi lo stato del modello: livelli, modelli collegati, categorie presenti e test già salvati." +
            " 2) Proponimi un elenco breve di test stretti, una coppia di discipline per volta (per esempio tubazioni contro struttura, canali contro struttura, passerelle contro tubazioni), solo con categorie che nel modello esistono davvero. Se il modello è grande, dividi per livello." +
            " 3) Fermati e chiedimi quali salvare. Non salvare e non lanciare niente prima della mia risposta." +
            " 4) Dopo il mio sì, salva e lancia i test uno alla volta e alla fine dammi un riepilogo: quante interferenze, in quanti gruppi, quali sono i gruppi più pesanti." +
            " Per un test di spazio libero chiedimi tu la profondità: non proporne una."),

        new("controllo-settimanale", "Controllo settimanale",
            "Rilancia tutti i test salvati e dice cosa è cambiato dall'ultima volta.",
            "Fai il controllo periodico delle interferenze." + Ground +
            " 1) Leggi lo stato del modello e l'elenco dei test salvati. Se non ce ne sono, dimmelo e fermati." +
            " 2) Lancia tutti i test, uno alla volta, aspettando che ognuno finisca." +
            " 3) Dimmi cosa è cambiato in questa sessione rispetto a prima: interferenze nuove, risolte e ricomparse, divise per coppia di categorie, e quante ne restano aperte." +
            " 4) Elenca i cinque gruppi più gravi tra quelli nuovi o ricomparsi, con l'elemento che li causa e il livello." +
            " 5) Dimmi quante interferenze restano senza classificazione e se vedi cause comuni che meritano una regola. Non proporla ancora: prima chiedimelo."),

        new("togli-i-falsi-clash", "Togli le interferenze non reali",
            "Cerca la geometria che non è un oggetto (raggi di copertura, coni di luce, zone di rispetto) e propone di escluderla.",
            "Cerca le interferenze che non sono reali perché nascono da geometria che non è un oggetto fisico." + Ground +
            " Categorie da guardare: ${arguments.categorie}." +
            " 1) Leggi lo stato del modello e scegli tra quelle categorie le sole presenti." +
            " 2) Per ognuna guarda le parti della geometria: il corpo, i solidi di ogni sottocategoria e quelli accesi e spenti da un parametro sì/no. Segnala le parti molto più grandi del corpo dell'elemento e quelle con nomi che fanno pensare a copertura, raggio, ingombro, rispetto, manutenzione, luce." +
            " 3) Per ogni parte sospetta dimmi cosa pensi che sia, perché non è un oggetto e quante interferenze aperte ci cadono sopra. Se non sei sicuro, mostrami un'immagine di un caso." +
            " 4) Chiedimi quali escludere. Solo dopo la mia risposta proponi le esclusioni con la motivazione e chiedine l'approvazione." +
            " 5) Dopo ogni approvazione rilancia i test coinvolti e dimmi quante interferenze sono sparite." +
            " Non proporre di escludere geometria fisica ma poco importante: per quella servono le regole.",
            new PromptArgument("categorie", "Categorie da guardare, separate da virgola. Vuoto: rivelatori, illuminazione, dispositivi elettrici, attrezzature.")),

        new("classifica-le-interferenze", "Classifica le interferenze",
            "Cerca cause comuni tra le interferenze non classificate e propone regole con la motivazione.",
            "Aiutami a classificare le interferenze che nessuna regola copre ancora." + Ground +
            " 1) Leggi le regole già approvate, per non ripeterle." +
            " 2) Guarda le interferenze non classificate per gruppi, poi per coppia di categorie e per sistema, e cerca cause comuni: stesso tipo di elemento, stessa dimensione, stesso livello, stessa parte coinvolta." +
            " 3) Per ogni causa comune proponimi a parole una regola: quali interferenze prende, quale gravità dà e la ragione tecnica. Dimmi anche quante ne toccherebbe." +
            " 4) Fermati e chiedimi quali regole registrare. Solo dopo registrale come proposte e chiedine l'approvazione, una alla volta." +
            " Non proporre come trascurabile ciò che attraversa una struttura o un elemento con resistenza al fuoco. Se un dato manca, dillo invece di supporlo."),

        new("riunione-di-coordinamento", "Prepara la riunione di coordinamento",
            "Riepilogo per la riunione: cosa è cambiato, cosa resta aperto per gravità e per responsabile, file da mandare.",
            "Prepara il materiale per la riunione di coordinamento." + Ground +
            " Periodo da considerare: da ${arguments.dal}." +
            " 1) Leggi lo stato del modello. Se l'ultimo lancio di un test è vecchio rispetto al periodo, avvisami: il registro sa solo quello che i lanci hanno visto." +
            " 2) Dimmi cosa è cambiato nel periodo: nuove, risolte, ricomparse, accettate, per coppia di categorie, e il numero di aperte all'inizio e adesso." +
            " 3) Elenca i gruppi aperti di gravità critica e maggiore, con elemento, livello, responsabile e nota. Segnala quelli senza responsabile." +
            " 4) Scrivi un riepilogo di una pagina, pronto da incollare in un verbale: prima i numeri, poi i punti da decidere in riunione, uno per riga." +
            " 5) Chiedimi se preparare il verbale in PDF (o in pagina HTML), con o senza le immagini delle interferenze e dei gruppi principali, se salvare nel modello una vista per ogni gruppo principale, e se esportare il file BCF e la tabella da mandare agli altri progettisti, e con quale filtro." +
            " 6) Chiedimi se colorare la vista del registro per gravità o per stato, così in riunione si vede subito dove sono i problemi.",
            new PromptArgument("dal", "Data di inizio del periodo, per esempio 2026-12-14. Vuoto: l'ultima sessione di lavoro.")),

        new("regole-base", "Imposta le regole base tra le discipline",
            "Propone i controlli tra elettrico, meccanico, antincendio ed edile e le regole che tolgono i falsi clash e ordinano gli altri.",
            "Aiutami a impostare il modello per la progettazione integrata: elettrico, meccanico, antincendio ed edile." + Ground +
            " 1) Leggi i controlli tra discipline che conviene avere e dimmi quali mancano nel registro. Chiedimi quali creare, poi creali ed eseguili." +
            " 2) Leggi le regole base e spiegamele per gruppi, in poche righe: i contatti che ci sono per costruzione, i contatti da verificare, gli attraversamenti di strutture, solai e pareti, e le precedenze tra impianti. Per ogni regola dimmi quante interferenze aperte prenderebbe adesso." +
            " 3) Chiedimi come scriviamo la posa dei tubi protettivi sottotraccia e incassati nel parametro Posa, e come si chiamano da noi le reti di scarico: se è diverso da quello che cercano le regole base, proponimi una regola con le nostre parole al posto di quelle." +
            " 4) Chiedimi quali regole applicare e applicale tutte insieme: le confermo io, una volta sola, nella finestra del programma." +
            " 5) Dimmi quante interferenze hanno cambiato gravità e quante restano da classificare, con gli ID delle più gravi."),

        new("richiesta-fori", "Prepara la richiesta fori",
            "Elenca gli attraversamenti di travi, pilastri, solai e pareti da mandare a strutturista e architetto.",
            "Aiutami a preparare la richiesta fori." + Ground +
            " 1) Controlla quando sono stati lanciati l'ultima volta i controlli tra impianti e strutture e tra impianti ed edile: se mancano o sono vecchi dimmelo e chiedimi se rilanciarli." +
            " 2) Chiedimi quanto margine lasciare intorno a ogni impianto: non proporlo tu. Se non te lo do, elenca solo le dimensioni degli impianti." +
            " 3) Leggi gli attraversamenti e dimmi quanti sono, divisi tra strutture, solai e pareti, e quali elementi ne hanno di più, con gli ID." +
            " 4) Per le strutture elencameli tutti: elemento attraversato, impianto che lo attraversa, dimensione, quota. Chiedimi entro quale distanza unire i fori vicini dello stesso elemento in un'asola sola, e dimmi le asole che ne escono: le loro misure sono una stima da verificare sul disegno." +
            " Dimmi a parte quanti attraversamenti passano in elementi con resistenza al fuoco: vanno sigillati." +
            " 5) Dimmi cosa non è stato possibile leggere e perché." +
            " 6) Chiedimi se esportare la tabella da mandare agli altri progettisti."),

        new("sostituisci-elementi", "Sostituisci elementi",
            "Cambia il tipo o la misura di elementi del modello, per esempio pozzetti o scatole, dopo una prova e la tua conferma in Revit.",
            "Voglio sostituire undefined." + Ground +
            " 1) Trova gli elementi: chiedimi se sono alcuni, con i loro ID, o tutti quelli di un tipo, ed eventualmente su quale livello." +
            " 2) Elencami i tipi disponibili della stessa categoria e chiedimi con quale sostituirli: non sceglierlo tu, e non proporre misure." +
            " 3) Prova la sostituzione, contro un test se ce n'è uno adatto, e dimmi quanti elementi cambiano, quali interferenze spariscono o compaiono, quali parametri si perdono e quali collegamenti si staccano." +
            " 4) Se sono d'accordo, falla: la confermo io nella finestra del programma. Poi dimmi cosa è cambiato e cosa resta da sistemare a mano.",
            new PromptArgument("cosa", "Cosa sostituire, per esempio i pozzetti del piazzale.")),

        new("segnala-un-problema", "Segnala un problema",
            "Prepara il testo da incollare in chat per chi segue lo strumento, con versione, modello, ID e ultime righe del diario.",
            "Qualcosa non è andato come doveva: undefined." + Ground +
            " 1) Se non è chiaro, chiedimi in poche domande cosa stavo facendo, cosa mi aspettavo e cosa è successo, e gli ID degli elementi." +
            " 2) Prepara la segnalazione con l'operazione che era stata chiesta, se la conosci." +
            " 3) Mostrami il testo pronto da incollare e dimmi dove è salvato il file. Ricordami di dargli un'occhiata prima di mandarlo.",
            new PromptArgument("cosa", "Cosa non è andato, per esempio lo scavallo è venuto staccato.")),

        new("controllo-interrati", "Controlla le reti interrate",
            "Controlla distanze tra reti, profondità di posa, pendenze e tratte tra pozzetti dei tubi interrati.",
            "Aiutami a controllare le reti interrate del modello." + Ground +
            " 1) Guarda se ci sono già dei limiti salvati per gli interrati e dimmeli." +
            " 2) Se mancano o sono incompleti, chiedimi una cosa alla volta: quali categorie sono interrate e come le riconosco (per esempio dal parametro Posa), con quale parametro distinguo le reti, e poi i limiti che voglio controllare: distanza negli incroci e nei parallelismi tra quali reti, profondità minima, pendenza minima per le reti a gravità, lunghezza massima e numero massimo di curve tra due pozzetti. Non proporre tu nessun valore: se non te lo do, quel controllo si salta. Chiedimi anche se nel modello c'è il terreno o se la quota del terreno è fissa." +
            " 3) Salva i limiti: li confermo io nella finestra del programma." +
            " 4) Esegui il controllo e dimmi quanti rilievi ci sono per tipo, quali sono nuovi rispetto all'ultima volta e quanti sono spariti; poi i dieci peggiori, ognuno con gli ID degli elementi, le reti, il valore misurato e quello richiesto." +
            " 5) Dimmi quali controlli sono stati saltati e perché, e cosa non è stato possibile misurare." +
            " 6) Ricordami che i rilievi sono nel registro sotto il controllo «interrati»: posso vederli nel modello, annotarli, assegnarli, accettarli ed esportarli come le altre interferenze. Chiedimi se voglio vederne uno. Per gli incroci con fondazioni e muri controterra proponimi un controllo di interferenze normale tra le categorie interrate e quelle strutturali."),

        new("risolvi-un-gruppo", "Proponi una soluzione per un gruppo",
            "Guarda un gruppo di interferenze, lo mostra e prova uno spostamento senza toccare il modello.",
            "Aiutami a risolvere il gruppo di interferenze ${arguments.gruppo}." + Ground +
            " 1) Leggi le interferenze aperte del gruppo e i dati dell'elemento che le causa." +
            " 2) Mostrale nel modello e guarda l'immagine." +
            " 3) Dimmi quale dei due lati conviene spostare e perché. Di solito si sposta l'impianto più piccolo e non la struttura." +
            " 4) Prova due o tre spostamenti brevi, senza modificare il modello, e dimmi per ognuno quante interferenze toglie e se ne crea di nuove. Sposta insieme tutto quello che è legato all'elemento, non il pezzo da solo: i tratti collegati anche oltre le derivazioni, gli elementi fissati sopra come le scatole su una canalina, e i tubi che partono da quelli. Dimmi quanti elementi si sposterebbero e perché, e gli ID di quelli che restano fermi e verrebbero tirati." +
            " Per una passerella o un tubo protettivo, se spostare tutto il tratto è troppo, prova uno scavallo dell'ostacolo: dimmi da dove a dove, di quanto sale o scende, con che angolo, e cosa toccherebbero i nuovi tratti." +
            " 5) Proponimi il migliore e fermati: lo spostamento vero si fa solo se te lo chiedo, e lo confermo io nel programma." +
            " Se nessuno spostamento semplice funziona, dillo e spiega cosa andrebbe ridisegnato.",
            new PromptArgument("gruppo", "Chiave del gruppo, come compare nell'elenco dei gruppi.", Required: true)),
    };

    public static PromptDef Find(string name) =>
        All.FirstOrDefault(p => p.Name == name) ?? throw new KeyNotFoundException($"Unknown prompt '{name}'.");
}
