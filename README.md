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
| Componente per Revit 2025 | Da scrivere |

Senza il componente il server parte e risponde, ma ogni strumento dice che il registro non è raggiungibile.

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

Con Claude Desktop, nel file di configurazione dei server MCP:

```json
{
  "mcpServers": {
    "clash": {
      "command": "dotnet",
      "args": ["C:/percorso/ClashMcp.Server.dll"]
    }
  }
}
```

## Riservatezza

I dati che l'assistente legge dal registro (nomi, parametri, note) vanno al servizio che lo fornisce. Prima di usarlo su un modello di commessa va verificato che il contratto lo permetta.

## Licenza

MIT. Vedi [LICENSE](LICENSE).

Progetto indipendente, non affiliato ad Autodesk. Revit è un marchio di Autodesk, Inc., citato solo per indicare la compatibilità.
