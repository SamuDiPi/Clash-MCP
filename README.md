# Clash-MCP

Registro delle interferenze per modelli BIM, con un server MCP che lo apre a un assistente come Claude.

Il programma di modellazione trova le interferenze ma non le gestisce: a ogni lancio l'elenco riparte da zero. Clash-MCP aggiunge quello che manca.

- **Test salvati**: coppie di categorie, livello, tolleranza. Si rilanciano con lo stesso nome.
- **Stato che resta**: ogni interferenza ha una chiave stabile. Al lancio successivo risulta nuova, attiva, risolta o accettata, e conserva nota e responsabile.
- **Gruppi**: un tubo che attraversa quaranta travetti è un problema, non quaranta righe.
- **Regole con motivazione**: l'assistente propone una regola di classificazione e ne spiega il motivo. La regola vale solo dopo l'approvazione di una persona, e da lì la applica il motore, senza IA.
- **Storico**: ogni lancio viene registrato, e si può chiedere cosa è cambiato da una data.
- **Scambio**: esportazione in BCF 2.1, anche con un'immagine per ogni segnalazione, e in tabella CSV.

## Stato

Versione 0.10.0-beta.1, in prova.

| Parte | Stato |
|---|---|
| Nucleo (`src/ClashMcp.Core`) | Scritto, con prove automatiche |
| Server MCP (`src/ClashMcp.Server`) | Scritto, con prove automatiche |
| Componente per Revit 2025 e successivi (`src/ClashMcp.Revit`) | Compilato con Revit sui computer dello studio, in prova |

Il componente viene scritto su un computer senza Revit e si compila con Revit vero solo dove si installa. È in prova sui computer dello studio: le funzioni aggiunte di recente (sostituzione di elementi, scavallo su più tratti, spazi di rispetto su più lati, verbale) non sono ancora state provate su un modello.

Senza il componente l'estensione parte e risponde, ma ogni strumento dice che il registro non è raggiungibile.

## Installare

Clash-MCP è fatto di due pezzi, che si installano insieme:

- un **componente per Revit** (2025 e successivi), che tiene il registro e fa la ricerca;
- un'**estensione di Claude Desktop**, il file `Clash-MCP.mcpb`, che collega Claude al componente.

Non serve una chiave API: basta Claude Desktop con il proprio accesso, sullo stesso computer di Revit. L'installazione riguarda solo l'utente corrente e non chiede diritti di amministratore.

### Dal pacchetto pronto

Chi ha ricevuto il file `Clash-MCP-<versione>.zip`:

1. Estrae tutto in una cartella.
2. Con Revit chiuso, fa doppio clic su `Installa.cmd`.
3. Conferma in Claude Desktop l'installazione dell'estensione, che si apre da sola alla fine.

Non c'è niente da compilare e non serve installare altro. Le istruzioni sono nel file `LEGGIMI.txt` dentro il pacchetto.

Il pacchetto pronto non si scarica ancora da questa pagina: per ora lo crea chi ha i sorgenti e un computer con Revit, come spiegato più sotto.

### Dai sorgenti

1. Scarica questa repo (pulsante Code, Download ZIP) ed estrai tutto in una cartella.
2. Con Revit chiuso, fai doppio clic su `Installa.cmd`.

Il file fa tre cose:

- compila il server e lo chiude nel file `Clash-MCP.mcpb`, accanto a sé;
- compila il componente con le librerie del Revit installato e lo copia tra i componenti aggiuntivi dell'utente;
- apre `Clash-MCP.mcpb`, così Claude Desktop chiede se installare l'estensione.

L'installatore legge dal Revit installato quale .NET usa, perché cambia con gli aggiornamenti di Revit 2025: 8 nelle prime versioni, 10 dove la libreria di Revit è la 25.5. Compila il componente per quello e il server per .NET 10; se manca l'SDK .NET 10 lo installa con winget. Se la compilazione fallisce, gli errori restano nel file `installa-errori.txt` accanto a `Installa.cmd`.

Al primo avvio Revit chiede se caricare il componente, e nella scheda dei componenti aggiuntivi compare il pannello Clash-MCP. Le librerie di Revit vengono lette dalla sua cartella di installazione e non vengono copiate.

Se l'estensione non si apre da sola, in Claude Desktop si va in Impostazioni, Estensioni, e si trascina lì il file `Clash-MCP.mcpb`. Dalla stessa pagina si spegne e si toglie.

### Aggiornare

Dove Clash-MCP c'è già, con Revit chiuso, basta un doppio clic su `Aggiorna.cmd`. Scarica l'ultima versione pubblicata da questa pagina, ne scrive l'impronta, la installa come la prima volta e alla fine apre l'estensione in Claude Desktop, da confermare. Registri, regole e impostazioni restano come sono. Cosa è cambiato è scritto in [CHANGELOG.md](CHANGELOG.md), e a Claude basta chiedere «Cosa c'è di nuovo?».

- Lavora in `%LOCALAPPDATA%\Clash-MCP\aggiornamento` e non tocca la cartella da cui lo lanci.
- Per versione pubblicata si intende un'etichetta della repo come `v0.9.0-beta.1`. `Aggiorna.cmd` scarica quella più recente e controlla che la versione dentro l'archivio sia la stessa. Se non c'è ancora nessuna etichetta, scarica il ramo `main` e lo dice.
- L'impronta SHA-256 dell'archivio va confrontata con quella che chi ha preparato la versione pubblica sul canale dello studio. Per farlo controllare al programma: `Aggiorna.cmd -Impronta <impronta>`. Se non coincide non installa nulla.
- `-Versione 0.9.0-beta.1` scarica una versione precisa, `-Ramo main` lo stato attuale del ramo.
- Se Claude Desktop non sostituisce l'estensione, in Impostazioni, Estensioni si toglie Clash-MCP e si trascina lì il file `Clash-MCP.mcpb` di cui `Aggiorna.cmd` scrive il percorso; poi si chiude del tutto Claude Desktop e lo si riapre.
- `Aggiorna.cmd` c'è dalla versione 0.4.0-beta.1: chi ha una versione precedente aggiorna l'ultima volta a mano, scaricando lo zip e facendo doppio clic su `Installa.cmd`.
- Scarica ed esegue il codice di questa repo: va usato solo finché la repo resta sotto il controllo dello studio.

