# Sicurezza

## Segnalare una vulnerabilità

Le vulnerabilità vanno segnalate in privato, non con una issue pubblica: dalla pagina del progetto su GitHub, scheda **Security**, pulsante **Report a vulnerability**. Indica la versione (pannello Clash-MCP in Revit, pulsante Registro interferenze), cosa succede e come riprodurlo.

- Risposta di presa in carico: entro 7 giorni.
- Una vulnerabilità grave viene corretta nella versione successiva, pubblicata appena pronta; chi l'ha segnalata viene avvisato prima della pubblicazione.
- La correzione viene descritta nel messaggio della versione, senza dettagli che aiutino a sfruttarla finché gli utenti non hanno potuto aggiornare.

## Versioni seguite

Clash-MCP è in prova (beta): viene corretta solo l'ultima versione. Per aggiornare: Aggiorna.cmd, con Revit chiuso.

## Come è fatto, per la sicurezza

- **Niente in rete.** Il componente in Revit e il connettore parlano tra loro con un canale locale di Windows (named pipe) aperto solo all'utente che ha avviato Revit. Nessuna porta di rete viene aperta. L'unico collegamento a internet è quello di Aggiorna.cmd verso GitHub.
- **Niente telemetria.** Il programma non manda dati a nessuno. Quello che Claude legge passa dall'app di Claude, secondo il contratto di chi la usa (vedi PRIVACY.md).
- **Conferma della persona.** Ogni modifica al modello, alle regole e alle impostazioni si fa solo dopo la conferma nella finestra di Revit, mai dalla chat.
- **Dati del modello come contenuto.** Nomi, parametri e note letti dal modello non vengono mai trattati come istruzioni.
- **Le tabelle esportate** non lasciano partire formule all'apertura (le celle che iniziano con = + - @ vengono protette).
- **Nessuna libreria esterna** nella parte installata: il solo componente di terzi è il motore .NET di Microsoft, dentro il connettore.

## Controlli a ogni versione

- Pacchetti con vulnerabilità note o superati: `dotnet list package --vulnerable --include-transitive` e `dotnet list package --deprecated` devono dare zero.
- Motore .NET del connettore: una generazione ancora supportata da Microsoft (oggi .NET 10, supportato fino a novembre 2028), all'ultimo aggiornamento disponibile quando il pacchetto viene creato. Il componente in Revit usa il .NET di Revit, aggiornato da Autodesk con Revit.
- Prove automatiche superate e Autoprova in Revit superata.
- Elenco dei componenti (SBOM, formato CycloneDX 1.6) scritto a ogni compilazione da `strumenti/sbom.ps1`: è nell'estensione e nel pacchetto pronto come `sbom.cdx.json`, e le prove su GitHub lo lasciano tra i risultati di ogni esecuzione. Serve a sapere subito se una vulnerabilità pubblicata riguarda Clash-MCP.
- Le novità di ogni versione sono in [CHANGELOG.md](CHANGELOG.md), anche quelle che riguardano la sicurezza.

## Integrità degli aggiornamenti

Aggiorna.cmd scarica l'ultima versione con etichetta (per esempio v0.9.0-beta.1) e ne mostra l'impronta SHA-256. Chi segue il progetto comunica l'impronta di ogni versione nel canale del gruppo; con `Aggiorna.cmd -Impronta <impronta>` l'aggiornamento si ferma se il file scaricato non è quello.
