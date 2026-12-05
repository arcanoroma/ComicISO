## ComicISO Editor e Reader 1.0.0

Prima release desktop con gli aggiornamenti dell'Editor e del Reader.

### Novità

- Nuova interfaccia scura condivisa: Inter, icone Lucide, pannelli arrotondati, superfici acrylic dove disponibili e accenti blu/viola/ciano.
- Controlli finestra per chiudere, ridurre a icona e ingrandire/ripristinare.
- Riordino delle pagine trascinando le card nel pannello sinistro.
- Navigazione con la rotella: resistenza al bordo, pagina successiva dall'alto e precedente dal basso; la posizione resta ferma fino alla fine del gesto.
- Zoom con Ctrl + rotella anche nel Reader; vista pagina intera o a tutta larghezza.
- Originali intatti: trascrizioni correggibili, riempimento dei contorni e traduzioni composti solo in memoria.
- Feedback con il solo cursore di attesa durante ricerca contorni, OCR e traduzione.
- ID dei contorni nascosti e tag lingua più arrotondati.
- 12 font integrati, inclusi Bad Comic e Balsamiq Sans, con i relativi avvisi di licenza.
- Fumetto dimostrativo di 12 tavole incluso in entrambe le applicazioni e demo multilingua nel Reader.

### Download

I pacchetti **Editor** e **Reader** sono separati e includono il runtime .NET: non occorre installare .NET a parte.

| Sistema | Pacchetto |
|---|---|
| Windows 10/11 x64 | `win-x64.zip` |
| Linux x64 | `linux-x64.tar.gz` |
| macOS 15+ Intel | `osx-x64.zip` |
| macOS 15+ Apple Silicon | `osx-arm64.zip` |

Estrarre tutto il pacchetto prima di avviare l'applicazione. Su Windows aprire `ComicISO.Editor.exe` o `ComicISO.Reader.Desktop.exe`; su macOS aprire il bundle `.app`; su Linux avviare l'eseguibile dalla cartella estratta in un ambiente desktop con le normali dipendenze Avalonia/fontconfig.

I bundle macOS hanno firma ad hoc e non sono notarizzati con un account Apple Developer. OCR e traduzione richiedono i provider e la configurazione previsti nell'Editor; il Reader usa le traduzioni già contenute nel `.ciso`.

Ogni archivio ha il proprio file SHA256. Le build eseguono i test del progetto e una verifica dell'eseguibile pubblicato, delle 12 immagini demo, dei font incorporati dell'Editor e del rendering nativo.

### Licenze e sorgenti

Editor e Reader: GPL-3.0. Sorgenti corrispondenti disponibili in questa release tramite gli archivi **Source code** del tag `v1.0.0`. I pacchetti comprendono le licenze dei componenti e dei font.

Le [specifiche del formato](https://github.com/arcanoroma/ComicISO/blob/main/docs/FORMAT_SPEC.md) e i componenti condivisi Format/Rendering sono MIT. Per integrare il formato in applicazioni proprie è disponibile separatamente l'[SDK nativo C/C++ Windows x64](https://github.com/arcanoroma/ComicISO/releases/tag/sdk-v1.0.0), anch'esso MIT.
