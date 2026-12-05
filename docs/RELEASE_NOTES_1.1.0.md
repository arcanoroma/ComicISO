## ComicISO 1.1.0 — NativeAOT

### Correzioni e novità

- **Finestre trascinabili:** corretta la barra superiore condivisa da Editor e Reader. Anche gli spazi vuoti permettono di spostare la finestra; i pulsanti restano cliccabili.
- **Reader multiformato:** apertura diretta di `.ciso`, `.cbz`, `.cbr` (RAR) e `.pdf`, anche tramite argomento da riga di comando.
- Gli archivi immagini mantengono i byte originali e l'ordine naturale delle pagine; i PDF vengono rasterizzati in memoria. Nessuna conversione viene salvata sul file di origine.
- Apertura in background e gestione degli errori senza chiudere il Reader.
- Serializzazione delle sessioni e delle impostazioni compatibile con AOT; traduzioni e controlli dell'interfaccia non richiedono generazione di codice durante l'esecuzione.
- OCR tramite l'API C nativa di Tesseract, con modelli italiano e inglese incorporati. Su Linux/macOS l'OCR richiede la libreria Tesseract di sistema.

### Eseguibili nativi

Editor e Reader sono compilati con **.NET NativeAOT**, senza CLR/JIT da installare o distribuire. Ogni applicazione contiene un solo eseguibile; le librerie native e i modelli sono incorporati e vengono estratti in una cache dell'utente al primo avvio. Le versioni della cache sono separate e i contenuti vengono verificati tramite SHA256.

- **Windows x64:** scaricare direttamente l'`.exe` di Editor o Reader; non occorre una cartella di DLL accanto all'eseguibile.
- **Linux x64:** l'archivio `.tar.gz` contiene un solo eseguibile nativo, con documentazione e licenze. Restano necessarie le normali librerie di sistema dell'ambiente desktop.
- **macOS 15+ Intel / Apple Silicon:** il bundle `.app` contiene un solo eseguibile nativo. Firma ad hoc; non notarizzato con un account Apple Developer.

Le build verificano il formato PE/ELF/Mach-O e, su Windows, l'assenza dell'header CLR. Ogni eseguibile viene provato da una cartella vuota con una cache nuova, senza DLL adiacenti, eseguendo controlli su rendering, formati del Reader e salvataggio/OCR dell'Editor. Ogni download ha il proprio checksum SHA256.

La release conserva il tema scuro, il riordino delle card, Ctrl + rotella, la resistenza al cambio pagina e il lettering tradotto composto in memoria.

Editor/Reader: GPL-3.0; sorgenti corrispondenti negli archivi **Source code** del tag `v1.1.0`. Il motore condiviso e l'[SDK C/C++](https://github.com/arcanoroma/ComicISO/releases/tag/sdk-v1.0.0) restano MIT.
