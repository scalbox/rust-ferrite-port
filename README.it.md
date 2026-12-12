# Rust Ferrite Port

[English](README.md) | **Italiano**

Porta su **Ferrite**, il motore .NET 11 del server dedicato di Rust, i plugin (`.cs`) e le
estensioni (`.dll`) di Oxide e Carbon scritti per Rust basato su Unity.

- Ogni file viene corretto, verificato sugli assembly di Ferrite e scritto in una cartella a
  parte, pronto da copiare sul server.
- Gli script funzionano su **Windows** e su **Linux**, con gli stessi parametri e gli stessi
  risultati.
- Tutto quello che serve agli script viene cercato nel sistema o scaricato al primo utilizzo,
  come copia portatile dentro la cartella del progetto. Su Linux, le poche librerie di sistema
  che mancano vengono installate con il gestore di pacchetti della distribuzione.

> **Stato:** Ferrite e i suoi framework di modding sono in pieno sviluppo, e lo è anche questo
> progetto.
> - **Oxide** per Ferrite: funzionante.
> - **Carbon** per Ferrite: test e sviluppo in fase di completamento.

## Indice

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
- [Parametri](#parametri)
- [Carbon](#carbon)
- [Limitazioni](#limitazioni)
- [Release](#release)
- [Supporto e contributi](#supporto-e-contributi)
- [Codice di terzi](#codice-di-terzi)
- [Crediti](#crediti)

## Cosa fa

Ferrite non ha `UnityEngine`. Riproduce l'API di Unity con gli stessi nomi di tipo nei namespace
`Ferrite.*`: `Ferrite.Vector3`, `Ferrite.GameObject`, `Ferrite.Networking.UnityWebRequest`, e
così via.

Quando Oxide carica un plugin su Ferrite:

- esegue il correttore ufficiale di Ferrite (ModFix) in **modalità ridotta**;
- in pratica, questa aggiunge solo `using Ferrite;` accanto a `using UnityEngine;`;
- un plugin che ha bisogno di qualcosa in più non compila sul server.

I casi più comuni:

- **Nomi Unity scritti per intero.** La modalità ridotta li lascia come sono, e su Ferrite non
  esistono:

  | Nel plugin | Su Ferrite |
  |---|---|
  | `UnityEngine.Time.time` | `Ferrite.Time.time` |
  | `using Object = UnityEngine.Object;` | `using Object = Ferrite.Object;` |

- **API con un'altra firma su Ferrite.** ModFix non le corregge in nessuna modalità:

  | Nel plugin | Su Ferrite |
  |---|---|
  | `UnityWebRequestTexture.GetTexture(url)` | `UnityWebRequestTexture.GetTexture(url, false)` |
  | `FindObjectsOfType(typeof(MyComponent))` | `FindObjectsOfType<MyComponent>()` |

- **ModFix rinuncia al file.** Su alcuni sorgenti si ferma con un errore interno, e il log del
  server dice `ModFix couldn't check this file, which is compiled as it is`: a parte il
  `using Ferrite;` aggiunto da Oxide, il plugin viene compilato senza nessuna correzione.

Questi script colmano il vuoto. Ognuno è disponibile come `.ps1` per Windows e come `.sh` per
Linux:

- **`Convert-PluginToFerrite`**, per i sorgenti dei plugin (`.cs`):
  - esegue ModFix in **modalità completa**, poi corregge quello che ModFix non sa fare;
  - compila il plugin su Ferrite come fa Oxide sul server, e parte dagli errori del compilatore,
    quindi corregge anche i file su cui ModFix ha rinunciato;
  - ricostruisce dentro il plugin i tipi Unity che mancano a Ferrite;
  - segnala quello che resta.
- **`Convert-ExtensionToFerrite`**, per le estensioni compilate (`Oxide.Ext.*.dll`), che
  hanno lo stesso problema e non si caricano:
  - riscrive il binario con Mono.Cecil, così ogni riferimento a Unity punta al gemello Ferrite;
  - controlla che ogni riferimento si risolva;
  - fa verificare il risultato al correttore di Ferrite;
  - prova a caricarlo su .NET 11.

> Non copiare mai le DLL di Unity su un server Ferrite per far partire un'estensione: da quel
> momento nessun plugin compila più, con l'errore `'Vector3' is an ambiguous reference between
> 'Ferrite.Vector3' and 'UnityEngine.Vector3'`.

## Requisiti

- Uno tra:
  - **Windows** 10 o 11, x64;
  - **Linux** x86_64 con glibc e bash: Debian, Ubuntu, Fedora, RHEL e le sue ricompilazioni
    (Rocky, Alma), openSUSE, Arch, e le distribuzioni basate su queste.
- Una connessione internet al primo utilizzo.
- Circa 500 MB di spazio libero per gli strumenti e l'SDK del server.
- Su Linux, solo la prima volta: root o `sudo`, se manca qualche libreria di sistema (vedi
  [Pacchetti di sistema su Linux](#pacchetti-di-sistema-su-linux)).

Non c'è niente da installare a mano:

- PowerShell 7 su .NET 11 e il runtime .NET 11 vengono usati se presenti e scaricati altrimenti
  (vedi [Configurazione automatica](#configurazione-automatica));
- su Windows gli script si possono avviare anche da Windows PowerShell 5.1: si rilanciano da
  soli con il PowerShell giusto;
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
convertiti finiscono in `porting/ferrite-dll` e `porting/ferrite-plugins`.

## Struttura del progetto

```
rust-ferrite-port/
├── Convert-PluginToFerrite.ps1     convertitore dei plugin, lanciatore per Windows
├── Convert-PluginToFerrite.sh      convertitore dei plugin, lanciatore per Linux
├── Convert-ExtensionToFerrite.ps1  convertitore delle estensioni, lanciatore per Windows
├── Convert-ExtensionToFerrite.sh   convertitore delle estensioni, lanciatore per Linux
├── common/                         quello che i due sistemi hanno in comune (da non avviare direttamente)
│   ├── Convert-PluginToFerrite.ps1     il convertitore dei plugin: parametri, guida, passaggi
│   ├── Convert-ExtensionToFerrite.ps1  il convertitore delle estensioni: parametri, guida, passaggi
│   ├── FerritePluginFixer.cs       motore C# del convertitore dei plugin (Roslyn)
│   ├── UnityToFerritePatcher.cs    motore C# del convertitore delle estensioni (Mono.Cecil)
│   ├── shims/                      i tipi Unity ricostruiti dentro i plugin, un .cs per gruppo,
│   │                               e shims.json, i nomi che fanno inserire ogni gruppo
│   ├── FerriteToolchain.ps1        trova o scarica pwsh, il runtime .NET, DepotDownloader
│   ├── FerriteSdk.ps1              scarica gli assembly del server
│   ├── FerriteModFixHost.ps1       carica il correttore ufficiale di Ferrite in un contesto isolato
│   └── FerriteModFixContext.cs     il contesto di caricamento che usa
├── win/
│   └── FerritePlatform.ps1         cosa scaricare e dove cercare su Windows
├── linux/
│   ├── FerritePlatform.ps1         cosa scaricare e dove cercare su Linux
│   └── bootstrap.sh                installa le librerie di sistema mancanti e pwsh
├── docs/
│   └── colors/                     i quadratini colorati della legenda di questo README
└── porting/                        creata al primo utilizzo, ignorata da git
    ├── ferrite-dll/                estensioni convertite (uscita predefinita)
    ├── ferrite-plugins/            plugin convertiti (uscita predefinita)
    ├── sdk/                        assembly del server scaricati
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
l'help, `linux/bootstrap.sh` controlla:

- i comandi `curl`, `tar` e `gzip`, e i certificati delle CA;
- le librerie ICU, OpenSSL (3 o 1.1), zlib, libstdc++ e libgcc.

Se manca qualcosa, lo installa con il gestore di pacchetti che trova: `apt-get` (Debian,
Ubuntu), `dnf` o `yum` (Fedora, RHEL, Rocky, Alma), `zypper` (openSUSE) o `pacman` (Arch).

- Esegue il gestore di pacchetti direttamente se è root, altrimenti tramite `sudo`, che può
  chiederti la password.
- Quando non manca niente non installa niente e non chiede privilegi.
- Se ICU non si può installare, .NET funziona senza, in modalità globalizzazione invariante: ai
  convertitori non serve.
- Alpine e gli altri sistemi basati su musl non sono supportati: DepotDownloader non ha una
  build per loro.

### Strumenti

| Strumento | Perché | Cercato in | Se manca |
|---|---|---|---|
| **PowerShell 7 su .NET 11** | gli script caricano gli assembly di Ferrite, che sono per `net11.0` | l'host corrente, `pwsh` nel sistema, `porting/tools/<sistema>/pwsh` | archivio ufficiale di PowerShell (7.7 o successivo) da GitHub, con controllo SHA-256: lo `.zip` su Windows, il `.tar.gz` su Linux |
| **Runtime .NET 11** | i suoi assembly sono i riferimenti di base per compilare | `DOTNET_ROOT`; `Program Files\dotnet` su Windows; `/usr/share/dotnet`, `/usr/lib/dotnet`, `/usr/lib64/dotnet`, `/opt/dotnet`, `~/.dotnet` su Linux; poi `porting/tools/<sistema>/dotnet` | archivio ufficiale Microsoft, con controllo SHA-512 |
| **DepotDownloader** | scarica da Steam solo le DLL del server, non tutto il server | `porting/tools/<sistema>/depotdownloader` | ultima release da GitHub, per Windows o per Linux (nessun hash pubblicato) |

`<sistema>` è `win-x64` su Windows e `linux-x64` su Linux. Ogni strumento è compilato per un
sistema, quindi ogni sistema tiene i suoi: Windows e Linux possono lavorare sulla stessa cartella
del progetto (Linux in WSL sul disco di Windows, un dual boot, una cartella di rete) senza
sostituirsi gli strumenti a vicenda.

### SDK del server

I convertitori compilano e verificano sugli assembly veri del server. Vengono scaricati in
`porting/sdk`, allo stesso modo su Windows e su Linux:

| SDK | Contenuto | Origine | Dimensione | Usato da |
|---|---|---|---|---|
| `ferrite-linux` | le DLL di `bin` dal branch `new-engine` del server dedicato di Rust | Steam (app 258550), anonimo | ~70 MB | entrambi gli script |
| | la build di Oxide per Ferrite, estratta sopra | `downloads.oxidemod.com` (nessun hash pubblicato) | ~6 MB | entrambi gli script |
| `unity-linux` | le DLL di `RustDedicated_Data/Managed` dal branch `public` | Steam (app 258550), anonimo | ~90 MB | solo lo script delle estensioni |
| | la build di Oxide per Unity (branch `release`), estratta sopra | `downloads.oxidemod.com` (nessun hash pubblicato) | ~13 MB | solo lo script delle estensioni |

- **Perché Oxide per Unity sta nell'SDK Unity:** un'estensione compilata per Unity cita anche
  tipi di Oxide per Unity, come i suoi convertitori Newtonsoft. Senza di essi lo script non può
  sapere cosa siano quei tipi, e li lascia irrisolti. Un SDK scaricato senza Oxide lo riceve
  all'avvio successivo.
- **Altri strumenti inclusi:** Roslyn, il correttore di Ferrite (`Ferrite.Mods.Fix.dll`),
  Mono.Cecil e `Oxide.Publicize` arrivano tutti con questi download.
- **Aggiornamenti:** un SDK già presente viene usato così com'è. Rust e Oxide cambiano spesso:
  aggiungi `-UpdateSdk` per aggiornarlo. Steam invia solo i file cambiati, e Oxide viene
  scaricato di nuovo.

Su **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -UpdateSdk
```

Su **Linux**:

```bash
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -UpdateSdk
```

Lo script dei plugin segue `-ServerPlatform`, il sistema del server e non quello su cui gira lo
script: con `-ServerPlatform Windows` usa invece un SDK `ferrite-windows`.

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

## Colori nell'output

I due convertitori usano gli stessi colori, ognuno con un solo significato:

| Colore | Significato | Esempi |
|---|---|---|
| ![](docs/colors/cyan.svg) Ciano | inizia un file, un passo o un gruppo di segnalazioni di ModFix | `=== MyPlugin.cs`, `Downloading ...`, `Relaunching with ...`, `fixed by the script: 3,` |
| ![](docs/colors/green.svg) Verde | tutto a posto, niente da fare | `Compiles on Ferrite.`, `nothing to do`, `Written: ...`, `Loading on .NET 11 succeeded.` |
| ![](docs/colors/yellow.svg) Giallo | da controllare a mano | `check these by hand`, `[APPROXIMATION]`, `Warning: ...`, una `Note:` su quello che lo script non ha potuto correggere |
| ![](docs/colors/red.svg) Rosso | un errore: il file non funziona, o lo script si è fermato | `Remaining errors (N):`, `Unresolved references on Ferrite`, `Not found: ...` |
| ![](docs/colors/gray.svg) Grigio | un dettaglio | una correzione dello script, una `Note:` su quello che ha fatto, la regola e le righe di una segnalazione di ModFix |
| ![](docs/colors/darkgray.svg) Grigio scuro | un dettaglio secondario | il testo prima (`-`) e dopo (`+`) una correzione, `ModFix said: ...`, `Requires ...` |
| ![](docs/colors/darkcyan.svg) Ciano scuro | un link | la guida di migrazione di Facepunch |

Un plugin o un'estensione senza niente di giallo o di rosso non richiede niente da parte tua. I
colori si vedono solo nel terminale: l'output salvato in un file (`*> log.txt`, `Start-Transcript`,
`| tee log.txt`) non ne ha, quindi cerca nel file le parole della colonna Esempi, come `to review`,
`[APPROXIMATION]` o `Remaining errors`.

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
3. Reindirizza i tipi della libreria di base che su .NET 11 stanno in un assembly diverso da
   quello di Mono.
4. Controlla che ogni riferimento a tipi e membri rimasto si risolva su Ferrite, Oxide e .NET 11.
5. Aggiunge `IgnoresAccessChecksTo` dove l'estensione usa membri non pubblici del gioco: era
   compilata su un Assembly-CSharp reso pubblico, e .NET 11 applica le regole di accesso.
6. Fa controllare il risultato al correttore ufficiale di Ferrite (`ModFix.FixAssembly`), la
   stessa chiamata che fa Oxide quando carica un'estensione.
7. La carica davvero su .NET 11, per scoprire gli errori che emergono solo al caricamento.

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
- **Ferrite**: il verdetto del correttore di Ferrite, il controllo che fa Oxide quando carica
  l'estensione: `accepted as is`, `fixed at load` (cambierebbe ancora qualcosa), `refused` (il
  server non la caricherà), `not checked`.
- **Loading**: se il caricamento su .NET 11 è `succeeded` o `failed`.
- **Degraded**: le chiamate che non hanno un equivalente su Ferrite e non fanno più niente: il
  resto dell'estensione funziona, quelle funzioni no.
- `Conversion time`: il tempo speso sulle DLL, dalla prima all'ultima. Con `-VerifyOnly`
  diventa `Verification time`.
- `Total time`: l'intera esecuzione. Conta anche la preparazione che precede le DLL: trovare o
  scaricare gli strumenti e l'SDK, caricare Mono.Cecil e il correttore di Ferrite. Su Linux
  parte dal launcher `.sh`, quindi conta anche l'installazione dei pacchetti di sistema
  mancanti.

Nessuno dei due tempi viene stampato quando lo script si ferma prima di lavorare sulle DLL: con
l'help, con un parametro sbagliato, o con un `-Path` che non contiene nessuna DLL da convertire.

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

# Scrive l'estensione anche se restano riferimenti irrisolti: il codice che li usa fallisce quando viene eseguito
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

# Scrive l'estensione anche se restano riferimenti irrisolti: il codice che li usa fallisce quando viene eseguito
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

1. Aggiunge `using Ferrite;` accanto a `using UnityEngine;`, come fa Oxide sul server, ma
   all'inizio della riga (`using Ferrite; using UnityEngine;`): Oxide lo cerca solo lì, e
   altrimenti lo aggiungerebbe una seconda volta.
2. Esegue il correttore ufficiale di Ferrite (`ModFix.FixSource`), che riscrive i nomi
   `UnityEngine.*` qualificati in `Ferrite.*`.
3. Compila il plugin su Ferrite e Oxide, con i riferimenti resi pubblici esattamente come fa
   Oxide sul server e gli stessi simboli (`OXIDE`, `RUST`, `FERRITE`, ...).
4. Corregge le patch Harmony che Harmony 3, la versione inclusa in Ferrite, rifiuta al
   caricamento anche se il compilatore non vede niente di sbagliato.
   - *Il caso:* un parametro `__instance` di una classe che non c'entra con quella patchata,
     come `ScientistNPC __instance` in una patch di `TunnelDweller`. Harmony 2 su Unity lo
     accettava.
   - *La correzione:* il parametro diventa della classe patchata.
5. Corregge le ricerche per reflection che su Ferrite non trovano niente perché lì il membro non
   è più pubblico.
   - *Il caso:* `typeof(NPCAutoTurret).GetMethod("Ignore", BindingFlags.Public | BindingFlags.Instance)`
     compila, perché i riferimenti sono resi pubblici, ma a run time restituisce `null`, e
     Harmony si ferma con `Null method for ...`.
   - *La correzione:* lo script aggiunge `| BindingFlags.NonPublic`, ma solo quando i flag del
     plugin non trovano niente nel vero assembly di Ferrite e con `NonPublic` corrisponde
     esattamente un membro. Così una chiamata che funziona non cambia mai, e non viene scelto
     per sbaglio un overload.
   - *Gli altri casi* (due candidati, nessuno, nessun argomento con i flag) vengono segnalati.
6. Fa puntare le righe `// Reference: Unity.Mathematics` e `// Reference: Unity.Burst`
   all'assembly Ferrite che contiene lo stesso namespace (`Ferrite.Mathematics`,
   `Ferrite.Jobs`). Quelle DLL su Ferrite non esistono, e le righe impediscono a Oxide di
   compilare il plugin.
7. Corregge gli errori che riconosce, guardando il tipo reale di ogni simbolo. Per esempio:
   - `GetComponent("Name")`;
   - `UnityWebRequest.Post` con un dizionario o un form multipart;
   - `FindObjectsOfType(typeof(T))`;
   - `FileStorage.Store`;
   - le query di `PhysicsScene`.
8. Ricostruisce dentro il plugin i tipi che Ferrite non ha affatto (i loro sorgenti sono in
   `common/shims`):
   - le sezioni dei form multipart e `DownloadHandlerScript`;
   - `NavMeshObstacle`;
   - la parte di `System.Drawing` usata dai plugin;
   - componenti che sostituiscono `Rigidbody.maxLinearVelocity` e le spinte lineari di
     `ConfigurableJoint` (vedi *Limitazioni*).
9. Ricompila, finché resta qualcosa che sa correggere, poi scrive il file ed elenca gli errori
   rimasti, che vanno guardati a mano.

Il file convertito mantiene **le righe dell'originale ai loro numeri originali**:

- i numeri di riga negli errori del server corrispondono al sorgente;
- ogni correzione resta sulla riga che corregge;
- i tipi che lo script ricostruisce (form multipart, `DownloadHandlerScript`, `NavMeshObstacle`,
  `System.Drawing`, `FerriteMaxLinearVelocity`, `FerriteLinearDrive`) sono l'unico blocco
  aggiunto come righe intere. Vanno dopo l'ultima riga dell'originale, formattati, sotto un
  commento che segna dove finisce l'originale;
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

# Un plugin che usa i tipi di un'estensione (per esempio un'interfaccia fornita dall'estensione)
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -ExtensionDir porting\ferrite-dll

# Un plugin con '// Reference: MyLibrary': -Reference indica la DLL su cui compilare
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -Reference D:\Libraries\MyLibrary.dll

# Plugin per un server che gira su Windows (al primo utilizzo viene scaricato un SDK ferrite-windows)
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ServerPlatform Windows

# Solo le correzioni di questo script, senza il correttore ufficiale di Ferrite
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -NoModFix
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
```

### Leggere il riepilogo

Alla fine lo script stampa una tabella, una riga per plugin, e poi due tempi, in hh:mm:ss:

```
Plugin           Fixes ModFix                              Approximate Errors
------           ----- ------                              ----------- ------
MyPlugin.cs          0                                               0      0
MyOtherPlugin.cs     7 FER2002 x2, FER2003 x2, FER2004 x11           3      0
MyThirdPlugin.cs    12                                               0      2

Conversion time: 00:00:58
Total time:      00:01:20 (setup, downloads and conversion)
```

- `Conversion time`: il tempo speso sui plugin, dal primo all'ultimo.
- `Total time`: l'intera esecuzione. Conta anche la preparazione che precede i plugin: trovare
  o scaricare gli strumenti e l'SDK, rendere pubblici i riferimenti, caricare il correttore di
  Ferrite. Su Linux parte dal launcher `.sh`, quindi conta anche l'installazione dei pacchetti
  di sistema mancanti.

Nessuno dei due tempi viene stampato quando lo script si ferma prima di lavorare sui plugin: con
l'help, con un parametro sbagliato, o con un `-Path` che non contiene nessun plugin da
convertire.

**Chi modifica cosa.** Le parti in gioco sono tre, e solo due modificano il codice:

- **Ferrite**, il server dedicato di Rust su .NET 11, di Facepunch: **non modifica i plugin.**
  - Fornisce solo **ModFix**, il suo correttore ufficiale per il codice scritto per Unity
    (`bin/Ferrite.Mods.Fix.dll`), come libreria che altri chiamano.
  - Il server non lo usa mai da solo sui plugin.
- **Oxide**, il framework dei plugin che gira sul server: **modifica i plugin a ogni
  caricamento.**
  - Chiama il ModFix di Ferrite in **modalità ridotta**: in pratica aggiunge `using Ferrite;` e
    poco altro.
  - Lavora in memoria, sul codice che compila: il file `.cs` sul disco resta com'è.
- **Questo script**, `Convert-PluginToFerrite`, eseguito sul tuo PC: **modifica i plugin una
  volta**, prima che vadano sul server.
  - Chiama lo stesso ModFix di Ferrite in **modalità completa**, che cambia molto di più.
  - Aggiunge correzioni sue, che né Ferrite né Oxide fanno.
  - Scrive il file convertito.

Quindi il riepilogo conta solo il lavoro dello script, in due colonne:

- *ModFix*: quello che ha cambiato il correttore di Ferrite quando lo script l'ha chiamato;
- *Fixes*: le correzioni dello script.

Quello che fa Oxide sul server si aggiunge dopo, al caricamento, e in un plugin convertito trova
poco o niente da cambiare.

Le colonne:

- **Plugin:** il file convertito.
- **Fixes:** le modifiche fatte dallo script stesso:
  - patch Harmony e ricerche per reflection;
  - righe `// Reference:`;
  - gli errori di compilazione che riconosce;
  - i tipi ricostruiti in fondo al file (il blocco e il suo `using static` contano uno
    ciascuno);
  - i nomi `UnityEngine.*` qualificati lasciati dal correttore di Ferrite.

  Queste correzioni esistono solo nel file convertito. Se sul server si mette il plugin
  originale, non convertito, Oxide non ne fa nessuna: per questo un plugin così spesso lì non
  compila.
- **ModFix:** le modifiche fatte dal correttore di Ferrite, chiamato dallo script in modalità
  completa, raggruppate per regola. `FER2004 x11` vuol dire che quella regola è stata applicata
  11 volte. Vuota quando non c'era niente da cambiare, o quando il correttore ha rinunciato al
  file (il dettaglio lo dice).
- **Approximate:** quante delle *Fixes* compilano ma non si comportano esattamente come su Unity
  (vedi *Limitazioni*). Vanno provate in gioco.
- **Errors:** gli errori di compilazione rimasti dopo la conversione. Sopra 0 il plugin non
  compila ancora e va guardato a mano, e lo script termina con exit code 1.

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
  ha ancora 2 errori: non compila ancora. Una causa frequente è un plugin dichiarato con
  `// Requires:` che lo script non ha trovato: indicalo con `-With`.

Sopra la tabella, un blocco che inizia con `=== MyPlugin.cs` dà il dettaglio di ogni plugin:

- `Requires MyLibrary -> D:\Plugins\MyLibrary.cs`: i plugin richiesti usati per la verifica,
  anche quelli che a loro volta richiedono (`Requires MyBase (through MyLibrary) -> ...`);
- `ModFix Ferrite: FER2004 x11`: le regole applicate dal correttore di Ferrite;
- `ModFix Ferrite reports: N, M to review`: quello che il correttore di Ferrite ha segnalato senza
  cambiarlo (vedi sotto);
- `ModFix couldn't check this file`: ha rinunciato al file. Le correzioni dello script vengono
  fatte lo stesso;
- ogni correzione dello script: la riga, cosa fa, `[APPROXIMATION]` dove serve, il testo che ha
  tolto (`-`) e quello che ha messo al suo posto (`+`). Si vede solo il testo cambiato, non la
  riga intera; una correzione che aggiunge soltanto scrive `- (nothing removed)`, una che toglie
  soltanto scrive `+ (nothing added)`. Il riepilogo omette il `global::` che lo script scrive nel
  file davanti ai nomi che aggiunge, e taglia con `...` un testo più lungo di 160 caratteri: il
  file contiene il testo completo;
- le righe `Note:`: in grigio quello che lo script ha fatto, per esempio quando ha aggiunto
  `using Ferrite;`; in giallo quello che non ha potuto correggere, per esempio una chiamata di
  reflection che su Ferrite restituisce null;
- `Compiles on Ferrite.`, oppure `Remaining errors (N):` con riga, colonna, codice e messaggio di
  ogni errore.

ModFix guarda il plugin originale, prima delle correzioni dello script, quindi una parte di quello
che segnala è già sistemata nel file convertito. Lo script verifica ogni segnalazione lì, sulla sua
riga, e divide le segnalazioni in gruppi:

```
=== MyPlugin.cs
    ModFix Ferrite reports: 3, 1 to review
      to review: 1, check these by hand
        ModFix warns this code may not work, or may work differently, on Ferrite.
        FER2028, line 930
          ModFix said: An exception thrown in this async void method ends the server process on
          .NET; Mono only logged it. Catch exceptions inside it: wrap its body, or each iteration
          of its loop, in try/catch and log.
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
    modo diverso, su .NET. Leggi il messaggio e controlla il codice a mano.
  - **fixed by the script** (verde): ModFix ha solo segnalato questi problemi reali, senza
    cambiare il codice; lo script li ha corretti, riscrivendo quel codice o ricostruendo il tipo
    che usa. Non c'è niente da fare.
  - **already on Ferrite's server** (verde): ModFix dice che il nome manca, ma il server ce l'ha,
    nell'assembly tra parentesi, e la riga compila. Non c'è niente da fare.
- Sotto ogni gruppo, la regola e le righe in cui è stata trovata (grigio). Le segnalazioni con la
  stessa regola e lo stesso messaggio sono scritte una volta sola, seguite da tutte le righe in cui
  sono state trovate.
- Poi `ModFix said:` con il messaggio di ModFix (grigio scuro), e il link alla guida di migrazione
  di Facepunch (ciano scuro), quindi il suo consiglio resta sempre.

### A cosa serve -ExtensionDir

- L'SDK scaricato contiene solo Rust e Oxide, nessuna estensione di terzi.
- Un plugin che usa i tipi di un'estensione senza di essa non compila.
- Per questo `-ExtensionDir` passa le estensioni che girano davvero sul server, di solito quelle
  convertite in `porting/ferrite-dll`.

Con `-FerriteRoot` che punta a un server vero:

- vengono passate anche le estensioni trovate lì, e quelle in `-ExtensionDir` sostituiscono
  quelle con lo stesso nome;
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

Poi, sul server:

- il contenuto di `porting/ferrite-dll` va dove il server tiene le estensioni: la cartella di
  Oxide, accanto a `Oxide.Core.dll`, oppure `.aio-ferrite/extensions` sull'egg AIO Pterodactyl;
- il contenuto di `porting/ferrite-plugins` va nella cartella dei plugin di Oxide.

Su Linux gli script possono girare anche sulla macchina stessa del server: vedi
[Convertire su un server Linux](#convertire-su-un-server-linux).

### Tutto in cartelle a scelta

Di base tutto finisce nella cartella `porting` del progetto. Per tenere altrove i file
convertiti, l'SDK del server e gli strumenti, indica tutti i percorsi nel comando:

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

Sulla macchina Linux di un server Ferrite con Oxide, gli script possono lavorare direttamente
sulle cartelle del server:

- `-FerriteRoot` verifica tutto sul server stesso, quindi per questo non viene scaricato niente,
  e i plugin compilano sulle estensioni che il server ha davvero;
- `-OutputPath` scrive i file convertiti dove Oxide li carica.

Tieni gli originali Unity in una cartella a parte, fuori dal server: i file convertiti prendono
il loro posto.

```bash
# 1. Le estensioni, scritte accanto a Oxide.Core.dll
./Convert-ExtensionToFerrite.sh -Path /home/rust/unity/extensions -FerriteRoot /home/rust/server -OutputPath /home/rust/server/oxide/.oxide

# 2. I plugin, verificati sul server e sulle estensioni appena scritte, nella cartella dei plugin di Oxide
./Convert-PluginToFerrite.sh -Path /home/rust/unity/plugins -With /home/rust/unity/plugins/libraries -FerriteRoot /home/rust/server -OutputPath /home/rust/server/oxide/plugins
```

Oxide carica le estensioni solo all'avvio del server: riavvialo dopo il passo 1.

## Parametri

I parametri sono gli stessi per il lanciatore `.ps1` e per quello `.sh` di ogni script.

- I nomi non distinguono maiuscole e minuscole, e bastano le prime lettere quando nessun altro
  parametro inizia allo stesso modo: `-outputpath` è `-OutputPath`, `-h` è `-Help`.
- Su Linux i lanciatori `.sh` accettano anche lo stile GNU: `--output-path /x` o
  `--output-path=/x` per `-OutputPath /x`, `--help` per `-Help`.

| Parametro | Script | Significato |
|---|---|---|
| `-Path` | entrambi | file o cartelle da convertire; più voci separate da virgole |
| `-OutputPath` | entrambi | dove scrivere; predefinito `porting/ferrite-dll` o `porting/ferrite-plugins` |
| `-FerriteRoot` | entrambi | un server Ferrite con Oxide, al posto dell'SDK scaricato |
| `-SdkDir` | entrambi | dove scaricare l'SDK del server; predefinito `porting/sdk` |
| `-UpdateSdk` | entrambi | aggiorna l'SDK scaricato prima di convertire |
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

L'help completo di ogni script, con tutte le regole di correzione, su **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Help
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Help
```

Su **Linux**:

```bash
./Convert-ExtensionToFerrite.sh --help
./Convert-PluginToFerrite.sh --help
```

L'help non cambia niente nel sistema: non installa pacchetti e non scarica niente, anche su
Linux.

## Carbon

- Carbon esegue plugin ed estensioni di Oxide, quindi i file prodotti da questi script
  dovrebbero funzionare anche su Carbon per Ferrite.
- I test su Carbon e il relativo sviluppo sono in fase di completamento.
- Fino ad allora gli script scaricano e compilano solo su Oxide per Ferrite, non su Carbon.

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
      fanno in molti, non lo cerca e non lo aggiunge mai più.
    - *Stesso limite, nessun lavoro:* impostare il limite che il corpo ha già non cambia niente.
    - *Costo:* una lettura e un confronto per passo della fisica per ogni corpo con un limite. I
      corpi senza limite non costano niente: il componente resta spento.
  - `NavMeshObstacle` è un componente vuoto che non modifica la navmesh: Ferrite non ha modo di
    cambiare la navmesh mentre il server gira.
- **Spinte lineari di `ConfigurableJoint`.** Il `ConfigurableJoint` di Ferrite non espone
  `xDrive`, `yDrive` e `zDrive`, ma il suo giunto PhysX le ha. Un piccolo componente aggiunto al
  giunto, `FerriteLinearDrive`, le applica con lo stesso codice che Ferrite usa per le spinte
  angolari, quindi si comportano come su Unity.
  - *Membri privati:* quel codice è privato di Ferrite (`Joint._px`, `ConfigurableJoint.Drive`).
    Se un aggiornamento di Ferrite lo rinomina, il plugin convertito smette di compilare e lo
    dice; non fallisce mai in silenzio. Riconvertirlo recepisce la modifica, appena lo script la
    supporta.
  - *Giunti ricostruiti:* ogni tanto Ferrite ricostruisce il giunto nativo senza le spinte
    lineari, per esempio quando cambia il corpo collegato. Finché una spinta agisce, il
    componente se ne accorge al passo successivo della fisica e riapplica le spinte.
  - *Nessuna spinta, nessun lavoro:* una spinta senza molla e senza smorzamento non spinge
    niente, come su Unity, e non aggiunge nessun componente. Impostare la spinta che il giunto
    ha già non cambia niente.
  - *Costo:* un confronto per passo della fisica per ogni giunto con una spinta attiva, e una
    chiamata al motore fisico solo quando una spinta cambia o il giunto viene ricostruito.
- **Funzioni sparite dal gioco.** Se il gioco non ha più una funzione, non c'è niente da
  convertire: per esempio un plugin che modifica la sperimentazione al banco di lavoro, che il
  gioco ha rimosso.
- **Sistemi supportati.** Gli script funzionano su Windows x64 e su Linux x86_64 con glibc.
  macOS, i processori ARM e le distribuzioni basate su musl come Alpine non sono supportati. Il
  server su cui girano i file convertiti può essere Linux o Windows, qualunque sia il sistema che
  li converte.

## Release

Ogni versione ha il suo tag git, `vMAJOR.MINOR.PATCH`. Ogni tag inviato a GitHub avvia il
workflow `Release`, che:

- impacchetta i lanciatori, le cartelle `common`, `win`, `linux` e `docs` e i README in
  `rust-ferrite-port-<tag>.zip`, un solo zip per entrambi i sistemi;
- lo allega a una release GitHub con lo stesso nome;
- scrive la descrizione della release: prima le novità di quella versione, da
  `.github/changelog/<tag>.md` (che è anche il messaggio del tag annotato), poi
  `.github/release-notes.md`, la parte uguale per ogni versione.

Un tag cancellato e inviato di nuovo ricostruisce la sua release da zero.

## Supporto e contributi

- **Problemi o domande:** apri una [issue](https://github.com/scalbox/rust-ferrite-port/issues),
  con il comando eseguito e l'output dello script.
- **Contatto privato:** scrivi a **Scalbox** su Discord: <https://scalbox.com/discord>.
- **Contributi:** chi vuole aiutare con test e sviluppo è il benvenuto. Scrivi in una issue o su
  Discord.

## Codice di terzi

I plugin e le estensioni convertiti sono copie modificate del prodotto di qualcun altro:

- usali solo sul tuo server;
- non ridistribuirli;
- riconvertili ogni volta che l'originale viene aggiornato.

## Crediti

Sviluppato con l'aiuto di [Claude Code](https://claude.com/claude-code).
