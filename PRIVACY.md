# Dati personali

Questa nota dice quali dati personali tratta Clash-MCP, dove li tiene e per quanto. Serve allo studio per la propria informativa e per il registro dei trattamenti. Non è un parere legale.

## Cosa viene salvato e dove

| Dato | Dove | Chi lo vede | Per quanto |
|---|---|---|---|
| Nome utente di Windows di chi approva regole, esclusioni, accettazioni e modifiche; note e responsabili scritti sulle interferenze | Registro `.clash.json` accanto al modello (per un modello condiviso in una cartella di rete, accanto al modello centrale; per un modello nel cloud, in Documenti\Clash-MCP) | Chi può aprire quella cartella | Finché il registro non viene cancellato |
| **Storico delle modifiche**: chi, quando, cosa, ID degli elementi | Nello stesso registro | Come sopra | Le ultime 1000 modifiche |
| Diario di funzionamento: comandi eseguiti, tempi, errori, nome del modello, nome utente nelle righe delle modifiche | `%LOCALAPPDATA%\Clash-MCP\log` | Solo l'utente del computer | Al massimo circa 2 MB (il file attuale e uno precedente) |
| Revit aperti: modello davanti, versione, nome utente | `%LOCALAPPDATA%\Clash-MCP\sessioni` | Solo l'utente del computer | Cancellato alla chiusura di Revit |
| Nomi dei parametri dello studio, con chi li ha approvati | `%APPDATA%\Clash-MCP\nomi-parametri.json` | Solo l'utente del computer | Finché non viene cambiato |
| Verbali, tabelle, BCF, segnalazioni di problemi: nomi utente, note, dati del modello | Cartella `clash-export` accanto al registro | Chi può aprire quella cartella | Finché non vengono cancellati |

Il diario non contiene gli argomenti dei comandi né le loro risposte, che portano i dati del modello.

## Cosa esce dal computer

- **Verso Claude.** Le risposte dei comandi (nomi e parametri degli elementi, note, nomi dei modelli, nomi utente nello storico e nelle approvazioni) vanno all'app di Claude e quindi ad Anthropic, secondo il contratto di chi la usa. Per i modelli di commessa serve un piano per aziende con l'accordo sul trattamento dei dati, e va verificato che il contratto con il cliente lo permetta.
- **Verso GitHub.** Aggiorna.cmd scarica i file da GitHub: GitHub vede l'indirizzo di rete del computer, come per qualsiasi scaricamento.
- **Nient'altro.** Il programma non ha telemetria e non apre porte di rete.

## Da fare in studio

- **Informativa ai colleghi.** Lo storico registra chi ha fatto quale modifica e quando. È uno strumento di lavoro, ma in Italia l'articolo 4 dello Statuto dei lavoratori e il GDPR (articolo 13) chiedono di informare le persone di cosa viene registrato e a che scopo, e di non usarlo per controllare il lavoro delle persone al di fuori di quanto dichiarato.
- **Accesso alle cartelle.** Registro e verbali stanno nella cartella del progetto: chi può aprirla vede nomi e note.
- **Conservazione.** Alla chiusura di una commessa, decidere se tenere o cancellare il registro `.clash.json` e la cartella `clash-export`.

## Cancellare i dati

Sono file sul computer o nella cartella del progetto: per cancellare i dati di una persona basta togliere le sue righe dal registro (è un file di testo JSON) o cancellare i file indicati sopra. Disinstalla.cmd toglie il programma, il diario e i file dei Revit aperti; non tocca i registri, i verbali e i nomi dei parametri dello studio.