### Creare il pacchetto pronto

Il componente si compila solo dove ci sono le librerie di Revit, quindi il pacchetto pronto nasce su un computer con Revit 2025.

1. Scarica i sorgenti come sopra.
2. Con Revit chiuso, fai doppio clic su `Crea-pacchetto.cmd`. Installa tutto su quel computer, come `Installa.cmd`, e in più crea accanto a sé `Clash-MCP-<versione>.zip`.
3. Apri Revit e premi Autoprova. Solo se è superata il pacchetto va dato ad altri.

Dentro il pacchetto ci sono l'estensione, il componente compilato, l'installatore, la licenza, gli avvisi sui componenti di terzi, le note su sicurezza e riservatezza e le istruzioni. Le librerie di Revit non ci sono: il componente usa quelle del Revit di chi lo installa. I programmi non sono firmati, e Windows o Revit possono mostrare un avviso.

Un pacchetto creato su un Revit che usa .NET 10 non funziona su un Revit 2025 più vecchio che usa ancora .NET 8: l'installatore se ne accorge e lo dice. Il contrario funziona.

### Cosa non è ancora stato provato

L'estensione è stata creata e aperta come archivio, e il programma al suo interno risponde. Non è mai stata installata in Claude Desktop, e il suo manifesto non è stato controllato con lo strumento ufficiale del formato.

## Da dove si comincia

Chi apre Claude con l'estensione installata non deve sapere niente. Con un modello aperto in Revit basta scrivere **«Da dove comincio?»**.

- Claude legge lo stato del registro e risponde con le due o tre cose utili da fare in quel momento, ognuna con il motivo e la frase da scrivere per farla.
- I suggerimenti cambiano con lo stato: senza test propone il primo controllo, con lanci vecchi di una settimana propone di rilanciarli, con interferenze senza gravità propone di classificarle, e così via.
- Lo stesso elenco compare in Revit, nel pulsante Registro interferenze del pannello Clash-MCP.
- Se Revit non è aperto, Claude dice cosa aprire.

## Comandi pronti

L'estensione pubblica alcune richieste già scritte. In Claude Desktop compaiono nel menu del segno più, sotto il nome dell'estensione, e servono a chi non sa cosa chiedere.

| Comando | Cosa fa |
|---|---|
| Da dove comincio? | Dice a che punto è il modello e cosa conviene fare adesso |
| Cosa c'è di nuovo? | Le novità della versione installata, o di tutte quelle dopo la tua; risponde anche con Revit chiuso |
| Primo controllo di un modello | Guarda il modello, propone i test adatti e li lancia dopo il sì |
| Controllo settimanale | Rilancia tutti i test e dice cosa è cambiato |
| Togli le interferenze non reali | Cerca raggi di copertura, coni di luce e zone di rispetto, e propone di escluderli |
| Classifica le interferenze | Cerca cause comuni tra le non classificate e propone regole |
| Prepara la riunione di coordinamento | Riepilogo del periodo, aperte per gravità e responsabile, file da mandare |
| Proponi una soluzione per un gruppo | Mostra un gruppo e prova uno spostamento senza toccare il modello |

Ogni comando dice all'assistente di fermarsi a chiedere prima di salvare, proporre o spostare. Le approvazioni restano nella finestra di Revit.

## Diario

Il componente tiene un diario in `%LOCALAPPDATA%\Clash-MCP\log\clash-mcp.log`. Il pulsante Diario del pannello Clash-MCP apre la cartella. Quando qualcosa non va, è il file da mandare a chi segue il progetto.

- Registra l'avvio, con la versione del componente e di Revit, ogni operazione chiesta dall'assistente con la sua durata, il riepilogo di ogni ricerca, l'esito dell'Autoprova e gli errori per intero.
- Non registra gli argomenti delle operazioni né i loro risultati, quindi non contiene i dati degli elementi del modello. Contiene i nomi dati ai test e può contenere percorsi di file: conviene dargli un'occhiata prima di mandarlo.
- Resta sul computer. Oltre il megabyte ricomincia, tenendo una copia del precedente.

Il server e il componente si scambiano la versione a ogni chiamata. Se uno dei due è rimasto indietro dopo un aggiornamento, l'assistente dice di ripetere l'installazione invece di dare un errore oscuro. Il diario resta nella sua cartella anche se si toglie l'estensione.

## Autoprova

Nel pannello Clash-MCP di Revit c'è il pulsante Autoprova. Disegna alcuni blocchi lontano dal modello, li cerca, confronta il risultato con quello che la geometria impone (cinque interferenze di volume noto, un contatto che non deve contare) e annulla tutto. Poi, se nel modello c'è un tipo di passerella, disegna due passerelle attraversate da un ostacolo e prova le modifiche:

- uno scavallo con la distanza dall'ostacolo: lo scostamento calcolato deve passare sopra l'ostacolo a quella distanza, con 4 tratti e 4 raccordi tutti collegati;
- uno scavallo con uno scostamento troppo piccolo: deve essere alzato al minimo per i raccordi e restare unito;
- lo spostamento di un tratto con quello che gli è collegato: i raccordi devono seguirlo e restare collegati;
- il cambio di larghezza e di tipo di una passerella;
- la scrittura di un valore su un parametro;
- l'annullamento di ognuna di queste modifiche come lo fa lo storico: lo scavallo torna un tratto dritto della lunghezza di prima e unito alla curva in fondo, il tratto spostato torna giù, tipo, larghezza e parametro tornano come prima.

