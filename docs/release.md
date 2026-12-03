# Client-Release

Der Windows-Client wird mit [Velopack](https://velopack.io) verteilt: ein `CoffeeBuddy-win-Setup.exe`
zur Erstinstallation, danach aktualisiert sich der Client selbst aus den GitHub Releases von
`eliashager05-dot/CoffeeBuddyLocal` (öffentlich, ohne Token).

## Ablauf

1. **Version wählen** (SemVer, größer als das letzte Release, z. B. `1.3.0`).
2. **Workflow starten:** GitHub → Actions → `client-release` → *Run workflow*, Version eintragen.
   Der Workflow testet, published (win-x64, self-contained), packt mit `vpk pack` und
   veröffentlicht das Release `v<version>` mit `vpk upload github`. Der Build enthält **keinen
   Server** – ein Release passt für jeden.
3. **Erstinstallation:** Wer will, lädt `CoffeeBuddy-win-Setup.exe` aus dem Release und startet es.
   Die Installation landet unter `%LOCALAPPDATA%\CoffeeBuddy`, Autostart (`HKCU\…\Run\CoffeeBuddy`)
   wird gesetzt und bei Deinstallation wieder entfernt.
4. **Server und Raum:** Beim ersten Start fragt der Client nur nach der Server-Adresse und landet im
   offenen Bereich (ohne Code; nur wenn der Server keinen hat, zusätzlich nach einem Raum-Code). Eigene
   Räume erstellen, betreten und verlassen geht danach im Fenster „Räume“ (Tray-Menü → „Räume …“); man kann in mehreren gleichzeitig sein.
5. **Updates:** Der Client prüft beim Start und alle 6 Stunden, lädt neue Versionen im Hintergrund
   und installiert sie beim nächsten Neustart – oder sofort über den Tray-Eintrag
   „Update bereit – Neustart“. Fehler (z. B. offline) werden nur geloggt.

## Lokal ausprobieren (ohne Upload)

```powershell
dotnet tool install -g vpk
dotnet publish src/CoffeeBuddy.Client -p:PublishProfile=win-x64 -p:Version=0.0.1 -o $env:TEMP\cb-publish
vpk pack -u CoffeeBuddy -v 0.0.1 -p $env:TEMP\cb-publish -e CoffeeBuddy.Client.exe --packTitle "Coffee Buddy" --icon src/CoffeeBuddy.Client/Assets/app.ico --splashImage art/branding/splash.png -o $env:TEMP\cb-releases
```

In `cb-releases` liegen danach `CoffeeBuddy-win-Setup.exe`, das Full-Paket (`.nupkg`) und
`releases.win.json`. Beim Start aus `dotnet run`/Debug ist der Client nicht installiert; die
Update-Prüfung wird dann still übersprungen.

## GIFs ohne Server (Secret `GIPHY_API_KEY`)

Im lokalen Netzwerk und mit Team-Code sucht der Gastgeber-PC die GIFs selbst bei Giphy. Den Schlüssel dafür bekommt die App
beim Release aus dem Repository-Secret `GIPHY_API_KEY` (GitHub → Settings → Secrets and variables → Actions). Den Schlüssel
auf developers.giphy.com als App vom Typ **API** anlegen. Ohne Secret bleibt die GIF-Suche dort leer. Der Schlüssel steckt
damit in der verteilten App; wer ihn ersetzen will, trägt einen eigenen als `giphyApiKey` in `%APPDATA%\CoffeeBuddy\settings.json` ein.
