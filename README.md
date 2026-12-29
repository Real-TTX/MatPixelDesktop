# MatPixel (Desktop)

MatPixel für Windows, macOS und Linux: ein Bildeditor mit Ebenen, derselbe wie [MatPixel](https://github.com/Real-TTX/MatPixel) im Browser. Geöffnet und gespeichert wird direkt in deinen Ordnern, auch auf einem NAS, ohne Server und ohne Internet. Wer will, verbindet einen MatPixel-Server, MatCloud oder MatPhoto.

![Der Editor: Werkzeuge links, Farbe und Ebenen rechts](docs/images/editor-light.png)

| | |
| --- | --- |
| ![Kurven als eigene Ebene](docs/images/adjust-dark.png) | ![Die Startseite](docs/images/start-light.png) |

| Variante | Repo |
| --- | --- |
| MatPixel im Browser | [Real-TTX/MatPixel](https://github.com/Real-TTX/MatPixel) |
| **MatPixel für Windows und macOS** | dieses |

## Laden

[Neueste Version](https://github.com/Real-TTX/MatPixelDesktop/releases/tag/release-channel): unter Windows `MatPixelSetup.exe`, auf dem Mac `MatPixel-macOS-arm64.dmg` (Apple Silicon) oder `MatPixel-macOS-x64.dmg` (Intel). Die Mac-App ist noch nicht bei Apple beglaubigt; beim ersten Mal unter Systemeinstellungen › Datenschutz & Sicherheit „Dennoch öffnen“ wählen.

- **Linux** (x64): `MatPixel-linux-x64.tar.gz` entpacken und `./install.sh` starten – ohne Root-Rechte; `./install.sh --remove` entfernt es wieder.

## Was die App mehr kann als der Browser

- **Dateien direkt**: öffnen, speichern, „Öffnen mit“ aus dem Explorer oder Finder. Gespeichert wird in eine neue Datei, die erst am Ende an die Stelle der alten tritt.
- **NAS**: Ein verbundener Ordner zeigt seine neuesten Bilder auf der Startseite. Ändert jemand anders eine offene Datei, sagt MatPixel es und überschreibt nichts.
- **Verbindungen**: Bilder auf deinem MatPixel-Server und im Drive von MatCloud öffnen und dort speichern, mit Ordnern, Suche und Links. Angemeldet wird im Browser, die App sieht kein Passwort.
- **MatPhoto**: Ein Foto wird entwickelt geöffnet, das fertige Bild liegt als Kopie im selben Album, das Original bleibt. Auch Fotos, die MatPhoto Desktop zum Bearbeiten schickt, kommen so zurück.
- **Auf jedem Computer gleich**: Mit MatCloud wandern die Einstellungen der Werkzeuge und die Liste der Verbindungen mit, nie die Anmeldungen.
- **HEIC, HEIF und TIFF** lesen, **WebP** schreiben (Qualität 100 ist verlustfrei), Bilder aus der Zwischenablage und dorthin, die installierten Schriften.
- **Offene Bilder bleiben**: Beim Beenden wird nichts gefragt. Was offen war, auch ungespeichert, ist beim nächsten Start wieder da, ebenso nach einem Absturz.

## Aufbau

| Ordner | Inhalt |
| --- | --- |
| `external/MatPixel` | MatPixel als Submodul: der Editor und seine Texte. Hier wird nichts daran geändert. |
| `src/MatPixelDesktop.Core` | der lokale Dienst für den Editor (`Editor`), Dateien (`Storage`), Verbindungen (`Places`; `MatCloud/` ist eine Kopie des Vertrags), Formate (`Imaging`), Installation und Updates (`Business`); keine Oberfläche |
| `src/MatPixelDesktop` | Fenster (Avalonia; `MatDesktop/` ist eine Kopie und wird hier nicht geändert) und der Browser darin: WebView2 oder WKWebView |

Alles um das Bild herum (Menüs, Werkzeuge, Farbe, Ebenen, Anpassungen, Dialoge) zeichnet das Programm selbst, nur die Zeichenfläche ist die Seite. Ein kleiner Dienst auf `127.0.0.1` liefert dem Browser im Fenster dieselben Dateien wie der Server von MatPixel und beantwortet, was der Editor von der App braucht; der Vertrag dafür ist `docs/HOST.md` in MatPixel. Nur dieses Fenster erreicht ihn: Ein Schlüssel je Start öffnet ihn, fremde Seiten, andere Namen für diesen Computer und andere Herkünfte weist er ab.

Der Dienst hat immer denselben Port, **47101**, denn der Browser merkt sich die offenen Bilder für diese Adresse. Arbeitet eine zweite Person am selben Computer, bekommt sie beim ersten Start einen der nächsten (47102 bis 47120) und behält ihn. Belegt ein anderes Programm den Port, weicht MatPixel für diesen Start aus; die Bilder vom letzten Mal sind wieder da, sobald er frei ist.

Einstellungen, Vorschauen, die Listen der Dateien und Verbindungen und der Speicher des Browsers liegen unter `%LOCALAPPDATA%\MatPixel` oder `~/Library/Application Support/MatPixel`. Die Schlüssel der Verbindungen schützt Windows für das eigene Benutzerkonto (DPAPI), auf dem Mac liegen sie im Schlüsselbund.

## Bauen und ausprobieren

```powershell
git clone --recurse-submodules https://github.com/Real-TTX/MatPixelDesktop.git
dotnet run --project src/MatPixelDesktop
```

| Variable | |
| --- | --- |
| `MATPIXEL_DATA_DIR=<Ordner>` | alles in einem eigenen Ordner, neben einem installierten MatPixel |
| `MATPIXEL_WEB=<Ordner>` | der Editor kommt aus diesem Klon von MatPixel statt aus dem Programm. Unter Windows zeigt F5 eine Änderung dort, F12 öffnet die Entwicklerwerkzeuge. |

| Prüfung | |
| --- | --- |
| `dotnet test tests/MatPixelDesktop.Tests` | Dienst, Dateien, Formate, Installation und der Weg durch das Fenster ohne Bildschirm. `MATPIXEL_SHOTS=<Ordner>` legt Bilder ab. |
| `node tests/e2e/editor.mjs` | der Editor gegen den lokalen Dienst in der Headless-Shell von Playwright; vorher `dotnet build tests/EditorHost` und `npm ci` in `tests/e2e` |
| `node tests/e2e/server.mjs <Adresse>` | ein laufendes MatPixel als Verbindung: anmelden, speichern, öffnen, Link, trennen |
| `node tests/e2e/both.mjs <Adresse>` | ein Bild aus der App geht in einem laufenden MatPixel im Browser weiter und kommt zurück, mit denselben Bildpunkten |
| `dotnet run --project tests/RealWindow -- <leerer Ordner>` | das echte Fenster mit dem Browser des Systems, auch mit einem Absturz der Seite |

Pakete: `dotnet publish src/MatPixelDesktop -c Release -r win-x64 -o publish`. `publish/MatPixelDesktop.exe` ist zugleich das Setup. Auf dem Mac mit `-r osx-arm64` und danach `scripts/package-macos.sh`. Die Icons macht `tools/icons.cjs` aus `branding/`.

### Setup ohne Fragen

`MatPixelSetup.exe --quiet` installiert für das eigene Benutzerkonto, mit `--start` startet es danach. `--update` erneuert, `--uninstall --quiet` entfernt, `--configure` ändert nur die Optionen einer installierten Version.

| Option | Vorgabe |
| --- | --- |
| `--desktop-shortcut=yes\|no` | ja |
| `--autostart=yes\|no` | nein |
| `--automatic-updates=yes\|no` | ja |
| `--minimize-to-tray=yes\|no` | nein |
| `--file-types=.matpixel\|none` | `.matpixel` |

Andere Bildformate bekommen nur einen Eintrag unter „Öffnen mit“; ihr bisheriges Programm bleibt. Kennt das Setup eine Option nicht, installiert es nichts und endet mit 2.

### Release

`.github/workflows/build.yml` baut, prüft und packt bei jedem Push. **Veröffentlicht wird nur von `main`**: Ein Push dorthin erneuert `release-channel` (dort sehen MatPixel und MatLauncher nach) und legt `v<Version>` an. Auf jedem anderen Branch bleiben die Pakete am Lauf der Actions hängen.

MatPixel sieht alle sechs Stunden nach, prüft die Prüfsumme und tauscht sich beim Beenden aus, nie während der Arbeit. Hat MatLauncher es installiert, kommen die Updates von dort.