Poi prova le viste e il resto:

- una vista 3D nuova prende fase e filtro delle fasi della vista aperta (se la vista aperta non ha una fase, la prova viene saltata: aprire una pianta e rilanciare);
- la vista viene tagliata intorno a un elemento e l'elemento viene colorato;
- la vista di un gruppo viene creata e poi aggiornata senza doppioni;
- se nel modello ci sono due famiglie a punto di categorie diverse, un elemento viene sostituito con l'altra famiglia e poi rimesso com'era;
- il verbale viene scritto in PDF.

Ogni prova dice bene o ERRORE per conto suo, e alla fine tutto viene annullato: il modello non cambia. Conviene lanciarla dopo ogni aggiornamento e in un progetto piccolo, perché la ricerca controlla anche i modelli generici già presenti. Non prova ancora gli spazi di rispetto.

## Cosa sa fare la ricerca

- **Si può interrompere**: l'assistente ha uno strumento per fermare il test in corso, e il registro resta com'era.
- **Rilancio parziale**: dopo una modifica si possono ricontrollare solo gli elementi cambiati dall'ultimo lancio completo nella stessa sessione di Revit.
- **Elementi collegati tra loro**: un tubo e il suo raccordo, o un apparecchio e il controsoffitto che lo ospita, si compenetrano per costruzione. Vengono riconosciuti e lasciati fuori, a meno che il test li chieda.
- **Spazio libero**: un test di tipo `clearance` controlla che davanti a ogni elemento del lato A (un quadro da aprire) resti libero uno spazio della profondità indicata. La profondità la dà chi imposta il test: il programma non ne propone una.
- **Spostamento provato**: l'assistente può chiedere cosa succederebbe spostando uno o più elementi insieme. Lo spostamento viene fatto e annullato, e si vede quali interferenze spariscono e quali nascono. Quello vero avviene solo dopo la conferma in Revit, come una sola modifica che si annulla in un passo.
- **Si sposta ciò che è legato**: spostare un pezzo da solo lo fa urtare con i suoi vicini e piega quello che gli è collegato. Vedi il capitolo "Cosa si sposta insieme".
- **ID sempre in vista**: ogni interferenza riporta gli ID di Revit dei due elementi, e l'assistente ha l'istruzione di scriverli ogni volta che ne nomina una. Sono quelli che si cercano con Seleziona per ID.
- **Modelli condivisi e workset**: vedi il capitolo più sotto.
- **Categorie indipendenti dalla lingua**: ogni categoria ha anche il suo codice interno (per esempio `OST_PipeCurves`). Test e regole scritti con il codice valgono su un Revit in qualsiasi lingua.
- **Registro comune**: per un modello condiviso il registro sta accanto al modello centrale, e viene riletto quando un'altra persona lo ha modificato.
- **Immagine**: quando mostra un'interferenza nel modello, l'assistente può ricevere un'immagine della vista, con gli elementi coinvolti bordati di rosso. Serve a lui per giudicare e a chi legge per vedere il punto senza cambiare finestra. La stessa immagine può finire in ogni segnalazione di un file BCF, fino a quaranta per file.
- **Cosa è cambiato**: il registro tiene una riga per ogni lancio. L'assistente può chiedere quante interferenze sono comparse, sono state risolte, sono ricomparse o sono state accettate da una data, per coppia di categorie, e quante erano aperte allora e adesso.
- **Avanzamento**: durante un test lungo il server manda l'avanzamento all'assistente, se il programma che lo ospita lo chiede.
- **Lettura e modifica distinte**: ogni strumento dichiara se legge soltanto, se scrive nel registro o se cancella qualcosa o cambia il modello. Il programma che ospita l'assistente può così lasciar passare le letture e chiedere conferma per il resto.
- **Identificativo IFC**: ogni elemento porta l'identificativo che avrà in un'esportazione IFC, così un altro programma ritrova gli elementi di un file BCF.

## Limiti noti del componente

- Niente di quanto sopra è stato provato in Revit.
- Durante una ricerca Revit resta bloccato. La si può fermare solo dall'assistente, non da Revit.
- **Esclusioni per parametro sì/no.** In un modello non condiviso il parametro viene spento dentro una transazione sempre annullata: è il modo esatto. In un modello condiviso o di sola lettura, e nei modelli collegati, il componente apre la famiglia in memoria e riconosce i solidi comandati dal parametro per posizione e volume. Un solido la cui misura dipende da parametri di istanza può non essere riconosciuto, e allora viene controllato come gli altri. La ricerca dice sempre quale dei due modi ha usato.
- Dopo l'approvazione di un'esclusione per parametro, le interferenze già registrate su quei solidi possono risultare "risolte" al lancio successivo invece di essere tolte.
- Nei modelli condivisi lo spostamento provato è calcolato su una copia della geometria: non vede gli elementi ospitati o collegati che si muoverebbero insieme, se non sono tra quelli indicati.
- I collegamenti vengono letti dai connettori degli impianti e dall'elemento su cui una famiglia è fissata. Quello che è legato in altro modo va indicato per ID.
- "Appoggiato" è una stima: una famiglia con connettori, non fissata a niente, a meno di 150 mm dal bordo del tratto che si sposta.
- La prova di spostamento controlla le interferenze degli elementi che si spostano, non quelle dei tratti fermi che si allungano.
- Lo stato dei prestiti viene letto dalla copia locale e può essere vecchio: fa fede la risposta del modello centrale al momento dello spostamento.
- Il rilancio parziale non vede le modifiche dentro i modelli collegati, e dopo il riavvio di Revit il primo lancio è completo.
- Se due persone scrivono il registro nello stesso istante, vale l'ultima scrittura.
- Con due sessioni di Revit aperte insieme, l'assistente si collega a una delle due senza poter scegliere.
- Gli elementi dei modelli collegati vengono inquadrati nella vista ma non selezionati.
- Lo spazio libero è misurato solo davanti a istanze di famiglia con un fronte orizzontale.
- L'immagine si ottiene solo con la vista tagliata attorno agli elementi. Gli elementi dei modelli collegati non vengono bordati di rosso. Un'immagine troppo pesante non viene mandata.
- Il confronto nel tempo conosce solo quello che i lanci hanno visto: se il modello è cambiato e i test non sono stati rilanciati, non lo sa. Il numero di aperte all'inizio del periodo manca per i lanci registrati con la versione 0.1.
- L'avanzamento e la distinzione tra lettura e modifica dipendono dal programma che ospita l'assistente: il server li offre, ma non è stato verificato come Claude Desktop li usa.

