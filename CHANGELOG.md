# Novità

Cosa cambia in ogni versione di Clash-MCP, dalla più recente. Claude legge questo elenco quando gli si chiede «cosa c'è di nuovo?».

Ogni versione ha un titolo `## <versione> - <giorno>` e sotto un punto per ogni novità, scritto per chi usa il programma.

## 0.10.0-beta.1 - 23/12/2026

- Alla domanda «cosa c'è di nuovo?» Claude risponde con le novità della versione installata e, se gli si dice da quale si arriva, di tutte quelle in mezzo. Risponde anche con Revit chiuso, come a «cosa sai fare?».
- Con il programma c'è l'elenco dei componenti che contiene (file `sbom.cdx.json`, nel formato CycloneDX), creato a ogni compilazione: serve per i controlli sulla sicurezza e per la normativa europea sui prodotti software.

## 0.9.0-beta.1 - 23/12/2026

- Il collegamento con Claude gira su .NET 10, ancora seguito da Microsoft con gli aggiornamenti di sicurezza.
- `Aggiorna.cmd` scarica l'ultima versione pubblicata, ne scrive l'impronta e, se gliela si dà, non installa nulla quando non coincide.
- Con il programma ci sono la licenza, gli avvisi sui componenti di terzi e le note su sicurezza e riservatezza.

## 0.8.0-beta.1 - 23/12/2026

- Funziona con due Revit aperti insieme: Claude chiede su quale modello lavorare.
- Elenca e cancella, dopo la conferma in Revit, le viste dei gruppi già risolti.
- Annulla anche una modifica precisa dello storico, non solo l'ultima, se nessuna modifica successiva tocca gli stessi elementi.

## 0.7.0-beta.1 - 23/12/2026

- Storico delle modifiche fatte al modello: spostamenti, scavalli, sostituzioni, parametri.
- Annullamento dell'ultima modifica, con prova e conferma in Revit.
- Il verbale ha la parte «Modifiche al modello».
- L'Autoprova controlla anche annullamenti, colori, viste e verbale.

## 0.6.0-beta.1 - 23/12/2026

- Verbale di coordinamento in PDF, con il modello di riferimento, i modelli collegati e un'immagine di ogni interferenza da decidere.
- Colori nella vista del registro, per gravità o per stato.
- Una vista salvata per ogni gruppo di interferenze.

## 0.5.0-beta.1 - 23/12/2026

- Lo scavallo resta sempre unito: misura i raccordi veri e alza lo scostamento al minimo che ci sta.
- Scavallo sopra, sotto o di lato, e oltre più ostacoli vicini; la distanza dall'ostacolo la dai tu.
- Sostituzione con una famiglia di un'altra categoria.
- Cambio di un parametro su molti elementi insieme.
- Nomi dei parametri dello studio e testo pronto per segnalare un problema su Teams.

## 0.4.0-beta.1 - 23/12/2026

- Collegamento a Claude solo come estensione di Claude Desktop; il componente si installa in tutti i Revit dal 2025 in poi, con il loro .NET. Comando per disinstallarlo.
- Spostamenti che rispettano workset e prestiti; più elementi spostati insieme, con T, scatole e pendenze.
- Scavallo per passerelle e tubi protettivi, con i parametri del tratto; vista 3D con la fase delle viste del progetto.
- Controlli delle reti interrate, regole base tra le discipline, fasi nella ricerca, richiesta fori.
- Spazi di rispetto su più lati, resistenza al fuoco, asole, verbale e risposta a «cosa sai fare?».
- Sostituzione di elementi, per esempio dei pozzetti: cambio di tipo e di misura con prova e conferma in Revit.
- `Aggiorna.cmd` per aggiornare con un doppio clic.

## 0.3.0-beta.1 - 22/12/2026

- Pacchetto pronto da dare ai colleghi, diario del componente e controllo che connettore e componente siano della stessa versione.

## 0.2.0 - 22/12/2026

- Comandi pronti in italiano, immagine dell'interferenza, storico dei controlli e avanzamento.
- «Da dove comincio?» per chi non sa cosa chiedere.

## 0.1.0 - 22/12/2026

- Registro delle interferenze con regole, gruppi, esportazione in BCF e in tabella, e collegamento con Claude.
- Componente per Revit 2025 e installazione con un doppio clic.
- Esclusione della geometria che non è un oggetto, ricerca interrompibile e parziale, spazio libero davanti ai quadri, spostamento provato prima di farlo.
