# Clash-MCP

Registro delle interferenze per modelli BIM, con un server MCP che lo apre a un assistente come Claude.

Il programma di modellazione trova le interferenze ma non le gestisce: a ogni lancio l'elenco riparte da zero. Clash-MCP aggiunge quello che manca.

- **Test salvati**: coppie di categorie, livello, tolleranza. Si rilanciano con lo stesso nome.
- **Stato che resta**: ogni interferenza ha una chiave stabile. Al lancio successivo risulta nuova, attiva, risolta o accettata, e conserva nota e responsabile.
- **Gruppi**: un tubo che attraversa quaranta travetti è un problema, non quaranta righe.
- **Regole con motivazione**: l'assistente propone una regola di classificazione e ne spiega il motivo. La regola vale solo dopo l'approvazione di una persona, e da lì la applica il motore, senza IA.
- **Scambio**: esportazione in BCF 2.1 e in tabella CSV.

## Stato

Versione 0.1, in sviluppo.

| Parte | Stato |
|---|---|
| Nucleo (`src/ClashMcp.Core`) | Scritto, con prove automatiche |
| Server MCP (`src/ClashMcp.Server`) | Scritto, con prove automatiche |
| Componente per Revit 2025 (`src/ClashMcp.Revit`) | Scritto, mai compilato contro Revit né provato su un modello |

Il componente è stato scritto su un computer senza Revit. È stato controllato dal compilatore solo contro un'imitazione dell'API scritta a memoria, che non fa parte di questa repo. La prima compilazione vera e tutte le prove sono ancora da fare.

Senza il componente il server parte e risponde, ma ogni strumento dice che il registro non è raggiungibile.

## Installare

Sul computer dove è installato Revit 2025, con Revit chiuso:

1. Scarica questa repo (pulsante Code, Download ZIP) ed estrai tutto in una cartella.
2. Fai doppio clic su `Installa.cmd`.

Il file fa tre cose, senza diritti di amministratore:

- crea il server MCP come programma unico in `%LOCALAPPDATA%\Clash-MCP`;
- compila il componente con le librerie del Revit installato e lo copia tra i componenti aggiuntivi dell'utente;
- aggiunge il server alla configurazione di Claude Desktop, dopo averne salvato una copia.

Se manca l'SDK .NET 8 di Microsoft lo installa con winget. Se la compilazione fallisce, gli errori restano nel file `installa-errori.txt` accanto a `Installa.cmd`.

Al primo avvio Revit chiede se caricare il componente, e nella scheda dei componenti aggiuntivi compare il pannello Clash-MCP. Le librerie di Revit vengono lette dalla sua cartella di installazione e non vengono copiate.

Chi preferisce la riga di comando può usare `dotnet build src/ClashMcp.Revit -p:Deploy=true` per il solo componente.

## Autoprova

Nel pannello Clash-MCP di Revit c'è il pulsante Autoprova. Disegna alcuni blocchi lontano dal modello, li cerca, confronta il risultato con quello che la geometria impone (cinque interferenze di volume noto, un contatto che non deve contare) e annulla tutto. Dice se la ricerca funziona su quel computer, senza modificare il modello. Conviene lanciarla in un progetto piccolo, perché controlla anche i modelli generici già presenti.

## Cosa sa fare la ricerca

- **Si può interrompere**: l'assistente ha uno strumento per fermare il test in corso, e il registro resta com'era.
- **Rilancio parziale**: dopo una modifica si possono ricontrollare solo gli elementi cambiati dall'ultimo lancio completo nella stessa sessione di Revit.
- **Elementi collegati tra loro**: un tubo e il suo raccordo, o un apparecchio e il controsoffitto che lo ospita, si compenetrano per costruzione. Vengono riconosciuti e lasciati fuori, a meno che il test li chieda.
- **Spazio libero**: un test di tipo `clearance` controlla che davanti a ogni elemento del lato A (un quadro da aprire) resti libero uno spazio della profondità indicata. La profondità la dà chi imposta il test: il programma non ne propone una.
- **Spostamento provato**: l'assistente può chiedere cosa succederebbe spostando un elemento. Lo spostamento viene fatto e annullato, e si vede quali interferenze spariscono e quali nascono. Quello vero avviene solo dopo la conferma in Revit.
- **Categorie indipendenti dalla lingua**: ogni categoria ha anche il suo codice interno (per esempio `OST_PipeCurves`). Test e regole scritti con il codice valgono su un Revit in qualsiasi lingua.
- **Registro comune**: per un modello condiviso il registro sta accanto al modello centrale, e viene riletto quando un'altra persona lo ha modificato.
- **Identificativo IFC**: ogni elemento porta l'identificativo che avrà in un'esportazione IFC, così un altro programma ritrova gli elementi di un file BCF.

## Limiti noti del componente