## Come è fatto

```
assistente  <-- MCP su stdin/stdout -->  ClashMcp.Server  <-- pipe locale -->  componente nel modellatore
                                                                              (registro + ricerca geometrica)
```

- Il **nucleo** non dipende dal modellatore. Vede il modello attraverso l'interfaccia `IModelSource` e chiede le conferme alla persona attraverso `IApprover`.
- Il **server** pubblica la tabella degli strumenti e i comandi pronti del nucleo e inoltra ogni chiamata sulla pipe. Non ha dipendenze esterne.
- La **pipe** accetta solo l'utente corrente.
- Il registro di un modello è un file JSON accanto al modello. Le esportazioni finiscono sempre nella cartella `clash-export` accanto al registro.

## Versioni di Revit

Il componente funziona con **Revit 2025 e successivi**, cioè le versioni che girano sul .NET moderno. L'installatore cerca tutti i Revit presenti sul computer e installa il componente in ognuno; se per uno la compilazione non riesce, gli altri vengono installati lo stesso e l'errore finisce in `installa-errori-<anno>.txt`. Il pacchetto pronto contiene un componente per ogni Revit del computer dove è stato creato.

**Revit 2024 e precedenti non sono ancora supportati**: girano su una generazione diversa di .NET e hanno un'API diversa in più punti, quindi servono una seconda compilazione del nucleo e degli adattamenti. L'installatore li riconosce e li salta dicendolo.

## Disinstallazione

1. Chiudi Revit.
2. Fai doppio clic su `Disinstalla.cmd`: toglie il componente da tutti i Revit e il diario.
3. In Claude Desktop: Impostazioni → Estensioni → Clash-MCP → Disinstalla.

I registri delle interferenze (i file `.clash.json` accanto ai modelli, o in `Documenti\Clash-MCP`) non vengono toccati: sono il lavoro fatto, e si cancellano a mano se non servono più.

## Fasi

I controlli guardano il modello **come lo mostrano le viste del progetto**: stessa fase e stesso filtro delle fasi. Un elemento demolito in una fase precedente, o che appartiene a una fase successiva, non viene controllato: altrimenti uscirebbero interferenze con muri che non ci sono più o con impianti non ancora costruiti.

- Fase e filtro sono la coppia più usata nelle viste del modello, così il risultato non dipende dalla vista che hai aperta. A ogni controllo l'assistente dice quali ha usato e quanti elementi ha lasciato fuori.
- In un controllo si può indicare una fase e un filtro precisi per nome, oppure `*` per controllare tutti gli elementi qualunque sia la fase.
- Per i modelli collegati vale la fase con lo stesso nome; se non c'è, quel modello viene controllato per intero.

## Cosa sa fare

Basta chiedere a Claude **«cosa sai fare?»**: risponde con l'elenco di quello che il connettore fa, raggruppato per argomento, con la frase da scrivere per ognuna, e con quello che non fa. C'è anche il comando pronto **Cosa sai fare?**. Funziona anche senza un modello aperto.

## Sostituire elementi

L'assistente può dare a uno o più elementi **un altro tipo della stessa categoria**: per esempio pozzetti, scatole, lampade o passerelle. Si indicano gli ID, oppure "tutti quelli di questo tipo", anche solo su un livello. Può anche cambiare la **misura** di passerelle, tubi protettivi, tubazioni e canali: i raccordi collegati si adeguano. C'è il comando pronto **Sostituisci elementi**.

1. Elenca i tipi caricati nel modello per quella categoria: **il tipo e la misura li scegli tu**, l'assistente non li propone.
2. Prova la sostituzione senza toccare il modello: quanti elementi cambiano, quali interferenze spariscono o compaiono (se gli dai un controllo), quali parametri compilati si perdono perché il nuovo tipo non li ha, quali collegamenti si staccano.
3. Se sei d'accordo nella finestra di Revit, la fa in un'unica modifica annullabile.

Workset e parametri compilati restano: se il nuovo tipo ha lo stesso parametro, il valore di prima viene riscritto.

**Con una famiglia di un'altra categoria.** Se il nuovo tipo è di un'altra categoria (per esempio pozzetti modellati come generici da sostituire con la famiglia giusta), ogni elemento viene eliminato e al suo posto ne viene posato uno nuovo, nello stesso punto e con la stessa rotazione, con workset e parametri compilati riscritti. I collegamenti vengono rifatti dove la nuova famiglia ha un connettore nello stesso punto; quelli da ricollegare a mano vengono elencati con l'ID. Gli elementi nuovi hanno ID nuovi: al controllo successivo le loro interferenze risultano risolte e nuove.

Limiti:

- con un'altra categoria vale solo per famiglie non ospitate: quelle su pareti o facce si sostituiscono con un tipo della stessa categoria o a mano;
- una famiglia diversa può avere il punto di inserimento altrove: controlla la posizione dei nuovi elementi;
- nei modelli condivisi la prova non cambia il modello, per non prendere niente in prestito: interferenze, parametri persi e collegamenti si vedono dopo la sostituzione, che resta annullabile;
- al massimo 500 elementi per volta.

