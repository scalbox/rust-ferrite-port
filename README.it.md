# Rust Ferrite Port

[English](README.md) | **Italiano**

Porta su **Ferrite**, il motore .NET 11 del server dedicato di Rust, i plugin (`.cs`) e le
estensioni (`.dll`) di Oxide e Carbon scritti per Rust basato su Unity.

- Ogni file viene corretto, verificato sugli assembly di Ferrite e scritto in una cartella a
  parte, pronto da copiare sul server.
- Tutto quello che serve agli script viene cercato nel sistema o scaricato al primo utilizzo,
  come copia portatile dentro la cartella del progetto.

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
  - [Strumenti](#strumenti)
  - [SDK del server](#sdk-del-server)
  - [Usare un proprio server](#usare-un-proprio-server)
- [Convertire le estensioni](#convertire-le-estensioni)
- [Convertire i plugin](#convertire-i-plugin)
  - [Leggere il riepilogo](#leggere-il-riepilogo)
  - [A cosa serve -ExtensionDir](#a-cosa-serve--extensiondir)
- [Procedura completa](#procedura-completa)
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
- un plugin che ha bisogno di qualcosa in più sul server non compila.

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

Questi script colmano il vuoto:

- **`Convert-PluginToFerrite.ps1`**, per i sorgenti dei plugin (`.cs`):
  - esegue ModFix in **modalità completa**, poi corregge quello che ModFix non sa fare;
  - compila il plugin su Ferrite come fa Oxide sul server, e parte dagli errori del compilatore,
    quindi corregge anche i file su cui ModFix ha rinunciato;
  - ricostruisce dentro il plugin i tipi Unity che mancano a Ferrite;
  - segnala quello che resta.
- **`Convert-ExtensionToFerrite.ps1`**, per le estensioni compilate (`Oxide.Ext.*.dll`), che
  hanno lo stesso problema e non si caricano:
  - riscrive il binario con Mono.Cecil, così ogni riferimento a Unity punta al gemello Ferrite;
  - controlla che ogni riferimento si risolva;
  - fa verificare il risultato al correttore di Ferrite;
  - prova a caricarlo su .NET 11.

> Non copiare mai le DLL di Unity su un server Ferrite per far partire un'estensione: da quel
> momento nessun plugin compila più, con l'errore `'Vector3' is an ambiguous reference between
> 'Ferrite.Vector3' and 'UnityEngine.Vector3'`.

## Requisiti

- Windows 10 o 11, x64.
- Una connessione internet al primo utilizzo.
- Circa 500 MB di spazio libero per gli strumenti e l'SDK del server.

Non c'è niente da installare a mano:

- PowerShell 7 su .NET 11 e il runtime .NET 11 vengono usati se presenti e scaricati altrimenti
  (vedi [Configurazione automatica](#configurazione-automatica));
- gli script si possono avviare anche da Windows PowerShell 5.1: si rilanciano da soli con il
  PowerShell giusto.

## Come ottenere gli script

Scarica lo zip dell'ultima versione dalla pagina
[Releases](https://github.com/scalbox/rust-ferrite-port/releases) ed estrailo, oppure clona il
repository:

```powershell
git clone https://github.com/scalbox/rust-ferrite-port.git
```

Windows segna i file di uno zip scaricato come provenienti da internet, e PowerShell potrebbe
rifiutarsi di eseguirli. Sbloccali una volta, dalla cartella estratta:

```powershell
Get-ChildItem -Recurse | Unblock-File
```

Se puoi, tieni il progetto fuori dalle cartelle sincronizzate come Dropbox o OneDrive: la
cartella `porting` contiene alcune centinaia di MB di file scaricati.

## Avvio rapido

Dalla cartella del progetto:

```powershell
# Prima le estensioni: i plugin che usano tipi delle estensioni vengono verificati su quelle convertite
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

# Poi i plugin
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ExtensionDir porting\ferrite-dll
```

Il primo avvio scarica quello che manca (strumenti e SDK del server) e lo dice. I file
convertiti finiscono in `porting\ferrite-dll` e `porting\ferrite-plugins`.

## Struttura del progetto

```
rust-ferrite-port/
├── Convert-PluginToFerrite.ps1     convertitore dei plugin
├── Convert-ExtensionToFerrite.ps1  convertitore delle estensioni
├── lib/                            funzioni di supporto, incluse dai convertitori (non si avviano da sole)
│   ├── FerriteToolchain.ps1        trova o scarica pwsh, il runtime .NET, DepotDownloader
│   ├── FerriteSdk.ps1              scarica gli assembly del server
│   └── FerriteModFixHost.ps1       carica il correttore ufficiale di Ferrite in un contesto isolato
└── porting/                        creata al primo utilizzo, ignorata da git
    ├── ferrite-dll/                estensioni convertite (uscita predefinita)
    ├── ferrite-plugins/            plugin convertiti (uscita predefinita)
    ├── sdk/                        assembly del server scaricati
    └── tools/                      strumenti portatili scaricati
```

- La cartella `lib` deve restare accanto ai due convertitori.
- Non modificare a mano i file in `porting\ferrite-*`: la conversione successiva li sovrascrive.
  Modifica l'originale e riesegui lo script.

## Configurazione automatica

- Ogni script cerca quello che gli serve e scarica solo quello che manca, in `porting`.
- Nel sistema non viene installato niente.
- Per ripartire da zero, cancella la cartella `porting\tools` o `porting\sdk`.

### Strumenti

| Strumento | Perché | Cercato in | Se manca |
|---|---|---|---|
| **PowerShell 7 su .NET 11** | gli script caricano gli assembly di Ferrite, che sono per `net11.0` | l'host corrente, `pwsh` nel sistema, `porting\tools\pwsh` | zip ufficiale di PowerShell (7.7 o successivo) da GitHub, con controllo SHA-256 |
| **Runtime .NET 11** | i suoi assembly sono i riferimenti di base per compilare | `Program Files\dotnet`, `porting\tools\dotnet` | zip ufficiale Microsoft, con controllo SHA-512 |
| **DepotDownloader** | scarica da Steam solo le DLL del server, non tutto il server | `porting\tools\depotdownloader` | ultima release da GitHub (nessun hash pubblicato) |

### SDK del server

I convertitori compilano e verificano sugli assembly veri del server. Vengono scaricati in
`porting\sdk`:

| SDK | Contenuto | Origine | Dimensione | Usato da |
|---|---|---|---|---|
| `ferrite-linux` | le DLL di `bin` dal branch `new-engine` del server dedicato di Rust | Steam (app 258550), anonimo | ~70 MB | entrambi gli script |
| | la build di Oxide per Ferrite, estratta sopra | `downloads.oxidemod.com` (nessun hash pubblicato) | ~6 MB | entrambi gli script |
| `unity-linux` | le DLL di `RustDedicated_Data\Managed` dal branch `public` | Steam (app 258550), anonimo | ~90 MB | solo lo script delle estensioni |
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

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -UpdateSdk
```

Lo script dei plugin segue `-ServerPlatform`: con `-ServerPlatform Windows` usa invece un SDK
`ferrite-windows`.

### Usare un proprio server

Per verificare su un server installato invece che sull'SDK scaricato, indica il server agli
script. Per quello che fornisci tu non viene scaricato niente.

```powershell
# Un server Ferrite con Oxide installato: la cartella che contiene bin e oxide
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -FerriteRoot D:\Server

# Lo script delle estensioni vuole anche la cartella Managed di un server Rust basato su Unity con Oxide installato
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -FerriteRoot D:\Server -UnityManaged D:\UnityServer\RustDedicated_Data\Managed
```

## Convertire le estensioni

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions
```

Prende ogni `Oxide.Ext.*.dll` della cartella (non delle sottocartelle) e lo scrive, con lo
stesso nome, in `porting\ferrite-dll`. Per ogni DLL lo script:

1. Porta al livello principale i tipi che un offuscatore ha annidato dentro `<Module>`: Mono li
   accetta, .NET 11 rifiuta tutto il file.
2. Fa puntare ogni riferimento a Unity al tipo Ferrite equivalente. I tipi Unity senza un
   gemello Ferrite diventano `System.Object`, e le chiamate che li usano non fanno più niente.
3. Sposta i tipi della libreria di base che su .NET 11 stanno in un assembly diverso da Mono.
4. Controlla che ogni riferimento a tipi e membri rimasto si risolva su Ferrite, Oxide e .NET 11.
5. Aggiunge `IgnoresAccessChecksTo` dove l'estensione usa membri non pubblici del gioco: era
   compilata su un Assembly-CSharp reso pubblico, e .NET 11 applica le regole di accesso.
6. Fa controllare il risultato al correttore ufficiale di Ferrite (`ModFix.FixAssembly`), la
   stessa chiamata che fa Oxide quando carica un'estensione.
7. La carica davvero su .NET 11, per scoprire gli errori che emergono solo al caricamento.

Nel riepilogo finale, la colonna **Degraded** conta le chiamate che non hanno un equivalente su
Ferrite e non fanno più niente: il resto dell'estensione funziona, quelle funzioni no.

Altri esempi:

```powershell
# Tutte le estensioni di una cartella, scritte in un'altra cartella
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -OutputPath D:\Patch

# Più cartelle insieme, separate da virgole
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions,D:\MoreExtensions

# Una sola estensione, in un file a scelta
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions\Oxide.Ext.MyExtension.dll -OutputPath D:\Patch\Oxide.Ext.MyExtension.dll

# Ricontrolla le DLL convertite, senza scrivere niente
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path porting\ferrite-dll -VerifyOnly
```

## Convertire i plugin

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs
```

Scrive `porting\ferrite-plugins\MyPlugin.cs`. Per ogni plugin lo script:

1. Aggiunge `using Ferrite;` accanto a `using UnityEngine;`, come fa Oxide sul server.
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
8. Ricostruisce dentro il plugin i tipi che Ferrite non ha affatto:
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

Altri esempi:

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
```

### Leggere il riepilogo

Alla fine lo script stampa una tabella, una riga per plugin:

```
Plugin           Fixes ModFix                              Approximate Errors
------           ----- ------                              ----------- ------
MyPlugin.cs          0                                               0      0
MyOtherPlugin.cs     7 FER2002 x2, FER2003 x2, FER2004 x11           3      0
MyThirdPlugin.cs    12                                               0      2
```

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
- **Questo script**, `Convert-PluginToFerrite.ps1`, eseguito sul tuo PC: **modifica i plugin una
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

- `Requires MyLibrary -> D:\Plugins\MyLibrary.cs`: i plugin richiesti usati per la verifica;
- `ModFix Ferrite: FER2004 x11`: le regole applicate dal correttore di Ferrite;
- `ModFix Ferrite, to review: ...`: quello che ha segnalato senza cambiarlo;
- `ModFix couldn't check this file`: ha rinunciato al file. Le correzioni dello script vengono
  fatte lo stesso;
- ogni correzione dello script: la riga, cosa fa, `[APPROXIMATION]` dove serve, e il testo prima
  (`-`) e dopo (`+`);
- le righe `Note:`, per esempio quando è stato aggiunto `using Ferrite;`;
- `Compiles on Ferrite.`, oppure `Remaining errors (N):` con riga, colonna, codice e messaggio di
  ogni errore.

### A cosa serve -ExtensionDir

- L'SDK scaricato contiene solo Rust e Oxide, nessuna estensione di terzi.
- Un plugin che usa i tipi di un'estensione senza di essa non compila.
- Per questo `-ExtensionDir` passa le estensioni che girano davvero sul server, di solito quelle
  convertite in `porting\ferrite-dll`.

Con `-FerriteRoot` che punta a un server vero:

- vengono passate anche le estensioni trovate lì, e quelle in `-ExtensionDir` sostituiscono
  quelle con lo stesso nome;
- se un'estensione su quel server è ancora una build Unity, ogni plugin che usa i suoi tipi
  fallisce con `CS0012` su `UnityEngine.*`. Lo script avvisa quando ne trova una.

## Procedura completa

```powershell
# 1. Le estensioni
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

# 2. I plugin, verificati sulle estensioni appena convertite
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -With D:\Plugins\Libraries -ExtensionDir porting\ferrite-dll
```

Poi, sul server:

- il contenuto di `porting\ferrite-dll` va dove il server tiene le estensioni: la cartella di
  Oxide, accanto a `Oxide.Core.dll`, oppure `.aio-ferrite/extensions` sull'egg AIO Pterodactyl;
- il contenuto di `porting\ferrite-plugins` va nella cartella dei plugin di Oxide.

## Parametri

| Parametro | Script | Significato |
|---|---|---|
| `-Path` | entrambi | file o cartelle da convertire; più voci separate da virgole |
| `-OutputPath` | entrambi | dove scrivere; predefinito `porting\ferrite-dll` o `porting\ferrite-plugins` |
| `-FerriteRoot` | entrambi | un server Ferrite con Oxide, al posto dell'SDK scaricato |
| `-SdkDir` | entrambi | dove scaricare l'SDK del server; predefinito `porting\sdk` |
| `-UpdateSdk` | entrambi | aggiorna l'SDK scaricato prima di convertire |
| `-ToolsDir` | entrambi | dove scaricare gli strumenti portatili; predefinito `porting\tools` |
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

L'help completo di ogni script, con tutte le regole di correzione (in inglese):

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Help
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Help
```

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
- **Solo Windows.** Gli script e gli strumenti che scaricano sono per Windows x64. Il server su
  cui girano i file convertiti può essere Linux o Windows.

## Release

Ogni versione ha il suo tag git, `vMAJOR.MINOR.PATCH`. Ogni tag inviato a GitHub avvia il
workflow `Release`, che:

- impacchetta gli script, `lib` e i README in `rust-ferrite-port-<tag>.zip`;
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