- Niente di quanto sopra è stato provato in Revit.
- Durante una ricerca Revit resta bloccato. La si può fermare solo dall'assistente, non da Revit.
- **Esclusioni per parametro sì/no.** In un modello non condiviso il parametro viene spento dentro una transazione sempre annullata: è il modo esatto. In un modello condiviso o di sola lettura, e nei modelli collegati, il componente apre la famiglia in memoria e riconosce i solidi comandati dal parametro per posizione e volume. Un solido la cui misura dipende da parametri di istanza può non essere riconosciuto, e allora viene controllato come gli altri. La ricerca dice sempre quale dei due modi ha usato.
- Dopo l'approvazione di un'esclusione per parametro, le interferenze già registrate su quei solidi possono risultare "risolte" al lancio successivo invece di essere tolte.
- Lo spostamento provato non è disponibile nei modelli condivisi, perché anche una modifica annullata prenderebbe in prestito l'elemento dal modello centrale.
- Il rilancio parziale non vede le modifiche dentro i modelli collegati, e dopo il riavvio di Revit il primo lancio è completo.
- Se due persone scrivono il registro nello stesso istante, vale l'ultima scrittura.
- Con due sessioni di Revit aperte insieme, l'assistente si collega a una delle due senza poter scegliere.
- Gli elementi dei modelli collegati vengono inquadrati nella vista ma non selezionati.
- Lo spazio libero è misurato solo davanti a istanze di famiglia con un fronte orizzontale.

## Come è fatto

```
assistente  <-- MCP su stdin/stdout -->  ClashMcp.Server  <-- pipe locale -->  componente nel modellatore
                                                                              (registro + ricerca geometrica)
```

- Il **nucleo** non dipende dal modellatore. Vede il modello attraverso l'interfaccia `IModelSource` e chiede le conferme alla persona attraverso `IApprover`.
- Il **server** pubblica la tabella degli strumenti del nucleo e inoltra ogni chiamata sulla pipe. Non ha dipendenze esterne.
- La **pipe** accetta solo l'utente corrente.
- Il registro di un modello è un file JSON accanto al modello. Le esportazioni finiscono sempre nella cartella `clash-export` accanto al registro.

## Regole

Una regola dà una gravità (critica, maggiore, minore, trascurabile) a tutte le interferenze che soddisfano le sue condizioni.

- Chi la propone deve scriverne la motivazione.
- Una regola proposta non cambia niente. Viene mostrata con l'anteprima di quante interferenze toccherebbe.
- Solo la persona davanti al modello la approva o la respinge. L'assistente non ha uno strumento per farlo.
- Se più regole approvate valgono per la stessa interferenza, vince la più grave. Una regola larga non può nascondere quello che una regola stretta giudica critico.
- Un dato mancante non soddisfa nessuna condizione, tranne `missing`.
- Le interferenze che nessuna regola copre restano "non classificate": sono quelle su cui serve ancora un giudizio.

## Geometria che non è un oggetto

Molte famiglie contengono solidi che non sono oggetti fisici: il raggio di copertura di un rivelatore, il cono di luce di una lampada, una zona di manutenzione. Un controllo che guarda l'elemento intero li conta come interferenze.

Di solito questi solidi sono accesi e spenti da un parametro sì/no della famiglia.

- La ricerca lavora sui singoli solidi di ogni elemento, non sull'elemento intero.
- I solidi spenti e le sorgenti luminose non vengono mai controllati.
- Lo strumento `list_geometry_parts` elenca le parti presenti in una categoria: il corpo, i solidi di ogni sottocategoria e quelli comandati da un parametro sì/no, con il volume medio e in quanti elementi il parametro è acceso. Una parte molto più grande del corpo degli elementi è il segnale tipico.
- Un'**esclusione** toglie dalla ricerca i solidi comandati da un parametro, anche dove è acceso, oppure quelli di una sottocategoria. Il corpo dell'elemento resta controllato: un rivelatore dentro un canale è ancora un'interferenza.
- Come le regole, un'esclusione viene proposta con una motivazione e vale solo dopo l'approvazione della persona. All'approvazione le interferenze registrate su quella geometria vengono tolte dal registro, non segnate come risolte.
- Ogni interferenza riporta la parte coinvolta, e le regole possono usarla con il campo `part`.

## Compilare e provare

Serve l'SDK .NET 8.

```
dotnet build
dotnet test
```

## Collegare un assistente

`Installa.cmd` collega già Claude Desktop. A mano, nel file di configurazione dei server MCP:

```json
{
  "mcpServers": {
    "clash": {
      "command": "C:/Users/nome/AppData/Local/Clash-MCP/ClashMcp.Server.exe"
    }
  }
}
```

## Riservatezza

I dati che l'assistente legge dal registro (nomi, parametri, note) vanno al servizio che lo fornisce. Prima di usarlo su un modello di commessa va verificato che il contratto lo permetta.

## Licenza

MIT. Vedi [LICENSE](LICENSE).

Progetto indipendente, non affiliato ad Autodesk. Revit è un marchio di Autodesk, Inc., citato solo per indicare la compatibilità.