## Cambiare un parametro su molti elementi

L'assistente può scrivere lo stesso valore su un parametro di molti elementi insieme: per esempio **Posa = interrata** su tutti i tubi protettivi di un tratto, o tutti quelli di un tipo su un livello. Prima prova: quanti cambiano, quanti hanno già quel valore, quali non hanno il parametro o non lo lasciano scrivere, e alcuni valori di adesso. Poi chiede la conferma nella finestra di Revit e scrive tutto in un'unica modifica annullabile. Il valore lo decidi tu. I parametri del tipo non vengono toccati: cambierebbero tutti gli elementi di quel tipo.

## Nomi dei parametri dello studio

Alcune funzioni cercano un parametro per nome: le regole base sulla posa (tubi in traccia o incassati), le reti interrate (che parametro distingue una rete dall'altra), la resistenza al fuoco di pareti e solai, i parametri che uno scavallo copia sui nuovi raccordi. Di partenza i nomi sono **Impianto** e **Posa**, la resistenza al fuoco è quella standard di Revit e i parametri dello scavallo sono quelli della tabella sopra, riconosciuti dalle parole del nome.

Se nello studio si chiamano diversamente, si chiede a Claude di **impostare i nomi dei parametri dello studio**: li conferma chi sta in Revit e valgono per tutti i modelli di quel computer (il file è `%APPDATA%\Clash-MCP\nomi-parametri.json` e si può copiare sugli altri computer).

## Storico delle modifiche

Ogni modifica fatta con il connettore (spostamento, scavallo, sostituzione, cambio di parametro, annullamento) viene scritta nello storico del registro: numero, chi, quando, cosa, gli ID cambiati, creati e cancellati. Si chiede per esempio «Cosa è stato modificato questa settimana?» o «Chi ha toccato l'elemento 123456?». Le modifiche fatte a mano in Revit non ci sono. Il verbale ha una sezione con le modifiche del periodo. Lo storico tiene le ultime 1000 modifiche.

## Annullare l'ultima modifica

«Annulla l'ultima modifica» rimette il modello com'era prima dell'ultima modifica fatta con il connettore, anche se nel frattempo hai fatto altro in Revit, dopo la conferma nella finestra di Revit:

- **spostamento**: gli elementi tornano dove erano;
- **scavallo**: tratti e raccordi dello scavallo vengono cancellati, il tratto torna dritto e viene riunito a quello che c'era dopo; se lo scavallo prendeva più pezzi in fila, tornano un pezzo solo con i parametri del primo;
- **sostituzione**: gli elementi riprendono tipo e misura di prima; con una famiglia di un'altra categoria viene rimesso un elemento della famiglia di prima, con un ID nuovo;
- **parametro**: ogni elemento riprende il suo valore di prima.

Di solito si annulla l'ultima modifica. Si può anche annullare una modifica precedente per numero («Annulla la modifica 12»), purché nessuna modifica fatta dopo, e ancora in piedi, abbia toccato gli stessi elementi: altrimenti viene detto quali annullare prima. Se un elemento della modifica non c'è più, l'annullamento viene rifiutato e non cambia niente. Se gli elementi sono stati cambiati a mano dopo la modifica, conviene controllare il risultato. Subito dopo una modifica resta comunque possibile anche Annulla di Revit.

## Viste dei gruppi risolti

«Cancella le viste dei gruppi risolti» elenca le viste 3D salvate per i gruppi («Clash-MCP - …») che non hanno più interferenze aperte e, dopo la conferma nella finestra di Revit, le cancella. Si possono anche chiedere solo alcune per nome. Non vengono mai toccate la vista Clash-MCP del registro, la vista aperta sullo schermo e le viste rinominate a mano. La cancellazione resta nello storico e si annulla con Annulla di Revit.

## Due Revit aperti insieme

Ogni Revit con Clash-MCP apre un canale suo e scrive quale modello ha davanti. Con un solo Revit aperto non cambia niente. Con due o più, Claude chiede su quale modello lavorare («Quali Revit sono aperti?», poi «Lavora sul modello Scuola») e da lì parla con quello, finché non ne scegli un altro o lo chiudi. Il connettore e il componente in Revit vanno aggiornati insieme: un connettore vecchio non trova il canale nuovo.

## Segnalare un problema

Quando qualcosa non va, basta dirlo a Claude o usare il comando pronto **Segnala un problema**: prepara un testo da incollare nella chat dei colleghi, con versione, modello, cosa si stava facendo, cosa ci si aspettava, cosa è successo, gli ID coinvolti, l'operazione chiesta e le ultime righe del diario. Viene salvato anche come file nella cartella `clash-export` accanto al registro. Il testo contiene il nome del modello: va guardato prima di mandarlo.

## Spazi di rispetto

Un controllo può cercare, invece delle sovrapposizioni, lo **spazio che deve restare libero** intorno a un elemento: davanti a un quadro da aprire, davanti e ai lati di una macchina da mantenere, sopra o sotto. I lati si scelgono tra davanti, dietro, fianchi, sopra e sotto; la profondità la dai tu, il programma non ne propone. Tra i controlli proposti ci sono **spazio-quadri** e **spazio-macchine**.

## Verbale di coordinamento

Il comando pronto **Prepara la riunione di coordinamento** può scrivere il verbale in **PDF** (oppure, a richiesta, in una pagina HTML): interferenze aperte per gravità e per controllo, cosa è cambiato da una data, proposte in attesa, interferenze critiche e importanti da decidere con i loro ID, gruppi principali, richiesta fori e reti interrate. Il file va nella cartella clash-export accanto al registro.

- **Modello di riferimento**: in testa il modello aperto e i modelli collegati che hanno elementi in interferenza; in ogni riga il modello di ciascun elemento.
- **Immagini**: se le chiedi, ogni interferenza da decidere ha una breve immagine del punto nel modello (le prime 16), e i gruppi principali la loro; al massimo 24 immagini. Ogni immagine sposta la vista di Revit, quindi ci vuole qualche istante per ciascuna.
- **Viste dei gruppi**: se lo chiedi, per ogni gruppo principale viene salvata nel modello una vista 3D tagliata intorno ai suoi elementi, con lo stesso nome scritto nel verbale (per esempio «Clash-MCP - Tubazioni Tubo acciaio DN 150 (123456)»). Si può fare anche da sola: «Salva una vista per ogni gruppo principale». Una vista con lo stesso nome viene aggiornata; le viste non vengono mai cancellate, nemmeno quando il gruppo è risolto: quelle si cancellano a mano.
- Il PDF è scritto dal programma stesso, senza librerie esterne, con i caratteri standard che ogni lettore PDF ha.

## Colori nella vista del registro

«Colora la vista per gravità» colora nella vista 3D **Clash-MCP** gli elementi delle interferenze aperte secondo la più grave delle loro interferenze: critica rosso, importante arancione, lieve giallo, trascurabile grigio, da classificare viola. «Per stato» usa invece nuova rosso, attiva arancione, accettata verde. I colori vengono rimessi a ogni controllo, finché non chiedi di toglierli. Cambia solo l'aspetto di quella vista, non il modello. Gli elementi dei modelli collegati non si possono colorare uno per uno: il numero viene detto.

## Richiesta fori

Ogni interferenza aperta tra una linea di impianto (canale, tubazione, passerella, tubo protettivo) e una trave, un pilastro, una fondazione, un solaio, una parete o un tetto è un foro che qualcuno deve approvare. Il comando pronto **Prepara la richiesta fori** li elenca raggruppati per elemento attraversato, le strutture per prime: cosa attraversa, dimensione, quota, ID.

- **Il margine lo dai tu**: la dimensione del foro è quella dell'impianto più il margine su ogni lato. Senza margine vengono date solo le dimensioni degli impianti.
- I contatti per costruzione (gravità trascurabile) restano fuori; gli attraversamenti accettati restano dentro, perché il foro serve lo stesso.
- **Fori vicini in un'asola**: se dai una distanza, i fori dello stesso elemento più vicini di così vengono proposti come un'asola unica, con misure stimate da verificare sul disegno.
- **Elementi con resistenza al fuoco**: dove la parete, il solaio o la copertura attraversati hanno una resistenza al fuoco scritta in Revit, il foro viene segnalato come da sigillare, e la regola base B23 lo classifica critico.
- Si esporta in tabella (CSV), una riga per foro, da mandare a strutturista e architetto.
- Non viene disegnato niente nel modello: è un elenco.
- Per passerelle e canali larghezza e altezza vengono registrate dal prossimo controllo in poi: per gli attraversamenti trovati prima si conosce solo il lato maggiore.

## La vista del registro e le fasi

La vista 3D che il registro crea per mostrare un'interferenza usa la **fase** e il **filtro delle fasi** del progetto: li prende dalla vista che hai aperta in quel momento. Se stai già guardando la vista del registro, la prima volta prende la coppia più usata nelle altre viste del modello, poi tiene quella che ha.

## Cosa si sposta insieme

Alzare o abbassare una canalina non riguarda solo la canalina. Lo spostamento sposta **tutto della stessa misura, come un corpo solo**: così le pendenze e le giunzioni tra gli elementi spostati restano come sono.

L'assistente sceglie fin dove arrivare:

| Seguito | Cosa prende |
|---|---|
| nessuno | solo gli elementi indicati per ID |
| tratto | tubi, canali, passerelle e raccordi collegati, fino alla prossima derivazione |
| collegati | anche oltre i T e le altre derivazioni; gli elementi fissati sopra, come le scatole di derivazione su una canalina; e quello che è collegato a quelli, come i tubi protettivi che partono dalle scatole, anche se non sono fissati alla canalina |
| contesto | come sopra, più i pezzi di impianto solo appoggiati su un tratto che si sposta |

Dove si ferma:

- **Tratti nella direzione dello spostamento.** Una calata verticale, quando si alza una canalina, resta ferma e si allunga o si accorcia. La sua pendenza non cambia.
- **Apparecchiature e terminali.** Un quadro, una pompa, una presa a parete restano dove sono.

Dove un elemento fermo è collegato a qualcosa che si sposta e non può assorbire lo spostamento, il collegamento verrebbe tirato o staccato. Questi punti vengono elencati per ID, all'assistente e nella finestra di conferma in Revit, perché vanno guardati. Se sono molti, lo spostamento è la soluzione sbagliata.

La finestra di conferma dice quanti elementi si spostano e perché: indicati, collegati, fissati sopra, appoggiati. Oltre 500 elementi lo spostamento viene rifiutato.

## Scavallo di un ostacolo

Quando spostare tutto il tratto è troppo, una passerella o un tubo protettivo può **scavalcare** l'ostacolo: passargli sopra, sotto o di fianco. Lo stesso vale per una **tubazione** o un **canale**.

L'assistente indica il tratto rettilineo, l'ostacolo, di quanto scostarsi, l'angolo delle rampe (da 15° a 90°, di norma 45°) e quanto tenersi prima e dopo l'ostacolo (di norma 100 mm). Prima prova, senza toccare il modello: dice da dove a dove il tratto lascia il suo asse e cosa toccherebbero i nuovi tratti. Poi, se sei d'accordo nella finestra di Revit, lo costruisce in un'unica modifica annullabile:

- il tratto viene accorciato fino all'inizio dello scavallo;
- vengono creati **4 tratti rettilinei** (rampa, tratto scostato, rampa, resto del tratto) e **4 raccordi**;
- quello che era collegato in fondo al tratto resta collegato.

**Scostamento e direzione trovati da soli.** Invece di dire di quanto salire, si può dire solo da che parte passare (sopra, sotto, a destra, a sinistra) e **quanto tenersi dall'ostacolo**, che dai tu: lo scostamento minimo viene calcolato dall'ingombro dell'ostacolo, dalla misura della passerella o del tubo e dai suoi raccordi. Con "dove tocca meno" vengono provate tutte e quattro le direzioni e viene scelta quella che supera l'ostacolo toccando meno cose, e a parità la più bassa; l'assistente dice quale ha scelto e perché.

**Più ostacoli vicini.** Due travi di fila, o una trave e un canale vicini, si superano con un solo scavallo che li comprende tutti, invece di due scavalli attaccati.

**Resta sempre unito.** Prima di disegnare lo scavallo vengono misurati i raccordi veri di quel tipo e di quella misura, per quella piega. Se lo scostamento richiesto è troppo piccolo perché tra le due curve di ogni rampa resti un tratto dritto (almeno 50 mm), viene alzato al minimo che serve, arrotondato ai 10 mm, e la prova lo dice. Lo stesso per il tratto scostato, se le sue due curve non ci stanno. Dopo la costruzione si controlla che tutti i tratti ci siano e che ogni raccordo sia collegato dalle due parti: se no, non cambia niente.

**Più tratti in fila.** Se lo scavallo non ci sta in un tratto solo, vengono presi anche i tratti che proseguono sulla stessa linea, dello stesso tipo e della stessa misura (fino a 8): il primo e l'ultimo restano e vengono accorciati, i giunti e i tratti interi in mezzo vengono eliminati, e i tratti nuovi sono 3. La finestra di Revit dice quali elementi vengono eliminati.

**Quello che sta sopra.** Scatole e apparecchi fissati o appoggiati sul pezzo che viene scostato si spostano con lui. Quelli che stanno sulle rampe restano dove sono e vengono elencati, da sistemare a mano. Quelli fissati su un tratto che viene eliminato vengono eliminati da Revit insieme al tratto: la finestra li elenca prima.

**Tratti interrati.** Se il tratto rientra nelle reti interrate impostate, la prova dice a che profondità resta il tratto scostato e la confronta con il minimo che hai impostato per quella rete.

**I nuovi elementi mantengono i parametri del tratto a cui si agganciano.** I tratti rettilinei nascono come copia del tratto, quindi hanno lo stesso tipo, le stesse dimensioni e gli stessi valori. Sui raccordi vengono scritti:

| | Parametri mantenuti |
|---|---|
| Passerelle e raccordi passerella | workset, alimentazione, coperchio, finitura, impianto, posa, quantità, scomparti o setti, tipologia |
| Tubi protettivi e raccordi tubi protettivi | workset, alimentazione, finitura, impianto, posa, quantità, tipologia |

I parametri vengono riconosciuti dal nome, senza badare a maiuscole e accenti. Se un raccordo non ha uno di questi parametri, o non lo lascia scrivere, l'assistente lo dice con l'ID del raccordo: va compilato a mano.

Limiti:

- i tratti in fila devono essere dritti, dello stesso tipo e misura, uniti direttamente o da un solo giunto: a una curva o a una derivazione ci si ferma, e se lo scavallo non ci sta viene rifiutato;
- per tubazioni e canali i raccordi prendono solo il workset, e isolamento e rivestimento non vengono rifatti sui nuovi tratti;
- un elemento fissato su una faccia può non lasciarsi spostare: in quel caso l'assistente lo dice con il suo ID;
- la prova controlla i nuovi tratti rettilinei, non i raccordi;
- il tipo della passerella o del tubo deve avere i raccordi per quella piega, altrimenti la prova lo dice e non cambia niente;
- quello che è collegato a una scatola che si sposta (per esempio un tubo protettivo) non la segue: va sistemato a mano.

## Regole base per la progettazione integrata

Quando nello stesso modello si incontrano elettrico, meccanico, antincendio ed edile, molte "interferenze" non lo sono: una lampada sta nel controsoffitto, una presa sta nella parete. Le regole base le tolgono di mezzo e mettono in ordine le altre. In Claude c'è il comando pronto **Imposta le regole base tra le discipline**.

| Gruppo | Regole | Gravità |
|---|---|---|
| Contatti per costruzione | elementi collegati o ospitati; apparecchi nel controsoffitto; dispositivi a parete; sanitari su parete o pavimento; elementi nel terreno (tubi interrati, pozzetti, fondazioni); tubi protettivi sottotraccia o incassati (dal parametro *Posa*) | trascurabile |
| Contatti da verificare | coibentazioni; flessibili; impianti elettrici tra loro | lieve |
| Attraversamenti | impianti contro strutture | critica |
| | impianti contro solai; impianti contro pareti | importante |
| Tra impianti | reti di scarico a gravità; canali aria contro altri impianti; elettrico contro tubazioni; testine sprinkler ostruite; apparecchiature contro impianti | importante, con scritto chi di norma si sposta |

Come funzionano:

- **Le approvi tu, una volta sola**: l'assistente le propone, in Revit compare un'unica finestra con l'elenco e quante interferenze prende ognuna.
- **Vince la più grave**: una regola "per costruzione" non può mai nascondere un attraversamento di struttura.
- **Non contengono misure**: dicono solo cosa si tocca per costruzione, cosa richiede un foro e chi di norma cede il passo.
- **Si adattano**: le regole sui tubi protettivi cercano "tracc" e "incass" nel parametro *Posa*, quella sugli scarichi cerca "scaric" nel nome del sistema. Se da voi si scrive diversamente, l'assistente propone una regola con le vostre parole.

Insieme alle regole l'assistente propone i controlli tra discipline: elettrico-meccanico, elettrico-antincendio, meccanico-antincendio, elettrico-elettrico, impianti-strutture, impianti-edile.

## Reti interrate

Sotto terra quasi niente si tocca: il problema sono le distanze e le quote. Per questo gli interrati hanno un controllo a parte, che non cerca sovrapposizioni ma misura:

| Controllo | Cosa segnala |
|---|---|
| Incroci | due reti troppo vicine dove si incrociano o si avvicinano |
| Parallelismi | due reti troppo vicine mentre corrono affiancate, e per quanti metri |
| Profondità di posa | la sommità del tubo troppo vicina al terreno, nel punto meno profondo |
| Pendenze | tratti troppo piani, per le reti a gravità |
| Tratte tra pozzetti | tubi protettivi troppo lunghi o con troppe curve tra un pozzetto e l'altro |

**I limiti li dai tu.** Lo strumento non propone nessun valore: distanze, profondità, pendenze e lunghezze vengono chieste, mostrate nella finestra di Revit per conferma e salvate nel registro del progetto. Un controllo senza il suo limite viene saltato, e l'assistente lo dice.

Come vengono riconosciute le cose:

- **Tratti interrati**: per categoria (tubi protettivi, tubazioni), e se serve solo quelli con un certo valore in un parametro, per esempio *Posa* che contiene "interr".
- **Reti**: dal parametro *Impianto* (o da quello che indichi). Dove è vuoto si usa il nome del sistema o la categoria.
- **Terreno**: quello modellato sopra il tubo (superficie topografica, pavimentazioni), oppure una quota fissa.
- **Pozzetti**: le famiglie con "pozzett" nel nome (o il testo che indichi).

**I rilievi entrano nel registro**, sotto il controllo `interrati`: ognuno ha stato, gravità, nota e responsabile come le altre interferenze, si mostra nel modello, si accetta, si esporta in BCF e in tabella, e si chiude da solo quando al controllo successivo non c'è più. Le regole possono classificarli dal tipo di rilievo (campo `finding`). In Claude c'è il comando pronto **Controlla le reti interrate**.

Limiti:

- le distanze sono misurate tra i tratti rettilinei, dall'asse e dalle dimensioni esterne: i raccordi non vengono misurati;
- il terreno viene cercato in una vista 3D del modello: quello nascosto in quella vista o di un'altra fase non viene visto;
- la pendenza viene confrontata con il minimo, ma il verso dello scorrimento non è noto: una contropendenza regolare non viene riconosciuta;
- per gli incroci con fondazioni e muri controterra si usa un normale controllo di interferenze tra le categorie interrate e quelle strutturali;
- dopo uno scavallo di un tubo interrato va rifatto il controllo, per vedere se la profondità è ancora rispettata.

## Modelli condivisi e workset

In un modello condiviso modificare un elemento significa prenderlo in prestito dal modello centrale, e nessun altro può toccarlo fino alla sincronizzazione. Clash-MCP ne tiene conto.

- **Leggere non prende niente in prestito.** La ricerca, le esclusioni e lo spostamento provato non modificano il modello. La prova di spostamento è calcolata su una copia della geometria degli elementi.
- **Chi ha gli elementi.** Prima di proporre uno spostamento l'assistente vede i workset degli elementi, quali sono in prestito a un'altra persona e di quali il modello centrale ha una versione più recente.
- **Spostamento rifiutato in partenza.** Se anche un solo elemento è di un altro, o la copia locale è indietro rispetto al centrale, lo spostamento vero viene rifiutato senza disturbare nessuno, e l'assistente dice chi ha cosa o che serve sincronizzare.
- **Spostamento con prestito dichiarato.** Se gli elementi sono liberi, la finestra di conferma in Revit dice che verranno presi in prestito a nome di chi conferma. Solo dopo il sì il componente li chiede al modello centrale e li sposta. Se il centrale non li dà tutti, non viene spostato niente; quelli ottenuti restano in prestito fino alla sincronizzazione.
- **Workset come disciplina.** Ogni elemento porta il nome del suo workset. Le interferenze si possono raggruppare per coppia di workset e le regole possono usare il campo `workset`.

Il componente non sincronizza e non rilascia mai niente: lo fa la persona, come sempre.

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

Serve l'SDK .NET 10 o successivo. Il server gira su .NET 10, che Microsoft segue con gli aggiornamenti di sicurezza fino a novembre 2028; il nucleo si compila anche per .NET 8, per i Revit 2025 che usano ancora quello. Le prove usano xunit.v3.

```
dotnet build
dotnet test
```

A ogni modifica su GitHub le stesse prove vengono lanciate da sole (`.github/workflows/prove.yml`), insieme al controllo dei pacchetti con vulnerabilità note o non più seguiti. Il componente per Revit resta fuori, perché lì le librerie di Revit non ci sono.

## Riservatezza

I dati che l'assistente legge dal registro (nomi, parametri, note) vanno al servizio che lo fornisce. Prima di usarlo su un modello di commessa va verificato che il contratto lo permetta. Quali dati tiene Clash-MCP, dove, per quanto e cosa resta da fare allo studio è scritto in [PRIVACY.md](PRIVACY.md).

## Sicurezza

Come segnalare una vulnerabilità e come è fatto il programma dal punto di vista della sicurezza: [SECURITY.md](SECURITY.md).

Ogni compilazione scrive anche l'elenco dei componenti contenuti nel programma (SBOM, `sbom.cdx.json`, formato CycloneDX), con `strumenti/sbom.ps1` e senza programmi di terzi. Sta nell'estensione e nel pacchetto pronto; le prove su GitHub lo lasciano tra i risultati di ogni esecuzione.

## Licenza

MIT. Vedi [LICENSE](LICENSE). I componenti di terzi e le loro licenze sono in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt); l'estensione porta con sé anche la licenza e gli avvisi del motore .NET, nella cartella `licenze`.

Progetto indipendente, non affiliato ad Autodesk. Revit è un marchio di Autodesk, Inc., citato solo per indicare la compatibilità.
