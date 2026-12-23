# Rust Ferrite Port

[English](README.md) | **Italiano**

> **Progetti collegati, compatibili al 100% con Oxide e con Carbon per Ferrite:**
>
> - **[Rust All-in-One Pterodactyl Egg](https://github.com/scalbox/rust-all-in-one-ferrite-pterodactyl-egg)**:
>   un unico egg Pterodactyl per i server Rust classici e per Ferrite (ramo `new-engine`), con
>   Vanilla, Oxide e Carbon, e un'immagine Docker dedicata a Ferrite. Installa, aggiorna e ripara
>   da solo il server e il framework scelto, e su Ferrite tiene aggiornate le estensioni più usate
>   senza caricarle a mano.
> - **[Oxide.Ext.FerritePort](https://github.com/scalbox/Oxide.Ext.FerritePort)**: l'estensione da
>   installare sul server, con due DLL, `Oxide.Ext.FerritePort.dll` per Oxide e
>   `Carbon.Ext.FerritePort.dll` per Carbon, che applica le correzioni di questi script, con gli
>   stessi motori, mentre il server carica plugin ed estensioni. Basta copiare sul server i file
>   originali, così come sono: l'estensione li corregge in memoria, senza modificarli, e interviene
>   solo dove il correttore ufficiale di Ferrite (ModFix) non arriva.
>
> Gli script di questo progetto restano utili per convertire e controllare i file sul tuo PC prima
> di caricarli, e per i server su cui preferisci non aggiungere un'estensione.

Porta su **Ferrite**, il motore .NET 11 del server dedicato di Rust, i plugin (`.cs`) e le
estensioni (`.dll`) di Oxide e Carbon scritti per Rust basato su Unity.

- Ogni file viene corretto, verificato sugli assembly di Ferrite e di Oxide (i plugin anche su
  quelli di Carbon), e scritto in una cartella a parte, pronto da copiare sul server, con Oxide o
  con Carbon.
- Gli script funzionano su **Windows** e su **Linux**, con gli stessi parametri e gli stessi
  risultati.
- Tutto quello che serve agli script viene trovato nel sistema o scaricato al primo utilizzo,
  come copia portatile dentro la cartella del progetto. Su Linux, le poche librerie di sistema
  che mancano vengono installate con il gestore di pacchetti della distribuzione.

> **Stato:** Ferrite, Oxide e Carbon vengono aggiornati spesso, e gli script seguono i loro
> aggiornamenti (vedi `-UpdateSdk`).
> - **Oxide** per Ferrite: compatibile al 100%.
> - **Carbon** per Ferrite: compatibile al 100%, come Oxide.

> **Cerchiamo volontari!** Se hai un server Ferrite con Oxide o con Carbon e vuoi aiutare a
> provare plugin ed estensioni, o se programmi in C# o in PowerShell e vuoi contribuire allo
> sviluppo, contattami: apri una [issue](https://github.com/scalbox/rust-ferrite-port/issues) o
> scrivimi su Discord, **Scalbox**: <https://scalbox.com/discord>. Vedi [Contributi](#contributi).

## Plugin o estensioni che non funzionano

Se un plugin o un'estensione convertita continua a non compilarsi o a non funzionare, anche con
l'ultima versione degli script:

1. apri una [issue](https://github.com/scalbox/rust-ferrite-port/issues) su questo repository;
2. allega:
   - il comando che hai eseguito;
   - l'output dello script, salvato in un file (per esempio con `*> log.txt` in PowerShell o
     `| tee log.txt` su Linux: vedi [Colori nell'output](#colori-nelloutput));
   - l'errore che dà il server, dal log di Oxide o di Carbon;
   - la versione degli script, cioè la release che hai scaricato;
3. al posto del plugin o dell'estensione, metti il nome, la versione e il link alla pagina da cui
   l'hai scaricato.

**Non caricare mai nelle issue il plugin o l'estensione, né i suoi file convertiti**, soprattutto se
è a pagamento: una issue è pubblica, e il file appartiene al suo autore.

Se per le prove serve l'originale, te lo chiediamo noi in privato:

- se hai aperto una issue, ti contattiamo da lì per fartelo mandare in privato;
- se ci hai scritto su Discord, con un messaggio privato su Discord.

> **Il file viene usato solo per le prove e poi cancellato.**

Per domande, o se preferisci non aprire una issue, scrivi a **Scalbox** su Discord:
<https://scalbox.com/discord>.

Per capire da solo cosa succede, vedi [Leggere il riepilogo](#leggere-il-riepilogo) ed
[Errori frequenti sul server](#errori-frequenti-sul-server).

## Indice

- [Plugin o estensioni che non funzionano](#plugin-o-estensioni-che-non-funzionano)
- [Cosa fa](#cosa-fa)
- [Requisiti](#requisiti)
- [Come ottenere gli script](#come-ottenere-gli-script)
- [Avvio rapido](#avvio-rapido)
- [Struttura del progetto](#struttura-del-progetto)
- [Configurazione automatica](#configurazione-automatica)
  - [Pacchetti di sistema su Linux](#pacchetti-di-sistema-su-linux)
  - [Strumenti](#strumenti)
  - [SDK del server](#sdk-del-server)
  - [Usare invece un proprio server](#usare-invece-un-proprio-server)
- [Colori nell'output](#colori-nelloutput)
- [Convertire le estensioni](#convertire-le-estensioni)
- [Convertire i plugin](#convertire-i-plugin)
  - [Leggere il riepilogo](#leggere-il-riepilogo)
  - [A cosa serve -ExtensionDir](#a-cosa-serve--extensiondir)
- [Procedura completa](#procedura-completa)
  - [Tutto in cartelle a scelta](#tutto-in-cartelle-a-scelta)
  - [Convertire su un server Linux](#convertire-su-un-server-linux)
- [Errori frequenti sul server](#errori-frequenti-sul-server)
- [Parametri](#parametri)
- [Carbon](#carbon)
- [Limitazioni](#limitazioni)
- [Release](#release)
- [Supporto e contributi](#supporto-e-contributi)
  - [Un plugin o un'estensione non funziona o non si compila](#un-plugin-o-unestensione-non-funziona-o-non-si-compila)
  - [Domande e contatto privato](#domande-e-contatto-privato)
  - [Contributi](#contributi)
- [Codice di terzi](#codice-di-terzi)
- [Licenza](#licenza)
- [Crediti](#crediti)

## Cosa fa

Ferrite non ha `UnityEngine`. Riproduce l'API di Unity con gli stessi nomi di tipo nei namespace
`Ferrite.*`: `Ferrite.Vector3`, `Ferrite.GameObject`, `Ferrite.Networking.UnityWebRequest`, e
così via.

Quando Oxide o Carbon caricano un plugin su Ferrite, eseguono il correttore ufficiale di Ferrite
(ModFix), che trasforma i nomi di Unity in quelli di Ferrite, allo stesso modo su tutti e due:

| Nel plugin | Dopo ModFix |
|---|---|
| `using UnityEngine;` | `using UnityEngine; using Ferrite;` |
| `UnityEngine.Time.time` | `Ferrite.Time.time` |
| `using Object = UnityEngine.Object;` | `using Object = Ferrite.Object;` |

Per molti plugin basta. Un plugin che ha bisogno di altro non compila sul server, oppure compila
e poi dà errore mentre gira. I casi più comuni:

- **API con un'altra firma su Ferrite.** ModFix non le corregge:

  | Nel plugin | Su Ferrite |
  |---|---|
  | `UnityWebRequestTexture.GetTexture(url)` | `UnityWebRequestTexture.GetTexture(url, false)` |
  | `FindObjectsOfType(typeof(MyComponent))` | `FindObjectsOfType<MyComponent>()` |

- **ModFix rinuncia al file.** Su alcuni sorgenti si ferma con un errore interno, e il log del
  server dice `ModFix couldn't check this file, which is compiled as it is`: a parte il
  `using Ferrite;` aggiunto da Oxide e da Carbon, il plugin viene compilato senza nessuna
  correzione, quindi anche `UnityEngine.Time.time` resta com'è. La causa più comune è un commento
  di documentazione con un nome di Unity di tre parti o più, come
  `/// <see cref="UnityEngine.UI.Image"/>`, oppure con un nome di Unity tra i parametri di un
  metodo, come `/// <see cref="Paint(UnityEngine.Color)"/>`.

Questi script colmano il vuoto. Ognuno è disponibile come `.ps1` per Windows e come `.sh` per
Linux:

- **`Convert-PluginToFerrite`**, per i sorgenti dei plugin (`.cs`):
  - esegue ModFix, come fa il server, poi corregge quello che ModFix non sa fare;
  - compila il plugin su Ferrite come fanno Oxide e Carbon sul server, e parte dagli errori del
    compilatore stesso, quindi corregge anche i file a cui ModFix ha rinunciato;
  - corregge quello che compila ma fallirebbe quando il plugin gira: patch Harmony che Ferrite
    rifiuta, ricerche per reflection che non trovano niente;
  - ricostruisce dentro il plugin i tipi Unity che mancano a Ferrite;
  - segnala quello che resta.
- **`Convert-ExtensionToFerrite`**, per le estensioni compilate (`Oxide.Ext.*.dll`), che
  hanno lo stesso problema e non si caricano:
  - riscrive il binario con Mono.Cecil, così ogni riferimento a Unity punta al suo gemello Ferrite;
  - ricostruisce dentro l'estensione i form multipart di Unity, usati per inviare messaggi e file
    ai webhook Discord;
  - controlla che ogni riferimento si risolva;
  - evita quello che Carbon rifiuterebbe o scarterebbe al caricamento, così una sola DLL funziona
    su Oxide e su Carbon;
  - fa verificare il risultato al correttore di Ferrite;
  - lo carica per prova su .NET 11.

> Non copiare mai le DLL di Unity su un server Ferrite per far partire un'estensione: da quel
> momento nessun plugin compila più, con l'errore `'Vector3' is an ambiguous reference between
> 'Ferrite.Vector3' and 'UnityEngine.Vector3'`.

## Requisiti

- Uno dei seguenti sistemi:
  - **Windows** 10 o 11, x64;
  - **Linux** x86_64 con glibc e bash: Debian, Ubuntu, Fedora, RHEL e le sue derivate
    (Rocky, Alma), openSUSE, Arch, e le distribuzioni basate su queste.
- Una connessione internet al primo utilizzo.
- Circa 600 MB di spazio libero su disco per gli strumenti e l'SDK del server.
- Su Linux, solo la prima volta: root o `sudo`, se manca qualche libreria di sistema (vedi
  [Pacchetti di sistema su Linux](#pacchetti-di-sistema-su-linux)).

Non c'è niente da installare a mano:

- PowerShell 7 su .NET 11 e il runtime .NET 11 vengono usati se presenti, altrimenti vengono scaricati
  (vedi [Configurazione automatica](#configurazione-automatica));
- su Windows gli script si possono avviare anche da Windows PowerShell 5.1: si rilanciano da
  soli con il PowerShell giusto. Gli esempi di questo README usano `pwsh`, cioè PowerShell 7; se
  non ce l'hai, avvia lo script con
  `powershell -NoProfile -ExecutionPolicy Bypass -File .\Convert-PluginToFerrite.ps1 -Path ...`:
  lo script scarica PowerShell 7 e si rilancia da solo;
- su Linux i lanciatori `.sh` installano le librerie di sistema mancanti e PowerShell prima di
  partire.

## Come ottenere gli script

Scarica lo zip dell'ultima versione dalla pagina
[Releases](https://github.com/scalbox/rust-ferrite-port/releases) ed estrailo, oppure clona il
repository:

```powershell
git clone https://github.com/scalbox/rust-ferrite-port.git
```

Su **Windows**, i file di uno zip scaricato vengono segnati come provenienti da internet, e
PowerShell potrebbe rifiutarsi di eseguirli. Sbloccali una volta, dalla cartella estratta:

```powershell
Get-ChildItem -Recurse | Unblock-File
```

Su **Linux**, `unzip` mantiene eseguibili i lanciatori. Se hanno perso il permesso (dopo una
copia passata da Windows, per esempio), ridaglielo dalla cartella estratta:

```bash
chmod +x Convert-ExtensionToFerrite.sh Convert-PluginToFerrite.sh
```

Se puoi, tieni il progetto fuori dalle cartelle sincronizzate come Dropbox o OneDrive: la
cartella `porting` contiene alcune centinaia di MB di file scaricati.

## Avvio rapido

Dalla cartella del progetto, su **Windows**:

```powershell
# Prima le estensioni: i plugin che usano tipi delle estensioni vengono verificati su quelle convertite
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

# Poi i plugin
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ExtensionDir porting\ferrite-dll
```

Su **Linux**, lo stesso con i lanciatori `.sh`:

```bash
# Prima le estensioni: i plugin che usano tipi delle estensioni vengono verificati su quelle convertite
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions

# Poi i plugin
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -ExtensionDir porting/ferrite-dll
```

Il primo avvio scarica quello che manca (strumenti e SDK del server) e lo dice. I file
convertiti finiscono in `porting/ferrite-dll` e `porting/ferrite-plugins`, e sono gli stessi per
Oxide e per Carbon: dove copiarli sul server è spiegato in
[Procedura completa](#procedura-completa).

## Struttura del progetto

```
rust-ferrite-port/
├── Convert-PluginToFerrite.ps1     convertitore dei plugin, lanciatore per Windows
├── Convert-PluginToFerrite.sh      convertitore dei plugin, lanciatore per Linux
├── Convert-ExtensionToFerrite.ps1  convertitore delle estensioni, lanciatore per Windows
├── Convert-ExtensionToFerrite.sh   convertitore delle estensioni, lanciatore per Linux
├── common/                         quello che i due sistemi hanno in comune (da non avviare direttamente)
│   ├── Convert-PluginToFerrite.ps1     il convertitore dei plugin: parametri, guida, passi
│   ├── Convert-ExtensionToFerrite.ps1  il convertitore delle estensioni: parametri, guida, passi
│   ├── FerritePluginFixer.cs       motore C# del convertitore dei plugin (Roslyn)
│   ├── UnityToFerritePatcher.cs    motore C# del convertitore delle estensioni (Mono.Cecil)
│   ├── shims/                      i tipi Unity ricostruiti dentro i plugin, un .cs per gruppo,
│   │                               e shims.json, i nomi che fanno inserire ogni gruppo
│   ├── FerriteToolchain.ps1        trova o scarica pwsh, il runtime .NET, DepotDownloader
│   ├── FerriteSdk.ps1              scarica gli assembly del server, di Oxide e di Carbon
│   ├── FerriteModFixHost.ps1       carica il correttore ufficiale di Ferrite in un contesto isolato
│   └── FerriteModFixContext.cs     il contesto di caricamento che usa
├── win/
│   └── FerritePlatform.ps1         cosa scaricare e dove cercare su Windows
├── linux/
│   ├── FerritePlatform.ps1         cosa scaricare e dove cercare su Linux
│   └── bootstrap.sh                installa le librerie di sistema mancanti e pwsh
├── docs/
│   └── colors/                     i quadratini colorati della legenda di questo README
├── README.md                       la documentazione, in inglese
├── README.it.md                    la stessa documentazione, in italiano
├── LICENSE                         la licenza MIT
└── porting/                        creata al primo utilizzo, ignorata da git
    ├── ferrite-dll/                estensioni convertite (uscita predefinita)
    ├── ferrite-plugins/            plugin convertiti (uscita predefinita)
    ├── sdk/                        assembly del server, di Oxide e di Carbon scaricati
    └── tools/                      strumenti portatili scaricati
```

- Avvia i convertitori dai lanciatori nella cartella del progetto. I due lanciatori di un
  convertitore eseguono lo stesso script in `common`, con gli stessi parametri.
- Le cartelle `common`, `win` e `linux` devono restare accanto ai lanciatori.
- Non modificare a mano i file in `porting/ferrite-*`: la conversione successiva li sovrascrive.
  Modifica l'originale e riesegui lo script.

## Configurazione automatica

- Ogni script cerca quello che gli serve e scarica solo quello che manca, in `porting`.
- Nel sistema non viene installato niente, a parte le librerie di sistema di Linux descritte
  sotto.
- Per ripartire da zero, cancella la cartella `porting/tools` o `porting/sdk`.

### Pacchetti di sistema su Linux

PowerShell e .NET hanno bisogno di alcune librerie che la maggior parte delle distribuzioni ha,
ma che a un sistema minimo o a un container possono mancare. A ogni avvio, tranne che per
la guida, `linux/bootstrap.sh` controlla:

- i comandi `curl`, `tar` e `gzip`, e i certificati delle CA;
- le librerie ICU, OpenSSL (3 o 1.1), zlib, libstdc++ e libgcc.

Se manca qualcosa, lo installa con il gestore di pacchetti che trova: `apt-get` (Debian,
Ubuntu), `dnf` o `yum` (Fedora, RHEL, Rocky, Alma), `zypper` (openSUSE) o `pacman` (Arch).

- Esegue il gestore di pacchetti direttamente se gira come root, altrimenti tramite `sudo`, che può
  chiederti la password.
- Quando non manca niente non installa niente e non richiede privilegi.
- Se ICU non si può installare, .NET funziona senza, in modalità di globalizzazione invariante: ai
  convertitori non serve.
- Alpine e gli altri sistemi basati su musl non sono supportati: DepotDownloader non ha una
  build per loro.

### Strumenti

| Strumento | Perché | Cercato in | Se manca |
|---|---|---|---|
| **PowerShell 7 su .NET 11** | gli script caricano gli assembly di Ferrite, compilati per `net11.0` | l'host corrente, `pwsh` nel sistema, `porting/tools/<sistema>/pwsh` | archivio ufficiale di PowerShell (7.7 o successivo) da GitHub, con controllo SHA-256 quando GitHub pubblica l'hash: lo `.zip` su Windows, il `.tar.gz` su Linux |
| **Runtime .NET 11** | i suoi assembly sono i riferimenti alla libreria di base per compilare | `DOTNET_ROOT`; `Program Files\dotnet` su Windows; `/usr/share/dotnet`, `/usr/lib/dotnet`, `/usr/lib64/dotnet`, `/opt/dotnet`, `~/.dotnet` su Linux; poi `porting/tools/<sistema>/dotnet` | archivio ufficiale Microsoft, con controllo SHA-512 |
| **DepotDownloader** | scarica da Steam solo le DLL del server, non tutto il server | `porting/tools/<sistema>/depotdownloader` | ultima release da GitHub, per Windows o per Linux, con controllo SHA-256 quando GitHub pubblica l'hash (oggi per DepotDownloader non lo fa, e lo script lo dice) |

`<sistema>` è `win-x64` su Windows e `linux-x64` su Linux. Ogni strumento è compilato per un
solo sistema, quindi ogni sistema tiene i suoi: Windows e Linux possono lavorare sulla stessa cartella
del progetto (Linux in WSL sul disco di Windows, un dual boot, una cartella di rete) senza
sostituirsi gli strumenti a vicenda.

### SDK del server

I convertitori compilano e verificano sugli assembly veri del server. Vengono scaricati in
`porting/sdk`, allo stesso modo su Windows e su Linux:

| SDK | Contenuto | Origine | Dimensione | Usato da |
|---|---|---|---|---|
| `oxide-ferrite-linux` | le DLL di `bin` dal ramo `new-engine` del server dedicato di Rust | Steam (app 258550), anonimo | ~70 MB | entrambi gli script |
| | la build di Oxide per Ferrite, estratta sopra | `downloads.oxidemod.com` (nessun hash pubblicato) | ~6 MB | entrambi gli script |
| `carbon-ferrite-linux` | le stesse DLL di `bin`, come le distribuisce Steam | Steam (app 258550), anonimo | ~70 MB | solo lo script dei plugin |
| | la build di Carbon per Ferrite (la sua cartella `carbon`) | release GitHub di Carbon, con controllo SHA-256 quando GitHub pubblica l'hash | ~35 MB | solo lo script dei plugin |
| `oxide-unity-linux` | le DLL di `RustDedicated_Data/Managed` dal ramo `public` | Steam (app 258550), anonimo | ~90 MB | solo lo script delle estensioni |
| | la build di Oxide per Unity (ramo `release`), estratta sopra | `downloads.oxidemod.com` (nessun hash pubblicato) | ~13 MB | solo lo script delle estensioni |

- **Perché due copie di `bin`:** il pacchetto di Oxide sostituisce alcune DLL di `bin` con le
  sue (`Assembly-CSharp` con gli hook di Oxide, per esempio), mentre Carbon lavora su quelle
  originali. Ogni SDK ha la copia che il suo framework si aspetta.
- **Perché Oxide per Unity sta nell'SDK Unity:** un'estensione compilata per Unity cita anche
  tipi di Oxide per Unity, come i suoi convertitori Newtonsoft. Senza di essi lo script non può
  sapere cosa siano quei tipi, e li lascia irrisolti. Un SDK scaricato senza Oxide per Unity lo riceve
  all'avvio successivo.
- **Altri strumenti inclusi:** Roslyn, il correttore di Ferrite (`Ferrite.Mods.Fix.dll`),
  Mono.Cecil e `Oxide.Publicize` arrivano tutti con questi download.
- **Aggiornamenti:** un SDK già presente viene usato così com'è. Rust, Oxide e Carbon cambiano
  spesso: aggiungi `-UpdateSdk` per aggiornarlo. Steam allora invia solo i file cambiati, e Oxide e
  Carbon vengono scaricati di nuovo. **Se arrivi dalla v1.2.4 o da una precedente, usalo una
  volta:** quelle versioni scaricavano Carbon da una release che non esiste più.
- **Le versioni precedenti** chiamavano le cartelle `ferrite-linux` (o `ferrite-windows`) e
  `unity-linux`: gli script le rinominano, senza scaricarle di nuovo.
- **Solo Oxide:** con `-SkipCarbon` lo script dei plugin non scarica l'SDK di Carbon.

Su **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -UpdateSdk
```

Su **Linux**:

```bash
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -UpdateSdk
```

Lo script dei plugin segue `-ServerPlatform`, il sistema del server e non quello su cui gira lo
script: con `-ServerPlatform Windows` usa invece gli SDK `oxide-ferrite-windows` e
`carbon-ferrite-windows`.

### Usare invece un proprio server

Per verificare su un server installato invece che sull'SDK scaricato, indica il server agli
script. Per quello che fornisci tu non viene scaricato niente.

Su **Windows**:

```powershell
# Le estensioni: un server Ferrite con Oxide installato (la cartella che contiene bin e oxide),
# e la cartella Managed di un server Rust basato su Unity con Oxide installato
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -FerriteRoot D:\Server -UnityManaged D:\UnityServer\RustDedicated_Data\Managed

# I plugin: basta il server Ferrite
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -FerriteRoot D:\Server
```

Su **Linux**, per un server installato sulla stessa macchina:

```bash
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions -FerriteRoot /home/rust/server -UnityManaged /home/rust/unity-server/RustDedicated_Data/Managed
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -FerriteRoot /home/rust/server
```

`-FerriteRoot` indica un server Ferrite con **Oxide** installato. Per **Carbon** lo script dei
plugin verifica sull'SDK di Carbon scaricato in `porting/sdk` (`carbon-ferrite-linux`, o
`carbon-ferrite-windows` con `-ServerPlatform Windows`), anche quando `-FerriteRoot` punta a un
server Oxide: i file convertiti sono gli stessi per entrambi.

## Colori nell'output

I due convertitori usano gli stessi colori, ognuno con un solo significato:

| Colore | Significato | Esempi |
|---|---|---|
| ![](docs/colors/cyan.svg) Ciano | inizia un file, un passo o un gruppo di segnalazioni di ModFix | `=== MyPlugin.cs`, `Downloading ...`, `Relaunching with ...`, `fixed by the script: 3,` |
| ![](docs/colors/green.svg) Verde | tutto a posto, niente da fare | `Compiles on Ferrite (Oxide, Carbon).`, `nothing to do`, `Written: ...`, `Loading on .NET 11 succeeded.` |
| ![](docs/colors/yellow.svg) Giallo | da controllare a mano | `check these by hand`, `[APPROXIMATION]`, `Warning: ...`, una `Note:` su quello che lo script non ha potuto correggere, `Compiles on Ferrite with Oxide, not with Carbon.` |
| ![](docs/colors/red.svg) Rosso | un errore: il file non funziona, o lo script si è fermato | `Remaining errors (N):`, `Errors on Carbon only (N):`, `Unresolved references on Ferrite`, `Not found: ...` |
| ![](docs/colors/gray.svg) Grigio | un dettaglio | una correzione dello script, una `Note:` su quello che ha fatto, la regola e le righe di una segnalazione di ModFix |
| ![](docs/colors/darkgray.svg) Grigio scuro | un dettaglio secondario | il testo prima (`-`) e dopo (`+`) una correzione, `ModFix said: ...`, `Requires ...` |
| ![](docs/colors/darkcyan.svg) Ciano scuro | un link | la guida di migrazione di Facepunch |

Un plugin o un'estensione senza niente di giallo o di rosso non richiede niente da parte tua. I
colori si vedono solo nel terminale: l'output salvato in un file (`*> log.txt`, `Start-Transcript`,
`| tee log.txt`) non ne ha, tranne, su Linux, le righe che il lanciatore `.sh` stampa prima di
avviare PowerShell. Quindi cerca nel file le parole della colonna Esempi, come
`check these by hand`, `[APPROXIMATION]` o `Remaining errors`.

## Convertire le estensioni

Su **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions
```

Su **Linux**:

```bash
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions
```

Prende ogni `Oxide.Ext.*.dll` della cartella (non delle sottocartelle) e lo scrive, con lo
stesso nome, in `porting/ferrite-dll`. Per ogni DLL lo script:

1. Porta al livello principale i tipi che un offuscatore ha annidato dentro `<Module>`: Mono li
   accetta, .NET 11 rifiuta tutto il file.
2. Fa puntare ogni riferimento a Unity al tipo Ferrite equivalente. I tipi Unity senza un
   gemello Ferrite diventano `System.Object`, e le chiamate che li usano non fanno più niente.

   L'eccezione sono i form multipart di Unity. Ferrite non li ha, quindi lo script ricostruisce
   dentro l'estensione `IMultipartFormSection`, `MultipartFormDataSection`,
   `MultipartFormFileSection` e i metodi di `UnityWebRequest` che li ricevono, con lo stesso
   corpo della richiesta di Unity: un'estensione che li usa per inviare messaggi o file a un
   webhook Discord continua a farlo. I campi binari di `WWWForm` (`AddBinaryData`) non vengono
   ricostruiti nelle estensioni: una DLL che li usa viene segnalata con riferimenti irrisolti.
3. Corregge gli altri riferimenti che hanno cambiato posto o non esistono più:
   - i tipi della libreria di .NET che su .NET 11 stanno in un assembly diverso da quello di Mono;
   - gli operatori di conversione, come quelli di `float2` e `float3`, chiamati sul tipo che li
     dichiara in Ferrite;
   - i tipi Unity citati negli attributi;
   - i convertitori JSON che ha solo Oxide per Unity, come `HashSetConverter`: vengono tolti,
     perché il Newtonsoft di Ferrite gestisce quei tipi da sé;
   - le versioni dei riferimenti a Oxide e al gioco, allineate a quelle del server.
4. Segue i cambi del gioco stesso su Ferrite. `EncryptedValue<T>` non esiste più e i valori che
   conteneva sono semplici: `BasePlayer.userID` è un `ulong`. Una lettura di `userID` come
   `EncryptedValue<ulong>` legge l'`ulong`, e spariscono i `Get()` e gli operatori di conversione
   che passavano dall'uno all'altro. Le proprietà diventate campi, come `BasePlayer.eyes` e
   `BaseNetworkable.prefabID`, vengono lette e scritte come campi. Succede solo quando il server
   non ha più il membro vecchio: con una build precedente la DLL resta com'era.
5. Controlla che ogni riferimento a tipi e membri ancora presente si risolva su Ferrite, Oxide e
   .NET 11.
   Su Carbon i riferimenti a Oxide li traduce Carbon stesso nei suoi, quando carica l'estensione.
   Due cose vengono solo elencate in giallo, da controllare a mano: le stringhe che citano Unity,
   che l'estensione potrebbe usare per cercare un tipo per nome, e le DLL incorporate
   nell'estensione, che non vengono convertite.
6. Aggiunge `IgnoresAccessChecksTo` dove l'estensione usa membri non pubblici del gioco: era
   compilata su un Assembly-CSharp reso pubblico, e .NET 11 applica le regole di accesso.
7. Rende pubblici gli override dell'estensione sui membri protetti del gioco. Carbon rende
   pubblici quei membri all'avvio del server, e rifiuta un tipo il cui override resta protetto
   (`Derived method ... cannot reduce access`). Un override può essere più pubblico del membro
   di base, quindi la stessa DLL si carica anche su Oxide.
8. Sposta in un overload i valori predefiniti degli enum di .NET, come
   `StringComparison comparison = StringComparison.OrdinalIgnoreCase`. Carbon riscrive ogni
   estensione quando la carica, senza cercare nella cartella di .NET, e si ferma su un valore
   predefinito del genere (`Failed to resolve System.StringComparison`). Il parametro perde il valore predefinito,
   e un overload senza quel parametro chiama il metodo con lo stesso valore: un plugin che non
   passa l'argomento chiama l'overload, su Oxide e su Carbon. Una chiamata che salta il
   parametro indicandone uno successivo per nome, come `AddGroups("x", search: ...)`, viene
   completata dallo script dei plugin con lo stesso valore
   (`comparison: StringComparison.OrdinalIgnoreCase`), che lo script delle estensioni lascia sul
   parametro. Per un metodo di un'estensione:

   ```csharp
   // Prima: Carbon non riesce a riscrivere il valore predefinito di comparison
   public void AddGroups(string filter = null, StringComparison comparison = StringComparison.OrdinalIgnoreCase,
                         AutoCompleteSearchMode search = AutoCompleteSearchMode.StartsWith)

   // Dopo: lo stesso metodo, con comparison obbligatorio e il vecchio valore conservato come contrassegno
   public void AddGroups(string filter = null, [DefaultParameterValue(5)] StringComparison comparison,
                         AutoCompleteSearchMode search = AutoCompleteSearchMode.StartsWith)

   // Aggiunto: un overload per ogni chiamata che si ferma prima di comparison, con lo stesso valore
   public void AddGroups() { AddGroups(null, StringComparison.OrdinalIgnoreCase, AutoCompleteSearchMode.StartsWith); }
   public void AddGroups(string filter) { AddGroups(filter, StringComparison.OrdinalIgnoreCase, AutoCompleteSearchMode.StartsWith); }
   ```

   I plugin lo chiamano come prima: `AddGroups()` e `AddGroups("x")` arrivano agli overload,
   `AddGroups("x", StringComparison.Ordinal)` al metodo stesso, sempre con gli stessi valori. Il
   corpo del metodo e il resto dell'estensione non cambiano.

   I metodi virtuali, astratti o generici, con `params`, o con altri valori predefiniti che non si
   possono scrivere come codice, restano come sono e vengono elencati in giallo: Carbon continua a
   rifiutare quell'estensione.
9. Sposta su `CSPlugin` le chiamate a `AddCovalenceCommand` e `AddUniversalCommand` fatte da una
   classe che deriva da `CSPlugin`. Alcune build di Carbon hanno questi metodi in `RustPlugin`, non
   in `Plugin` (`Method not found: ... Plugin.AddCovalenceCommand`), e traducono `CSPlugin` in
   `RustPlugin`; su Oxide la chiamata li trova in `Plugin`, la classe base di `CSPlugin`.
10. Toglie le voci di override esplicite che citano `HandleAddedToManager` o
    `HandleRemovedFromManager` di `Plugin`, `CSPlugin` o `CSharpPlugin`. Carbon ha questi metodi
    solo in `RustPlugin`, e .NET 11 rifiuta l'intera estensione
    (`Method not found: ... CSPlugin.HandleAddedToManager`). Il metodo fa comunque l'override per
    nome, quindi su Oxide non cambia niente.
11. Aggiunge i gestori agli eventi di Oxide, come `Plugin.OnRemovedFromManager`, con un metodo di
    supporto che non cita il tipo dell'evento, che Carbon non riesce a caricare
    (``Could not load type 'Oxide.Core.Event`2'``). Gli altri usi dei tipi degli eventi restano come
    sono e vengono elencati in giallo.
12. Registra le librerie dell'estensione (`ExtensionManager.RegisterLibrary`) con un metodo di
    supporto. Carbon scarta quelle chiamate, e un plugin che chiede la libreria con `GetLibrary`
    riceve un oggetto vuoto (`Object reference not set to an instance of an object`). Su Oxide il
    metodo chiama `RegisterLibrary`; su Carbon mette la libreria dove `GetLibrary` la cerca.
13. Fa controllare il risultato al correttore ufficiale di Ferrite (`ModFix.FixAssembly`), la
    stessa chiamata che fanno Oxide e Carbon quando caricano un'estensione.
14. La carica davvero su .NET 11, per scoprire gli errori che emergono solo al caricamento.

Alla fine lo script stampa una tabella, una riga per estensione, e poi due tempi, in hh:mm:ss:

```
Extension                      Outcome Ferrite        Loading   Degraded
---------                      ------- -------        -------   --------
Oxide.Ext.MyExtension.dll      written accepted as is succeeded        0
Oxide.Ext.MyOtherExtension.dll written accepted as is succeeded        3

Conversion time: 00:00:04
Total time:      00:00:31 (setup, downloads and conversion)
```

- **Outcome**: `written` quando la DLL convertita è stata scritta, `written, unresolved left`
  quando `-AllowUnresolved` l'ha scritta con riferimenti ancora irrisolti, `not written` quando
  i riferimenti irrisolti l'hanno fermata, `cannot convert` in caso di errori. Con
  `-VerifyOnly`: `ready` o `not ready`.
- **Ferrite**: il verdetto del correttore di Ferrite, il controllo che fanno Oxide e Carbon
  quando caricano l'estensione: `accepted as is`, `fixed at load` (cambierebbe ancora qualcosa),
  `refused` (il server non la caricherà), `not checked`.
- **Loading**: se il caricamento su .NET 11 è `succeeded` o `failed`; `not tried` quando non è
  stato scritto niente da caricare.
- **Degraded**: le chiamate che non hanno un equivalente su Ferrite e non fanno più niente: il
  resto dell'estensione funziona, quelle funzioni no.
- `Conversion time`: il tempo speso sulle DLL, dalla prima all'ultima. Con `-VerifyOnly`
  diventa `Verification time`.
- `Total time`: l'intera esecuzione. Conta anche la preparazione che precede le DLL: trovare o
  scaricare gli strumenti e l'SDK, caricare Mono.Cecil e il correttore di Ferrite. Su Linux
  parte dal lanciatore `.sh`, quindi conta anche l'installazione dei pacchetti di sistema
  mancanti.

Nessuno dei due tempi viene stampato quando lo script si ferma prima di lavorare sulle DLL: con
la guida, con un parametro sbagliato, o con un `-Path` che non contiene nessuna DLL da convertire.

Altri esempi, su **Windows**:

```powershell
# Tutte le estensioni di una cartella, scritte in un'altra cartella
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -OutputPath D:\Patch

# Più cartelle insieme, separate da virgole
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions,D:\MoreExtensions

# Una sola estensione, in un file a scelta
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions\Oxide.Ext.MyExtension.dll -OutputPath D:\Patch\Oxide.Ext.MyExtension.dll

# Ricontrolla le DLL convertite, senza scrivere niente
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path porting\ferrite-dll -VerifyOnly

# Scrivi l'estensione anche se restano riferimenti irrisolti: il codice che li usa fallisce quando viene eseguito
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions\Oxide.Ext.MyExtension.dll -AllowUnresolved

# Le estensioni Unity rimaste su un server Ferrite installato, verificate su quel server
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Server\oxide\.oxide -FerriteRoot D:\Server -OutputPath D:\Patch
```

Lo stesso su **Linux**:

```bash
# Tutte le estensioni di una cartella, scritte in un'altra cartella
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions -OutputPath /home/rust/patch

# Più cartelle insieme, separate da virgole
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions,/home/rust/more-extensions

# Una sola estensione, in un file a scelta
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions/Oxide.Ext.MyExtension.dll -OutputPath /home/rust/patch/Oxide.Ext.MyExtension.dll

# Ricontrolla le DLL convertite, senza scrivere niente
./Convert-ExtensionToFerrite.sh -Path porting/ferrite-dll -VerifyOnly

# Scrivi l'estensione anche se restano riferimenti irrisolti: il codice che li usa fallisce quando viene eseguito
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions/Oxide.Ext.MyExtension.dll -AllowUnresolved

# Le estensioni Unity rimaste su un server Ferrite installato, verificate su quel server
./Convert-ExtensionToFerrite.sh -Path /home/rust/server/oxide/.oxide -FerriteRoot /home/rust/server -OutputPath /home/rust/patch
```

## Convertire i plugin

Su **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs
```

Su **Linux**:

```bash
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs
```

Scrive `porting/ferrite-plugins/MyPlugin.cs`. Per ogni plugin lo script:

1. Aggiunge `using Ferrite;` accanto a `using UnityEngine;`, come fanno Oxide e Carbon sul
   server, ma all'inizio della riga (`using Ferrite; using UnityEngine;`): così né Oxide né
   Carbon lo aggiungono una seconda volta.
2. Esegue il correttore ufficiale di Ferrite (`ModFix.FixSource`), che riscrive i nomi
   `UnityEngine.*` qualificati in `Ferrite.*`. Prima lo script fa lo stesso nei commenti di
   documentazione: `/// <see cref="UnityEngine.UI.Image"/>` diventa
   `/// <see cref="Ferrite.UI.Image"/>`. Su nomi come questo il correttore si ferma con un errore
   (vedi [Cosa fa](#cosa-fa)), e lascia l'intero file senza correzioni.
3. Compila il plugin su Ferrite e Oxide, con i riferimenti resi pubblici esattamente come fa
   Oxide sul server e gli stessi simboli di compilazione (`OXIDE`, `RUST`, `FERRITE`, ...).
4. Corregge le patch Harmony che Harmony 3, la versione inclusa in Ferrite, rifiuta al
   caricamento anche se il compilatore non vede niente di sbagliato.
   - *Il caso:* un parametro `__instance` di una classe non correlata a quella patchata, come
     `ScientistNPC __instance` in una patch di `TunnelDweller`. Harmony 2 su Unity lo accettava.
   - *La correzione:* il tipo del parametro diventa la classe patchata.
5. Corregge le ricerche per reflection che su Ferrite non trovano niente perché lì il membro non
   è più pubblico.
   - *Il caso:* `typeof(NPCAutoTurret).GetMethod("Ignore", BindingFlags.Public | BindingFlags.Instance)`
     compila, perché i riferimenti sono resi pubblici, ma in esecuzione restituisce `null`, e
     Harmony si ferma con `Null method for ...`.
   - *La correzione:* lo script aggiunge `| BindingFlags.NonPublic`, ma solo quando i flag del
     plugin non trovano niente nel vero assembly di Ferrite e con `NonPublic` corrisponde
     esattamente un membro. Così una chiamata che funziona non cambia mai, e non viene scelto
     per sbaglio un overload.
   - *Gli altri casi* (due candidati, nessuno, nessun argomento con i flag) vengono solo segnalati.
6. Fa puntare le righe `// Reference: Unity.Mathematics` e `// Reference: Unity.Burst`
   all'assembly Ferrite che contiene lo stesso namespace (`Ferrite.Mathematics`,
   `Ferrite.Jobs`). Quelle DLL su Ferrite non esistono: con quelle righe Oxide non compila il
   plugin, mentre Carbon le salta e lo compila senza quelle DLL.
7. Corregge gli errori che riconosce, guardando il tipo reale di ogni simbolo:

   | Nel plugin | Nel plugin convertito |
   |---|---|
   | `UnityEngine.X` lasciato dal correttore di Ferrite | `Ferrite.X` |
   | `UnityWebRequestTexture.GetTexture(url)` | `GetTexture(url, false)` |
   | `UnityWebRequest.Post(url, dictionary)` | `Post` con un `WWWForm` che ha gli stessi campi |
   | `UnityWebRequest.Post` con un form multipart, `WWWForm` con `AddBinaryData` | `FerriteMultipartForm`, ricostruito nel plugin, che invia gli stessi campi e gli stessi file |
   | `FindObjectsOfType(typeof(T))` | `FindObjectsOfType<T>()` |
   | `GetComponent("Name")` | una ricerca per nome tra i componenti dell'oggetto |
   | `ScriptableObject.CreateInstance("T")` | `CreateInstance(typeof(T))` |
   | `Random.ColorHSV(...)` con meno di 8 argomenti | tutti gli 8, con i valori predefiniti di Unity |
   | `Vector3.fwd` | `Vector3.forward` |
   | `Matrix4x4.LookAt(from, to, up)` | la stessa matrice, costruita con `Matrix4x4.TRS` |
   | le query di `PhysicsScene`, come `Raycast` | le stesse query di `Physics` |
   | `body.automaticInertiaTensor = v` | `if (v) body.ResetInertiaTensor()` |
   | `body.maxLinearVelocity`, `joint.xDrive`, `yDrive`, `zDrive` | componenti ricostruiti nel plugin (vedi *Limitazioni*) |
   | `FileStorage.server.Store(...)` | `StoreByCrc(...)`, dove esiste |
   | `string.Join(...)`, ambiguo su .NET 11 | la stessa chiamata, con il tipo dell'elenco scritto per esteso |
   | `out string x`, dove il parametro ha un altro tipo | `out var x` |
   | un override `protected` di un membro che il server rende pubblico | un override `public` |
   | `player.userID.Get()`, `EncryptedValue<ulong>`, dove non compilano più | `(ulong)player.userID`, `ulong`: Ferrite non ha più `EncryptedValue` |
   | una chiamata che salta un parametro il cui valore predefinito è stato spostato in un overload dallo script delle estensioni | la stessa chiamata, con quel valore scritto per esteso |

8. Ricostruisce dentro il plugin i tipi che Ferrite non ha affatto (i loro sorgenti sono in
   `common/shims`):
   - le sezioni dei form multipart e `DownloadHandlerScript`;
   - `NavMeshObstacle`;
   - la parte di `System.Drawing` usata dai plugin e contenuta in `System.Drawing.Common`:
     `Bitmap`, `Graphics`, `ImageFormat`, ... `Color`, `Point`, `Rectangle` e `Size` fanno parte
     di .NET e restano quelli originali. Accanto a `using System.Drawing;` lo script scrive che
     vanno usati i tipi ricostruiti (`using Bitmap = global::FerriteShimsMyPlugin.Bitmap;`),
     perché Carbon passa ai plugin anche quelli originali (vedi [Carbon](#carbon)). Il testo
     (`DrawString`, `Font`) e le linee (`Pen`) non vengono ricostruiti: un plugin che li disegna
     mantiene i suoi errori;
   - componenti che sostituiscono `Rigidbody.maxLinearVelocity` e le spinte lineari di
     `ConfigurableJoint` (vedi *Limitazioni*).
9. Ricompila, finché resta qualcosa che sa correggere.
10. Scrive `// Reference: JetBrains.Annotations` nei plugin che usano gli attributi di JetBrains
    (`[UsedImplicitly]`, `[CanBeNull]`, ...). Su Unity arrivavano con il gioco. Su Ferrite, Oxide
    e la build attuale di Carbon passano la DLL a ogni plugin; le build precedenti di Carbon la
    passano solo ai plugin che la chiedono con quella riga. La riga va su una riga vuota
    dell'intestazione, così nessun'altra si sposta; se non ce n'è, va dopo l'ultima riga
    dell'originale.
11. Compila il risultato ancora una volta come fa Carbon per Ferrite (vedi [Carbon](#carbon)).
    Dove a Carbon manca un'API di Oxide, o ce l'ha con un'altra firma, lo script riscrive la riga
    in codice che vada bene per entrambi. Corregge solo quello che non compila sul Carbon presente
    nell'SDK. Le ultime tre voci qui sotto servono solo con una build precedente di Carbon: quella
    attuale ha già `Get()`, `EncryptedValue<T>`, `IsSteamId()` e `[OnlinePlayers]`, e lo script li
    lascia come sono.
    - un metodo di Oxide passato come delegato, come `AddToGroup = permission.AddUserGroup;`,
      diventa una lambda,
      `(ferriteArg0, ferriteArg1) => permission.AddUserGroup(ferriteArg0, ferriteArg1)`;
    - `Interface.Oxide.PluginLoaded(p)` diventa `(p != null && p.IsLoaded)`;
    - `library.GetFunction("Name")` diventa `library.GetType().GetMethod("Name")`,
      un'approssimazione;
    - `player.userID.Get()` diventa `(ulong)player.userID`, ed `EncryptedValue<T>` diventa `T`:
      Oxide aggiunge un `Get()` a `ulong` e ricrea `EncryptedValue<T>` per i plugin scritti
      prima, le build precedenti di Carbon no. Anche gli altri `Get()` che Oxide mantiene e che
      restituiscono l'oggetto stesso, come `serverEntities.entityList.Get()`, vengono tolti. Un
      metodo con un parametro `EncryptedValue<T>`, che ha accanto lo stesso metodo per `T`, viene
      commentato riga per riga: altrimenti diventerebbero due metodi identici;
    - `x.IsSteamId()` diventa `FerriteSteamId.IsSteamId(x)`: è lo stesso controllo, ricostruito
      in fondo al plugin. Le build precedenti di Carbon hanno ancora un `IsSteamId` per
      `EncryptedValue<ulong>`, che il gioco non ha più, e per colpa di quello ogni chiamata a
      `IsSteamId()` fallisce (`CS7069`);
    - un campo marcato `[OnlinePlayers]`, che Oxide riempie con i giocatori online e che le build
      precedenti di Carbon non conoscono: lo script ricostruisce l'attributo e aggiunge, solo per
      Carbon, gli hook che riempiono il campo come fa Oxide (vedi [Carbon](#carbon)).
12. Scrive il file ed elenca gli errori rimasti, per Oxide e per Carbon, che vanno guardati a
    mano.

Il file convertito mantiene **le righe dell'originale ai loro numeri originali**:

- i numeri di riga negli errori del server corrispondono al sorgente;
- ogni correzione resta sulla riga che corregge;
- quello che lo script aggiunge come righe intere va dopo l'ultima riga dell'originale,
  formattato, sotto un commento che segna dove l'originale finisce: i tipi ricostruiti (form
  multipart, `DownloadHandlerScript`, `NavMeshObstacle`, `System.Drawing`,
  `FerriteMaxLinearVelocity`, `FerriteLinearDrive`, `OnlinePlayersAttribute`,
  `FerriteSteamId`), per Carbon gli hook che riempiono i campi `[OnlinePlayers]`, e la riga
  `// Reference: JetBrains.Annotations` quando l'intestazione non ha una riga vuota per
  ospitarla;
- lo script lo controlla e avvisa se non è così.

Altri esempi, su **Windows**:

```powershell
# Più plugin insieme, separati da virgole
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs,D:\Plugins\MyOtherPlugin.cs

# Tutti i plugin di una cartella, non delle sottocartelle
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins

# Tutti i plugin di una cartella e delle sottocartelle
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -Recurse

# Tutti i plugin di una cartella, scritti in un'altra cartella
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -OutputPath D:\Ferrite\plugins

# Un plugin che ne richiede un altro ('// Requires: MyLibrary'): -With dice dove trovarlo.
# Serve solo per la verifica; il plugin richiesto non viene scritto
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -With D:\Plugins\Libraries\MyLibrary.cs

# Un plugin che usa i tipi di un'estensione (per esempio un'interfaccia utente fornita dall'estensione)
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -ExtensionDir porting\ferrite-dll

# Un plugin con '// Reference: MyLibrary': -Reference indica la DLL su cui compilare
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -Reference D:\Libraries\MyLibrary.dll

# Plugin per un server che gira su Windows (al primo utilizzo vengono scaricati gli SDK per Windows)
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ServerPlatform Windows

# Solo le correzioni di questo script, senza il correttore ufficiale di Ferrite
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -NoModFix

# Solo per Oxide: nessuna verifica su Carbon, e nessun SDK di Carbon da scaricare
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -SkipCarbon
```

Lo stesso su **Linux**:

```bash
# Più plugin insieme, separati da virgole
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs,/home/rust/plugins/MyOtherPlugin.cs

# Tutti i plugin di una cartella, non delle sottocartelle
./Convert-PluginToFerrite.sh -Path /home/rust/plugins

# Tutti i plugin di una cartella e delle sottocartelle
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -Recurse

# Tutti i plugin di una cartella, scritti in un'altra cartella
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -OutputPath /home/rust/ferrite/plugins

# Un plugin che ne richiede un altro ('// Requires: MyLibrary')
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -With /home/rust/plugins/libraries/MyLibrary.cs

# Un plugin che usa i tipi di un'estensione
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -ExtensionDir porting/ferrite-dll

# Un plugin con '// Reference: MyLibrary'
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -Reference /home/rust/libraries/MyLibrary.dll

# Plugin per un server che gira su Windows
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -ServerPlatform Windows

# Solo le correzioni di questo script, senza il correttore ufficiale di Ferrite
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -NoModFix

# Solo per Oxide: nessuna verifica su Carbon, e nessun SDK di Carbon da scaricare
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -SkipCarbon
```

### Leggere il riepilogo

Alla fine lo script stampa una tabella, una riga per plugin, e poi due tempi, in hh:mm:ss:

```
Plugin           Fixes ModFix                              Approximate Errors Carbon errors
------           ----- ------                              ----------- ------ -------------
MyPlugin.cs          0                                               0      0             0
MyOtherPlugin.cs     7 FER2002 x2, FER2003 x2, FER2004 x11           3      0             0
MyThirdPlugin.cs    12                                               0      2             2

Conversion time: 00:00:58
Total time:      00:01:20 (setup, downloads and conversion)
```

- `Conversion time`: il tempo speso sui plugin, dal primo all'ultimo.
- `Total time`: l'intera esecuzione. Conta anche la preparazione che precede i plugin: trovare
  o scaricare gli strumenti e l'SDK, rendere pubblici i riferimenti, caricare il correttore di
  Ferrite. Su Linux parte dal lanciatore `.sh`, quindi conta anche l'installazione dei pacchetti
  di sistema mancanti.

Nessuno dei due tempi viene stampato quando lo script si ferma prima di lavorare sui plugin: con
la guida, con un parametro sbagliato, o con un `-Path` che non contiene nessun plugin da
convertire.

**Chi modifica cosa.** Le parti in gioco sono tre, e solo due modificano il codice:

- **Ferrite**, il server dedicato di Rust su .NET 11, di Facepunch: **non modifica i plugin.**
  - Fornisce solo **ModFix**, il suo correttore ufficiale per il codice scritto per Unity
    (`bin/Ferrite.Mods.Fix.dll`), come libreria che altri chiamano.
  - Il server non lo esegue mai di sua iniziativa sui plugin.
- **Oxide o Carbon**, il framework dei plugin che gira sul server: **modifica i plugin a ogni
  caricamento.**
  - Chiama il ModFix di Ferrite, che fa le stesse correzioni su Oxide e su Carbon: trasforma i
    nomi di Unity in quelli di Ferrite, ma non corregge tutto. Carbon in più traduce i nomi di
    Oxide nei suoi.
  - Lavora in memoria, sul codice che compila: il file `.cs` sul disco resta com'è.
- **Questo script**, `Convert-PluginToFerrite`, eseguito sul tuo PC: **modifica i plugin una
  volta**, prima che vadano sul server.
  - Chiama lo stesso ModFix di Ferrite, come Oxide e Carbon.
  - Aggiunge correzioni sue, che né Ferrite né Oxide né Carbon fanno.
  - Scrive il file convertito.

Quindi il riepilogo conta solo il lavoro dello script, in due colonne:

- *ModFix*: quello che ha cambiato il correttore di Ferrite quando lo script l'ha chiamato;
- *Fixes*: le correzioni dello script.

Quello che fanno Oxide o Carbon sul server si aggiunge dopo, al caricamento, e in un plugin
convertito trova poco o niente da cambiare.

Le colonne:

- **Plugin:** il file convertito.
- **Fixes:** le modifiche fatte dallo script stesso:
  - patch Harmony e ricerche per reflection;
  - righe `// Reference:`;
  - gli errori di compilazione che riconosce;
  - i tipi ricostruiti in fondo al file (il blocco e il suo `using static` contano uno
    ciascuno);
  - i nomi `UnityEngine.*` qualificati lasciati dal correttore di Ferrite;
  - i `using Ferrite.X;` aggiunti accanto a un `using UnityEngine.X;` che non ce l'ha;
  - le riscritture per Carbon (passo 11), hook di `[OnlinePlayers]` compresi.

  Queste correzioni esistono solo nel file convertito. Se sul server si mette il plugin
  originale, non convertito, né Oxide né Carbon ne fanno nessuna: per questo, lì, un plugin del
  genere spesso non compila.
- **ModFix:** le modifiche fatte dal correttore di Ferrite quando lo script l'ha chiamato,
  raggruppate per regola. `FER2004 x11` vuol dire che quella regola è stata applicata
  11 volte. Vuota quando non c'era niente da cambiare, con `-NoModFix`, o quando il correttore
  ha rinunciato al file (il dettaglio lo dice). Le modifiche che sposterebbero delle righe
  vengono scartate, e il dettaglio scrive `ModFix changes discarded: they would move line numbers`,
  mentre la colonna elenca comunque le sue regole.
- **Approximate:** quante delle *Fixes* compilano ma non si comportano esattamente come su Unity
  (vedi *Limitazioni*). Vanno provate in gioco.
- **Errors:** gli errori di compilazione rimasti dopo la conversione, su Oxide. Sopra 0 il plugin
  non compila ancora e va guardato a mano, e lo script termina con codice di uscita 1.
- **Carbon errors:** gli errori di compilazione dello stesso file su Carbon, compresi quelli che
  ha anche Oxide. Sopra 0 lo script termina con codice di uscita 1. `-` quando la verifica su Carbon non
  è stata fatta (`-SkipCarbon`, o nessun SDK di Carbon).

Le regole del correttore di Ferrite che si vedono più spesso:

| Regola | Cosa cambia | Prima | Dopo |
|---|---|---|---|
| FER2002 | a un `using` di un namespace Unity viene affiancato quello Ferrite | `using UnityEngine.UI;` | `using UnityEngine.UI; using Ferrite.UI;` |
| FER2003 | un alias di un tipo Unity punta a quello Ferrite | `using Random = UnityEngine.Random;` | `using Random = Ferrite.Random;` |
| FER2004 | un nome Unity scritto per intero | `UnityEngine.Time.time` | `Ferrite.Time.time` |

Nell'esempio:

- `MyPlugin.cs` non aveva bisogno di niente: compila su Ferrite così com'è.
- `MyOtherPlugin.cs` ha ricevuto 15 modifiche dal correttore di Ferrite (2 + 2 + 11) e 7 dallo
  script, di cui 3 approssimazioni. Compila; le approssimazioni vanno provate in gioco.
- `MyThirdPlugin.cs` ha ricevuto 12 modifiche dallo script, nessuna dal correttore di Ferrite, e
  ha ancora 2 errori, gli stessi su Oxide e su Carbon: non compila ancora. Una causa frequente è
  un plugin dichiarato con `// Requires:` che lo script non ha trovato: indicalo con `-With`.

Sopra la tabella, un blocco che inizia con `=== MyPlugin.cs` dà il dettaglio di ogni plugin:

- `Requires MyLibrary -> D:\Plugins\MyLibrary.cs (fixed for verification, errors of its own: N)`:
  i plugin richiesti usati per la verifica, anche quelli che questi richiedono a loro volta
  (`Requires MyBase (through MyLibrary) -> ...`); un plugin richiesto che non si trova mostra, in
  giallo, `Requires MyLibrary not found (use -With): errors on its types are expected.`;
- `ModFix Ferrite: FER2004 x11`: le regole applicate dal correttore di Ferrite;
- `ModFix Ferrite reports: N, M to review`: quello che il correttore di Ferrite ha segnalato senza
  cambiarlo (vedi sotto);
- `ModFix couldn't check this file`: ha rinunciato al file. Le correzioni dello script vengono
  fatte lo stesso;
- ogni correzione dello script: la riga, cosa fa, `[APPROXIMATION]` dove si applica, il testo che ha
  tolto (`-`) e quello che ha messo al suo posto (`+`). Si vede solo il testo cambiato, non la
  riga intera; una correzione che aggiunge soltanto scrive `- (nothing removed)`, una che toglie
  soltanto scrive `+ (nothing added)`. Il dettaglio omette il `global::` che lo script scrive nel
  file davanti ai nomi che aggiunge, e taglia con `...` un testo più lungo di 160 caratteri: il
  file contiene il testo completo;
- le righe `Note:`: in grigio quello che lo script ha fatto, per esempio quando ha aggiunto
  `using Ferrite;`; in giallo quello che non ha potuto correggere, per esempio una chiamata di
  reflection che su Ferrite restituisce null;
- `Remaining errors (N):`, gli errori su Oxide, con riga, colonna, codice e messaggio di ognuno;
- `Errors on Carbon only (N):`, gli errori che ha Carbon e non Oxide, allo stesso modo;
- per ultimo, l'esito: `Compiles on Ferrite (Oxide, Carbon).` in verde quando compila su
  entrambi (`Compiles on Ferrite (Oxide).` senza la verifica su Carbon), oppure
  `Compiles on Ferrite with Oxide, not with Carbon.` (o il contrario) in giallo quando compila su
  uno solo; nessuna riga di esito quando non compila su nessuno dei due.

ModFix guarda il plugin originale, prima delle correzioni dello script, quindi una parte di quello
che segnala è già sistemata nel file convertito. Lo script verifica ogni segnalazione lì, sulla sua
riga, e divide le segnalazioni in gruppi:

```
=== MyPlugin.cs
    ModFix Ferrite reports: 3, 1 to review
      to review: 1, check these by hand
        ModFix warns this code may not work, or may work differently, on Ferrite.
        FER2028, line 930
          ModFix said: An exception thrown in this async void method ends the server process on .NET;
          Mono only logged it. Catch exceptions inside it: wrap its body, or each iteration of its
          loop, in try/catch and log.
          https://github.com/Facepunch/Ferrite/blob/master/docs/mods/migration-guide.md#...
      already on Ferrite's server (Ferrite.Engine): 2, nothing to do
        ModFix thinks these are missing, but the server has them and the lines compile.
        FER2011 WWWForm.AddField, lines 120, 121
          ModFix said: 'WWWForm.AddField' isn't on Ferrite's server: post a string
          (UnityWebRequest.Post( uri, postData, contentType )) or use System.Net.Http.HttpClient
          https://github.com/Facepunch/Ferrite/blob/master/docs/mods/migration-guide.md#...
```

- La prima riga conta le segnalazioni e quelle ancora da controllare: verde quando non ne resta
  nessuna, gialla altrimenti.
- Ogni gruppo si apre con il suo esito e il numero (ciano), poi cosa fare: `check these by hand`
  (giallo) o `nothing to do` (verde). La riga sotto lo spiega, con lo stesso giallo o verde. I
  gruppi da controllare vengono per primi:
  - **to review** (giallo): ModFix avvisa di codice che potrebbe non funzionare, o comportarsi in
    modo diverso, su Ferrite. Leggi il messaggio e controlla il codice a mano.
  - **fixed by the script** (verde): ModFix ha solo segnalato questi problemi reali, senza
    cambiare il codice; lo script li ha corretti, riscrivendo quel codice o ricostruendo il tipo
    che usa. Non serve fare niente.
  - **already on Ferrite's server** (verde): ModFix dice che il nome manca, ma il server ce l'ha,
    nell'assembly tra parentesi, e la riga compila. Non serve fare niente.
- Sotto ogni gruppo, la regola e le righe in cui è stata trovata (grigio). Le segnalazioni con la
  stessa regola e lo stesso messaggio sono scritte una volta sola, seguite da tutte le righe in cui
  sono state trovate.
- Poi `ModFix said:` con il messaggio di ModFix (grigio scuro), e il link alla guida di migrazione
  di Facepunch (ciano scuro), così il suo consiglio è sempre a portata di mano.

### A cosa serve -ExtensionDir

- L'SDK scaricato contiene solo Rust, Oxide e Carbon, nessuna estensione di terzi.
- Senza l'estensione, un plugin che ne usa i tipi non compila.
- Per questo `-ExtensionDir` passa le estensioni che girano davvero sul server, di solito quelle
  convertite in `porting/ferrite-dll`.

Con `-FerriteRoot` che punta a un server Oxide vero:

- vengono passate anche le estensioni della cartella di Oxide (quella di `Oxide.Core.dll`) e di
  `.aio-ferrite/extensions`, e quelle in `-ExtensionDir` sostituiscono quelle con lo stesso nome.
  Quelle in `oxide/extensions` non vengono lette: indica quella cartella con `-ExtensionDir`;
- se un'estensione su quel server è ancora una build Unity, ogni plugin che usa i suoi tipi
  fallisce con `CS0012` su `UnityEngine.*`. Lo script avvisa quando ne trova una.

## Procedura completa

Su **Windows**:

```powershell
# 1. Le estensioni
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

# 2. I plugin, verificati sulle estensioni appena convertite
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -With D:\Plugins\Libraries -ExtensionDir porting\ferrite-dll
```

Su **Linux**:

```bash
# 1. Le estensioni
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions

# 2. I plugin, verificati sulle estensioni appena convertite
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -With /home/rust/plugins/libraries -ExtensionDir porting/ferrite-dll
```

Poi, sul server, i file convertiti sono gli stessi per Oxide e per Carbon; cambiano solo le
cartelle:

| | Oxide | Carbon |
|---|---|---|
| estensioni (`porting/ferrite-dll`) | la cartella di Oxide, accanto a `Oxide.Core.dll`, oppure `.aio-ferrite/extensions` sull'egg AIO Pterodactyl | `carbon/extensions` |
| plugin (`porting/ferrite-plugins`) | `oxide/plugins` | `carbon/plugins` |

Sia Oxide sia Carbon caricano le estensioni solo all'avvio del server: riavvialo dopo averle
copiate.

Su Linux gli script possono girare anche sulla macchina stessa del server: vedi
[Convertire su un server Linux](#convertire-su-un-server-linux).

### Tutto in cartelle a scelta

Per impostazione predefinita tutto finisce nella cartella `porting` del progetto. Per tenere
altrove i file convertiti, l'SDK del server e gli strumenti, indica tutti i percorsi nel comando:

- `-Path`: i file originali da convertire, un file o una cartella, oppure più voci separate da
  virgole;
- `-OutputPath`: dove vengono scritti i file convertiti;
- `-ExtensionDir`: le estensioni convertite al passo 1, su cui verificare i plugin;
- `-SdkDir` e `-ToolsDir`: dove vengono scaricati l'SDK del server e gli strumenti, e dove
  vengono cercati agli avvii successivi.

Su **Windows**:

```powershell
# 1. Le estensioni
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -OutputPath D:\Ferrite\output\ferrite-dll -SdkDir D:\Ferrite\output\sdk -ToolsDir D:\Ferrite\output\tools

# 2. I plugin, verificati sulle estensioni appena convertite
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -OutputPath D:\Ferrite\output\ferrite-plugins -ExtensionDir D:\Ferrite\output\ferrite-dll -SdkDir D:\Ferrite\output\sdk -ToolsDir D:\Ferrite\output\tools
```

Su **Linux**:

```bash
# 1. Le estensioni
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions -OutputPath /home/rust/ferrite/output/ferrite-dll -SdkDir /home/rust/ferrite/output/sdk -ToolsDir /home/rust/ferrite/output/tools

# 2. I plugin, verificati sulle estensioni appena convertite
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -OutputPath /home/rust/ferrite/output/ferrite-plugins -ExtensionDir /home/rust/ferrite/output/ferrite-dll -SdkDir /home/rust/ferrite/output/sdk -ToolsDir /home/rust/ferrite/output/tools
```

Windows e Linux possono usare le stesse cartelle (per esempio Linux in WSL che lavora sul disco
di Windows). In `-ToolsDir` ogni sistema tiene i suoi strumenti in una sottocartella sua,
`win-x64` o `linux-x64`. L'SDK contiene solo DLL, uguali per entrambi, quindi un solo `-SdkDir`
serve a tutti e due e viene scaricato una volta sola.

### Convertire su un server Linux

Sulla macchina Linux di un server Ferrite, con Oxide o con Carbon, gli script possono lavorare
direttamente sulle cartelle del server:

- con **Oxide**, `-FerriteRoot` verifica tutto sul server stesso, senza scaricare l'SDK di
  Oxide, e i plugin vengono compilati sulle estensioni che il server ha davvero (l'SDK di Unity
  per le estensioni e quello di Carbon per i plugin si scaricano comunque, se non indichi
  `-UnityManaged` e `-SkipCarbon`);
- con **Carbon**, le verifiche usano gli SDK scaricati (Oxide e Unity per le estensioni, Oxide e
  Carbon per i plugin), e `-ExtensionDir` indica le estensioni del server;
- `-OutputPath` scrive i file convertiti dove Oxide o Carbon li caricano.

Tieni gli originali Unity in una cartella a parte, fuori dal server: i file convertiti prendono
il loro posto.

```bash
# 1. Le estensioni, scritte accanto a Oxide.Core.dll
./Convert-ExtensionToFerrite.sh -Path /home/rust/unity/extensions -FerriteRoot /home/rust/server -OutputPath /home/rust/server/oxide/.oxide

# 2. I plugin, verificati sul server e sulle estensioni appena scritte, nella cartella dei plugin di Oxide
./Convert-PluginToFerrite.sh -Path /home/rust/unity/plugins -With /home/rust/unity/plugins/libraries -FerriteRoot /home/rust/server -OutputPath /home/rust/server/oxide/plugins
```

Oxide carica le estensioni solo all'avvio del server: riavvialo dopo il passo 1.

Su un server con **Carbon**:

```bash
# 1. Le estensioni, nella cartella delle estensioni di Carbon
./Convert-ExtensionToFerrite.sh -Path /home/rust/unity/extensions -OutputPath /home/rust/server/carbon/extensions

# 2. I plugin, verificati sulle estensioni appena scritte, nella cartella dei plugin di Carbon
./Convert-PluginToFerrite.sh -Path /home/rust/unity/plugins -With /home/rust/unity/plugins/libraries -ExtensionDir /home/rust/server/carbon/extensions -OutputPath /home/rust/server/carbon/plugins
```

Anche Carbon carica le estensioni solo all'avvio del server: riavvialo dopo il passo 1.

## Errori frequenti sul server

Gli errori che si vedono più spesso nel log di Oxide o di Carbon, la loro causa e cosa fare. Nella
maggior parte dei casi il file sul server è ancora quello originale, non convertito: la soluzione è
convertirlo e caricare il risultato.

| Errore nel log | Dove | Causa | Cosa fare |
|---|---|---|---|
| `The type or namespace name 'UnityEngine' could not be found`, `'Vector3' is an ambiguous reference between 'Ferrite.Vector3' and 'UnityEngine.Vector3'` | Oxide, Carbon | plugin non convertito, oppure DLL di Unity copiate sul server | converti il plugin; togli dal server le DLL di Unity |
| `There is no argument given that corresponds to the required parameter 'nonReadable' of 'UnityWebRequestTexture.GetTexture(string, bool)'` | Oxide, Carbon | su Ferrite `GetTexture` vuole sempre due argomenti | converti il plugin |
| `No overload for method 'FindObjectsOfType' takes 1 arguments` | Oxide, Carbon | su Ferrite non c'è la versione con `typeof(T)` | converti il plugin |
| `There is no argument given that corresponds to the required parameter 'alphaMin' of 'Random.ColorHSV(...)'` | Oxide, Carbon | su Ferrite `ColorHSV` vuole tutti gli 8 argomenti | converti il plugin |
| `'Vector3' does not contain a definition for 'fwd'`, `'Matrix4x4' does not contain a definition for 'LookAt'` | Oxide, Carbon | nomi di Unity che Ferrite non ha | converti il plugin |
| `The call is ambiguous between the following methods or properties: 'string.Join(...)'` | Oxide, Carbon | su .NET 11 `string.Join` ha più versioni | converti il plugin |
| `The type name 'Graphics' could not be found in the namespace 'System.Drawing'. This type has been forwarded to assembly 'System.Drawing.Common'` | Oxide, build precedenti di Carbon | .NET 11 su Linux non ha `System.Drawing.Common` | converti il plugin: lo script ricostruisce la parte che usano i plugin |
| `'Bitmap' is an ambiguous reference between 'FerriteShimsMyPlugin.Bitmap' and 'System.Drawing.Bitmap'` | Carbon | plugin convertito con la v1.2.4 o una precedente: ora Carbon passa ai plugin anche `System.Drawing.Common` | converti di nuovo il plugin |
| `The type initializer for 'Windows.Win32.PInvokeGdiPlus' threw an exception` | Carbon | plugin non convertito: su Linux il `System.Drawing.Common` che Carbon passa ai plugin compila, ma non funziona | converti il plugin |
| `The type or namespace name 'MultipartFormDataSection' could not be found`, `'WWWForm' does not contain a definition for 'AddBinaryData'` | Oxide, Carbon | Ferrite non ha i form multipart di Unity | converti il plugin |
| `The type or namespace name 'DownloadHandlerScript' could not be found` | Oxide, Carbon | Ferrite non ha `DownloadHandlerScript` | converti il plugin: lo script lo ricostruisce, con i membri `protected` come su Unity |
| `The type or namespace name 'NavMeshObstacle' could not be found` | Oxide, Carbon | Ferrite non ha `NavMeshObstacle` | converti il plugin (è un'approssimazione, vedi [Limitazioni](#limitazioni)) |
| `'Rigidbody' does not contain a definition for 'maxLinearVelocity'`, `Property or indexer 'Rigidbody.automaticInertiaTensor' cannot be assigned to -- it is read only` | Oxide, Carbon | proprietà di Unity che su Ferrite mancano o sono di sola lettura | converti il plugin |
| `'ConfigurableJoint' does not contain a definition for 'xDrive'` | Oxide, Carbon | Ferrite non espone le spinte lineari del giunto | converti il plugin |
| `'PhysicsScene' does not contain a definition for 'Raycast'` | Oxide, Carbon | su Ferrite le query di `PhysicsScene` stanno in `Physics` | converti il plugin |
| `Null method for ...` (Harmony) | Oxide, Carbon | il plugin cerca con la reflection un membro che su Ferrite non è più pubblico | converti il plugin: lo script aggiunge `BindingFlags.NonPublic` dove serve |
| `Unrelated classes cannot describe the same non-null object: ... parameter __instance bound to __instance ...` | Oxide, Carbon | una patch Harmony ha `__instance` di una classe non correlata a quella patchata, come `ScientistNPC __instance` in una patch di `TunnelDweller`; Harmony 2 su Unity lo accettava, Harmony 3 su Ferrite rifiuta la patch | converti il plugin: lo script mette la classe patchata (`TunnelDweller __instance`) |
| `Failed to automatically Harmony patch '...' (MissingMethodException: Method not found: '?')`, `Patching exception in method virtual System.Threading.Tasks.ValueTask ...` | Oxide, Carbon | il plugin applica una patch Harmony a un metodo del gioco che su Ferrite restituisce `ValueTask`, come `CompanionServer.Handlers.MapMarkers.Execute`: Harmony si ferma mentre prepara la patch, prima del codice del plugin | niente da convertire (vedi [Limitazioni](#limitazioni)): il plugin si carica senza quella patch |
| `ModFix couldn't check this file, which is compiled as it is` | Oxide e Carbon | il correttore di Ferrite ha rinunciato al file, che viene compilato senza correzioni | converti il plugin: lo script lo corregge comunque |
| `Argument 2: cannot convert from 'out string' to 'out System.Collections.Generic.HashSet<string>'` | Oxide | su Ferrite `PluginErrors` di Oxide ha `HashSet<string>` come tipo dei valori | converti il plugin: lo script scrive `out var` |
| `Argument 1: cannot convert from 'string' to 'System.Type'` | Oxide, Carbon | su Ferrite `GetComponent` e `ScriptableObject.CreateInstance` non accettano il nome del tipo come stringa | converti il plugin |
| `Argument 2: cannot convert from 'System.Collections.Generic.Dictionary<string, string>' to 'Ferrite.WWWForm'` | Oxide, Carbon | Ferrite non ha `UnityWebRequest.Post` con un dizionario di campi | converti il plugin: lo script crea un `WWWForm` con gli stessi campi |
| `No overload for method 'Store' takes 3 arguments` | Oxide, Carbon | su Ferrite `FileStorage.server.Store` ha altri parametri | converti il plugin: lo script usa `StoreByCrc`, dove esiste |
| `'Workbench' does not contain a definition for 'ExperimentComplete'` | Oxide, Carbon | funzionalità rimossa dal gioco | niente da convertire (vedi [Limitazioni](#limitazioni)) |
| `'MyPlugin.MySpawnGroup.Spawn(int)': cannot change access modifiers when overriding 'public' inherited member 'SpawnGroup.Spawn(int)'` | Oxide, Carbon | il server rende pubblici i membri protetti del gioco, e l'override `protected` del plugin non corrisponde più | converti il plugin: lo script rende l'override `public` |
| `There is no argument given that corresponds to the required parameter 'comparison' of '...AddGroups(...)'` | Oxide, Carbon | il plugin salta un parametro di un'estensione indicando per nome un argomento successivo, e l'estensione convertita ha spostato il valore predefinito di quel parametro in un overload | converti il plugin indicando l'estensione convertita con `-ExtensionDir`: lo script aggiunge l'argomento con lo stesso valore |
| `cannot change access modifiers when overriding 'protected' inherited member 'DownloadHandlerScript.ReceiveData(...)'`, `'ConfigurableJoint' does not contain a definition for '_px'` | Carbon | plugin convertito con una versione precedente degli script, che scriveva codice valido solo su Oxide | converti di nuovo il plugin |
| `The type or namespace name 'JetBrains' could not be found` | Carbon | il plugin usa `[UsedImplicitly]`, `[CanBeNull]`, ... e le build precedenti di Carbon non gli passano JetBrains.Annotations | aggiorna Carbon, oppure converti il plugin: lo script aggiunge `// Reference: JetBrains.Annotations` |
| `The type or namespace name 'OnlinePlayersAttribute' could not be found` | Carbon | il plugin usa `[OnlinePlayers]`, che le build precedenti di Carbon non hanno | aggiorna Carbon, oppure converti il plugin (vedi [Carbon](#carbon)) |
| `'OxideMod' does not contain a definition for 'PluginLoaded'`, `'Library' does not contain a definition for 'GetFunction'`, `No overload for 'AddUserGroup' matches delegate` | Carbon | API di Oxide che Carbon non ha, o ha con un'altra firma | converti il plugin |
| `There is no argument given that corresponds to the required parameter 'index' of 'BurstUtil.Get<T>(in NativeArray<T>, int)'`, `The type or namespace name 'EncryptedValue<>' could not be found` | Carbon | Ferrite non ha più `EncryptedValue`: `userID` è un semplice `ulong`. Oxide fa ancora compilare questi plugin, le build precedenti di Carbon no | aggiorna Carbon, oppure converti il plugin |
| `'CSharpPluginLoader' does not contain a definition for '...'`, `The type or namespace name 'FSWatcher' could not be found`, `'RustPlugin' does not contain a definition for 'Watcher'`, `The name 'LoadedPlugins' does not exist in the current context` | Carbon | il plugin non usa l'API dei plugin, ma estende il caricatore di Oxide stesso: è scritto per il funzionamento interno di Oxide | niente da convertire: su Carbon serve un plugin equivalente scritto per Carbon |
| ``... was not loaded because it uses what this server does not have: EncryptedValue`1 in Assembly-CSharp; BasePlayer.userID ...``, `BasePlayer.get_eyes()`, `BaseNetworkable.get_prefabID()` | Oxide, Carbon | estensione compilata prima che Ferrite togliesse `EncryptedValue` e trasformasse alcune proprietà in campi | converti l'estensione |
| `Reference to type 'EncryptedValue<>' claims it is defined in 'Assembly-CSharp', but it could not be found` | Carbon | un'assembly compilata per una build precedente di Ferrite cita ancora `EncryptedValue`: una build precedente di Carbon, o un'estensione non convertita | aggiorna Carbon; se resta, converti l'estensione |
| `Enclosing type(s) not found` | Oxide, Carbon | un'estensione offuscata ha tipi annidati in `<Module>`, che .NET 11 rifiuta | converti l'estensione |
| `attempting to implement an inaccessible interface`, `MethodAccessException` | Oxide, Carbon | un'estensione usa membri non pubblici del gioco, e .NET 11 controlla l'accesso | converti l'estensione |
| `Derived method '...' in type '...' cannot reduce access` | Carbon | un'estensione fa l'override di un membro protetto del gioco, che Carbon rende pubblico | converti l'estensione |
| `Failed to resolve System.StringComparison` | Carbon | un'estensione ha un parametro il cui valore predefinito è un enum di .NET | converti l'estensione |
| `Method not found: 'Void Carbon.Plugins.Plugin.AddCovalenceCommand(...)'` | Carbon | un'estensione registra comandi con un metodo che Carbon non ha in `Plugin` ma in `RustPlugin` | converti l'estensione |
| `Could not load file or assembly 'Oxide.References'` | Carbon | la conversione di Carbon lascia su `Oxide.References` gli argomenti enum con nome degli attributi JSON di un'estensione | gli script non possono correggerlo: lo corregge sul server [Oxide.Ext.FerritePort](https://github.com/scalbox/Oxide.Ext.FerritePort) (vedi [Limitazioni](#limitazioni)) |
| ``Could not load type 'Oxide.Core.Event`2'`` | Carbon | la conversione di Carbon lascia nel namespace di Oxide i tipi annidati di un'estensione | converti l'estensione, di nuovo se è stata convertita con la v1.2.4 o una precedente; se resta, lo corregge Oxide.Ext.FerritePort |
| `Method not found: 'Void Oxide.Core.Plugins.CSPlugin.HandleAddedToManager(PluginManager)'`, `it has no ICarbonExtension entry point` | Carbon | un'estensione cita, in un override esplicito, un metodo che Carbon ha solo in `RustPlugin`: non viene caricata, e i plugin che la usano non compilano | converti l'estensione, di nuovo se è stata convertita con la v1.2.4 o una precedente |
| `Field not found: 'Oxide.Plugins.RustPlugin.lang'` | Carbon | la conversione di Carbon lascia sulla classe che li eredita i campi usati da un'estensione | come sopra: lo corregge Oxide.Ext.FerritePort |
| `Object reference not set to an instance of an object`, in una libreria di un'estensione che il plugin chiama | Carbon | Carbon scarta le librerie che l'estensione registra con `RegisterLibrary`, e al plugin ne dà una vuota | converti l'estensione, di nuovo se è stata convertita con la v1.2.4 o una precedente |
| `Failed to call hook 'OnServerSave' ... Object reference not set to an instance of an object` | Oxide, Carbon | di solito non è il salvataggio in sé: il plugin non ha caricato configurazione o dati all'avvio | cerca più in alto nel log l'errore di caricamento di quel plugin o della sua estensione |
| `The type or namespace name 'MyLibrary' could not be found`, `The name 'MyExtensionHooks' does not exist in the current context` | Oxide, Carbon | il plugin usa un'estensione o un plugin (`// Requires: MyLibrary`) che sul server non c'è, o che non è stato convertito | copia sul server l'estensione convertita o il plugin richiesto |
| `Couldn't find required plugin 'MyLibrary' for 'MyPlugin', retrying..` | Carbon | ordine di caricamento: il plugin richiesto non è ancora pronto | niente, se poi `MyPlugin` viene caricato; altrimenti correggi prima `MyLibrary` |
| `Assembly referenced by MyPlugin plugin does not exist: Unity.Mathematics.dll` | Oxide | una riga `// Reference: Unity.X` per una DLL che Ferrite non ha | converti il plugin: lo script fa puntare la riga alla DLL di Ferrite |
| `Ignored '// Reference: UnityEngine.UnityWebRequestModule' in plugin 'MyPlugin', no such assembly` | Oxide | una riga `// Reference: UnityEngine.*`: su Ferrite quei tipi sono in `Ferrite.Engine`, che Oxide passa già a ogni plugin | niente: è solo un avviso, il plugin compila |

Gli avvisi `warning FER20xx` del correttore di Ferrite, come `'WWWForm' isn't on Ferrite's
server`, non bloccano il plugin: lo script li controlla uno per uno sul file convertito e dice
quali sono già a posto (vedi [Leggere il riepilogo](#leggere-il-riepilogo)).

**Numeri di riga su Carbon.** Carbon numera il sorgente dopo averlo tradotto, e il traduttore
aggiunge righe `using ... = global::Carbon...;` in cima. Per questo nel log di Carbon i numeri di
riga possono non corrispondere al file: cerca il nome del metodo indicato nell'errore. Nel log di
Oxide, invece, corrispondono, perché lo script conserva le righe originali ai loro numeri.

**Estensioni.** Sia Oxide sia Carbon caricano le estensioni solo all'avvio: dopo averne copiata
una convertita, riavvia il server prima di leggere di nuovo il log.

## Parametri

I parametri sono gli stessi per il lanciatore `.ps1` e per quello `.sh` di ogni script.

- I nomi non distinguono maiuscole e minuscole, e bastano le prime lettere quando nessun altro
  parametro inizia allo stesso modo: `-outputpath` è `-OutputPath`, `-h` è `-Help` (su Linux,
  scrivi `-ToolsDir` per intero).
- Su Linux i lanciatori `.sh` accettano anche lo stile GNU: `--output-path /x` o
  `--output-path=/x` per `-OutputPath /x`, `--help` per `-Help`.

| Parametro | Script | Significato |
|---|---|---|
| `-Path` | entrambi | file o cartelle da convertire; più voci separate da virgole |
| `-OutputPath` | entrambi | dove scrivere; predefinito `porting/ferrite-dll` o `porting/ferrite-plugins` |
| `-FerriteRoot` | entrambi | un server Ferrite con Oxide, al posto dell'SDK di Oxide scaricato; per Carbon lo script dei plugin usa sempre l'SDK di Carbon |
| `-SdkDir` | entrambi | dove scaricare l'SDK del server; predefinito `porting/sdk` |
| `-UpdateSdk` | entrambi | aggiorna l'SDK scaricato prima di convertire |
| `-SkipCarbon` | plugin | non verifica il risultato su Carbon, e non scarica l'SDK di Carbon |
| `-ToolsDir` | entrambi | dove scaricare gli strumenti portatili; predefinito `porting/tools` |
| `-RuntimeDir` | entrambi | una cartella del runtime .NET 11 da usare al posto di quella trovata in automatico |
| `-Recurse` | plugin | con una cartella in `-Path`, include le sottocartelle |
| `-With` | plugin | dove trovare i plugin dichiarati con `// Requires:` |
| `-ExtensionDir` | plugin | estensioni convertite su cui compilare |
| `-Reference` | plugin | DLL aggiuntive, per i plugin con `// Reference:` |
| `-ServerPlatform` | plugin | `Linux` (predefinito) o `Windows`: quale build di Steamworks e quale SDK usare |
| `-NoModFix` | plugin | salta il correttore ufficiale di Ferrite |
| `-UnityManaged` | estensioni | la cartella `Managed` di un server basato su Unity con Oxide, al posto di quella scaricata |
| `-VerifyOnly` | estensioni | analizza senza scrivere niente |
| `-AllowUnresolved` | estensioni | scrive il file anche se restano riferimenti irrisolti |

La guida completa di ogni script, con tutte le regole di correzione, su **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Help
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Help
```

Su **Linux**:

```bash
./Convert-ExtensionToFerrite.sh --help
./Convert-PluginToFerrite.sh --help
```

La guida non cambia niente nel sistema: non installa pacchetti e non scarica niente, anche su
Linux.

## Carbon

Carbon esegue plugin ed estensioni di Oxide, e gli script producono **un solo file per
entrambi**: non esiste una versione per Carbon e una per Oxide di un plugin o di un'estensione.
Gli script girano sul tuo PC e non sanno su quale server finiranno i file, quindi quello che
scrivono funziona allo stesso modo su Oxide e su Carbon.

**Plugin.** Dopo aver compilato un plugin convertito come fa Oxide, lo script dei plugin lo
compila di nuovo come fa Carbon per Ferrite sul server, dall'SDK `carbon-ferrite-linux` (o
`carbon-ferrite-windows` con `-ServerPlatform Windows`):

- il correttore di Ferrite gira con i simboli di compilazione di Carbon (`CARBON`,
  `OXIDE_PUBLICIZED`, ...), quindi viene verificato anche il codice sotto `#if CARBON`, che Oxide
  non compila mai;
- il traduttore stesso di Carbon, caricato dall'SDK, trasforma i nomi di Oxide in quelli di
  Carbon, come sul server;
- i riferimenti sono quelli di Carbon: i suoi assembly, le sue librerie, i suoi pacchetti e
  moduli, le estensioni, e le DLL del server. Sono resi pubblici solo quelli che rende pubblici
  Carbon (`Assembly-CSharp`, `Fleck` e alcuni assembly `Facepunch.*` e `Rust.*`), mentre Oxide
  rende pubblici anche i `Ferrite.*`.

Quest'ultima differenza decide quello che lo script scrive: le sue correzioni e i tipi che
ricostruisce usano solo quello che è accessibile su entrambi. Un plugin che compila su uno e
non sull'altro viene segnalato in giallo, e `Errors on Carbon only (N):` elenca gli errori che
ha Carbon e non Oxide.

**Build attuale e build precedenti.** La build attuale di Carbon per Ferrite è la release
`edge_ferrite_build`. Quelle precedenti venivano dalla release `ferrite_new_engine_build`, che non
esiste più: ne ha ancora una solo un server mai aggiornato. Oggi Carbon fornisce da sé alcune cose
che prima doveva aggiungere lo script:

| Nel plugin | Build precedenti di Carbon | Build attuale di Carbon |
|---|---|---|
| `IsSteamId()` | non compila: lo script lo sostituisce con una sua copia | funziona: resta com'è |
| `userID.Get()`, `EncryptedValue<T>` | mancano: lo script li toglie | ci sono: restano come sono |
| `[OnlinePlayers]` | manca: lo script aggiunge l'attributo e gli hook | c'è, e Carbon riempie il campo da sé: resta com'è |
| `Bitmap`, `Graphics`, ... di `System.Drawing` | mancano: li ricostruisce lo script | ci sono, ma su Linux compilano e poi falliscono quando il plugin gira: lo script li ricostruisce comunque, e scrive nel plugin di usare i suoi |

Oxide ha già le prime tre, e non ha `System.Drawing.Common`: per questo i tipi di
`System.Drawing` vengono ricostruiti sempre.

> **Tieni aggiornato Carbon sul server.** Un plugin verificato sulla build attuale mantiene
> `IsSteamId()`, `Get()` e `[OnlinePlayers]` come nell'originale, quindi su un server con una
> build precedente di Carbon non compila. Il contrario non dà problemi: un plugin convertito per
> una build precedente funziona anche su quella attuale, tranne quelli che usano
> `System.Drawing`, da convertire di nuovo.

**`[OnlinePlayers]`.** Su Oxide un campo del plugin marcato così viene riempito da Oxide stesso:
una voce per ogni giocatore online quando il plugin si carica, una in più quando un giocatore si
connette, una in meno al tick dopo che un giocatore si disconnette. La build attuale di Carbon
riempie il campo da sé, e lo script lascia il plugin com'è. Le build precedenti non hanno né
l'attributo né quel codice: per quelle lo script ricostruisce l'attributo nel contenitore del
plugin e aggiunge, dopo l'ultima riga dell'originale, una seconda parte della classe del plugin
con tre hook che fanno lo stesso, tutto sotto `#if CARBON`:

```csharp
#if CARBON
namespace Oxide.Plugins
{
    public partial class MyPlugin
    {
        [global::HookMethod("Init")]
        private void FerriteOnlinePlayersInit() { /* tutti i giocatori già online */ }

        [global::HookMethod("OnPlayerConnected")]
        private void FerriteOnlinePlayersConnected(global::BasePlayer player) { /* aggiunge il giocatore */ }

        [global::HookMethod("OnPlayerDisconnected")]
        private void FerriteOnlinePlayersDisconnected(global::BasePlayer player, string reason) { /* lo toglie al tick successivo */ }
    }
}
#endif
```

Carbon rende partial da sé la classe del plugin e chiama gli hook con lo stesso nome in ordine
alfabetico, quindi questi partono prima dell'`Init` e dell'`OnPlayerConnected` del plugin stesso,
come su Oxide: un plugin che lì legge il suo campo ci trova già il giocatore. Su Oxide niente di tutto
questo viene compilato, e il campo lo riempie il codice di Oxide stesso.

**Estensioni.** Carbon converte da sé le estensioni di Oxide quando le carica. Lo script delle
estensioni evita quello che Carbon rifiuterebbe poi: un override di un membro protetto del gioco
che Carbon rende pubblico diventa anch'esso pubblico, un valore predefinito di un enum di .NET
passa a un overload, le chiamate a `AddCovalenceCommand` e `AddUniversalCommand` passano a
`CSPlugin`, dove Carbon le trova, le voci di override e i tipi degli eventi che Carbon non trova
non vengono più citati, e le librerie che registra arrivano ai plugin (vedi
[Convertire le estensioni](#convertire-le-estensioni)).

Il progetto è compatibile al 100% con Oxide e con Carbon, supportati allo stesso modo: ogni
plugin viene verificato su entrambi; le estensioni vengono verificate su Oxide e su .NET 11, e
convertite in modo da evitare quello che Carbon rifiuta quando le carica. `-SkipCarbon` lascia
fuori la verifica su Carbon, e il download del suo SDK, per chi usa solo Oxide.

## Limitazioni

- **Compilare non vuol dire funzionare.** Gli script dimostrano che un plugin compila e che
  un'estensione si carica, non che si comportino come su Unity. Il verdetto vero arriva dal
  server.
- **Approssimazioni.** Alcune correzioni non hanno un equivalente esatto, e il riepilogo le
  elenca nella colonna *Approximate*:
  - `maxLinearVelocity`: Ferrite non ha un limite di velocità, quindi un piccolo componente
    aggiunto al corpo, `FerriteMaxLinearVelocity`, applica il limite a ogni passo della fisica.
    - *Differenza da Unity:* Unity applica il limite dentro il solver della fisica. Qui, durante
      un singolo passo il corpo può superare il limite di quanto guadagna in quel passo; il passo
      successivo lo riporta indietro.
    - *Componente conservato:* viene aggiunto la prima volta che si imposta un limite, poi
      conservato in una tabella. Un plugin che imposta il limite a ogni aggiornamento, come
      fanno in molti, non lo cerca più e non lo aggiunge di nuovo.
    - *Stesso limite, nessun lavoro:* impostare il limite che il corpo ha già non cambia niente.
    - *Costo:* una lettura e un confronto per passo della fisica per ogni corpo con un limite. I
      corpi senza limite non costano niente: il componente resta spento.
  - `NavMeshObstacle` è un componente vuoto che non ritaglia la navmesh: Ferrite non ha modo di
    cambiare la navmesh mentre il server gira.
  - `library.GetFunction("Name")` diventa `library.GetType().GetMethod("Name")`: Oxide cerca il
    nome tra le funzioni registrate con `[LibraryFunction]`, che possono avere un nome diverso dal
    loro metodo.
- **Spinte lineari di `ConfigurableJoint`.** Il `ConfigurableJoint` di Ferrite non espone
  `xDrive`, `yDrive` e `zDrive`, ma il suo giunto PhysX le ha. Un piccolo componente aggiunto al
  giunto, `FerriteLinearDrive`, le applica con la stessa chiamata PhysX che Ferrite usa per le
  spinte angolari, quindi si comportano come su Unity.
  - *Campo interno:* il giunto PhysX è un campo interno di Ferrite (`Joint._px`), letto con la
    reflection, quindi il plugin compila allo stesso modo su Oxide e su Carbon. Se un
    aggiornamento di Ferrite lo rinomina, la prima spinta che il plugin imposta fallisce con
    `MissingFieldException`; non fallisce mai in silenzio. Riconvertendo il plugin si recepisce
    la modifica, una volta che lo script la supporta.
  - *Giunti ricostruiti:* ogni tanto Ferrite ricostruisce il giunto nativo senza le spinte
    lineari, per esempio quando cambia il corpo collegato. Finché una spinta agisce, il
    componente se ne accorge al passo successivo della fisica e riapplica le spinte.
  - *Nessuna spinta, nessun lavoro:* una spinta senza molla e senza smorzamento non spinge
    niente, come su Unity, e non aggiunge nessun componente. Impostare la spinta che il giunto
    ha già non cambia niente.
  - *Costo:* un confronto per passo della fisica per ogni giunto con una spinta attiva, e una
    chiamata al motore fisico solo quando una spinta cambia o il giunto viene ricostruito.
- **Estensioni con attributi JSON, e altri casi, su Carbon.** Quando carica un'estensione Oxide,
  Carbon la converte con un convertitore suo, che lascia alcuni riferimenti a Oxide che su Ferrite
  non si risolvono:
  - gli argomenti con nome degli attributi quando sono di tipo enum, come
    `[JsonProperty(NullValueHandling = ...)]`, che restano su `Oxide.References`: l'estensione non
    carica la sua configurazione (`Could not load file or assembly 'Oxide.References'`);
  - i tipi annidati che conservano il namespace di Oxide
    (``Could not load type 'Oxide.Core.Event`2'``), tranne l'aggiunta di un gestore a un evento, che
    lo script delle estensioni corregge;
  - i campi usati attraverso la classe che li eredita
    (`Field not found: 'Oxide.Plugins.RustPlugin.lang'`).

  Questi script non possono correggerli: lavorano prima della conversione di Carbon, e il file che
  scrivono deve funzionare anche su Oxide. Li corregge sul server
  [Oxide.Ext.FerritePort](https://github.com/scalbox/Oxide.Ext.FerritePort), dopo la conversione di
  Carbon. Con il solo script, su Carbon questi casi restano.
- **Patch Harmony sui metodi asincroni del gioco.** Su Ferrite alcuni metodi del gioco
  restituiscono `ValueTask`, come `CompanionServer.Handlers.MapMarkers.Execute`, e Harmony non
  riesce ad applicare una patch a quel metodo (`Method not found: '?'`), prima ancora di arrivare
  al codice del plugin. Gli script non possono correggerlo: il codice del plugin è giusto, è la
  patch che non si può applicare. Serve un aggiornamento del plugin che ottenga lo stesso
  risultato senza quella patch, oppure un aggiornamento di Harmony in Oxide e Carbon.
- **Funzionalità sparite dal gioco.** Se il gioco non ha più una funzionalità, non c'è niente
  da convertire: per esempio un plugin che modifica la sperimentazione al banco di lavoro, che il
  gioco ha rimosso.
- **Sistemi supportati.** Gli script funzionano su Windows x64 e su Linux x86_64 con glibc.
  macOS, i processori ARM e le distribuzioni basate su musl come Alpine non sono supportati. Il
  server su cui girano i file convertiti può essere Linux o Windows, qualunque sia il sistema che
  li converte.

## Release

Ogni versione ha il suo tag git, `vMAJOR.MINOR.PATCH`. Ogni tag inviato a GitHub avvia il
workflow `Release`, che:

- impacchetta i lanciatori, le cartelle `common`, `win`, `linux` e `docs`, i README e
  `LICENSE` in `rust-ferrite-port-<tag>.zip`, un solo zip per entrambi i sistemi;
- lo allega a una release GitHub per quel tag, intitolata `Rust Ferrite Port <tag>`;
- scrive la descrizione della release: prima le novità di quella versione, da
  `.github/changelog/<tag>.md` (che è anche il messaggio del tag annotato), poi
  `.github/release-notes.md`, la parte uguale per ogni versione.

Un tag cancellato e inviato di nuovo ricostruisce la sua release da zero.

## Supporto e contributi

### Un plugin o un'estensione non funziona o non si compila

1. Apri una [issue](https://github.com/scalbox/rust-ferrite-port/issues) su questo repository.
2. Allega il comando eseguito, l'output dello script, l'errore del server e la versione degli
   script: i dettagli sono in
   [Plugin o estensioni che non funzionano](#plugin-o-estensioni-che-non-funzionano).
3. Al posto del plugin o dell'estensione, metti il nome, la versione e il link alla pagina da cui
   l'hai scaricato.

**Non caricare mai nelle issue il plugin o l'estensione, né i suoi file convertiti**, soprattutto se
è a pagamento: una issue è pubblica, e il file appartiene al suo autore.

Se per le prove serve l'originale, te lo chiediamo noi in privato:

- se hai aperto una issue, ti contattiamo da lì per fartelo mandare in privato;
- se ci hai scritto su Discord, con un messaggio privato su Discord.

> **Il file viene usato solo per le prove e poi cancellato.**

### Domande e contatto privato

Per domande, apri una [issue](https://github.com/scalbox/rust-ferrite-port/issues) su questo
repository, oppure scrivimi in privato su Discord, **Scalbox**: <https://scalbox.com/discord>.

### Contributi

> **Cerchiamo volontari per test e sviluppo.**

Come puoi aiutare:

- **Test:** prova plugin ed estensioni convertiti sul tuo server Ferrite, con Oxide o con Carbon, e
  segnala cosa non funziona (vedi
  [Un plugin o un'estensione non funziona o non si compila](#un-plugin-o-unestensione-non-funziona-o-non-si-compila));
- **Sviluppo:** correzioni e nuove funzionalità, in PowerShell e in C#.

Per proporti, apri una issue o scrivimi su Discord, **Scalbox**: <https://scalbox.com/discord>.

## Codice di terzi

I plugin e le estensioni convertiti sono copie modificate del prodotto di qualcun altro:

- usali solo sul tuo server;
- non ridistribuirli;
- riconvertili ogni volta che l'originale viene aggiornato.

## Licenza

[MIT](LICENSE).

## Crediti

Sviluppato con l'aiuto di [Claude Code](https://claude.com/claude-code).
