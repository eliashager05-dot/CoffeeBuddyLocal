<p align="center">
  <img src="art/branding/logo-256.png" width="128" alt="Coffee Buddy Logo">
</p>

<h1 align="center">Coffee Buddy</h1>

<p align="center">
  <b>Kaffee, Wasser, Rauchpause, Mittag – dein Pixel-Avatar fragt für dich.</b><br>
  Eine Windows-Tray-App für kleine Teams: Wer Lust auf eine Pause hat, schickt eine Anfrage,
  und bei den anderen läuft der eigene Pixel-Avatar über den Bildschirm.
</p>

<p align="center">
  <a href="https://github.com/eliashager05-dot/CoffeeBuddyLocal/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/eliashager05-dot/CoffeeBuddyLocal?label=Release&color=8b5e3c"></a>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4">
  <img alt="Windows" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4">
  <img alt="Lizenz" src="https://img.shields.io/badge/Lizenz-propriet%C3%A4r-5a3a28">
</p>

<p align="center">
  <img src="art/branding/banner.png" alt="Coffee Buddy – fünf Pixel-Avatare mit Kaffee, Wasser, Zigarette und Mittagessen">
</p>

## Was ist Coffee Buddy?

Coffee Buddy sitzt im Infobereich der Taskleiste. Ein Klick genügt, und dein Team bekommt eine Einladung zu
Kaffee, Wasser, einer Zigarette oder zum Mittagessen. Statt einer langweiligen Benachrichtigung läuft dein
**selbst gebauter Pixel-Avatar** unten rechts ins Bild, hält eine Sprechblase hoch und wartet auf eine Antwort.
Wer gerade im Meeting ist, wird nicht gestört.

<p align="center">
  <img src="docs/images/hero.gif" width="240" alt="Animierter Avatar: laufen, winken, trinken, freuen">
</p>

## Funktionen

- ☕ **Anfragen mit einem Klick** – Kaffee, Wasser, Zigarette, Mittagessen; an alle oder an einzelne Personen.
- 🏠 **Eigener Server, eigene Räume** – beim ersten Start nur die Server-Adresse angeben und alle dort sehen; später eigene Räume erstellen oder per Code beitreten – auch in mehreren Räumen gleichzeitig (Fenster „Räume“).
- 📡 **Lokales Netzwerk, Server oder Team-Code** – im Fenster „Räume“ unter „Verbindung“ jederzeit umschalten, ob „Alle“ ohne Server im lokalen Netzwerk läuft, auf einem Server oder über einen Team-Code; Räume mit Code bleiben dabei erhalten.
- 🔑 **Team-Code ohne Server und ohne Firewall-Freigabe** – einer erstellt einen Code (z. B. `K7QM-2XRT-9HWD`), die anderen geben ihn ein. Alle verbinden sich nur ausgehend mit einem öffentlichen MQTT-Vermittlungsserver (TCP-Port 1883, wie beim Online-Spiel von Sensensturm); einer ist im Hintergrund Gastgeber, die Verbindungen zu ihm laufen durch den Vermittlungsserver. Alles ist mit einem aus dem Code abgeleiteten Schlüssel verschlüsselt (AES-GCM).
- 🖥️ **Wer hostet?** – im Fenster „Räume“ steht bei jedem aktiven Raum, wessen PC gerade Gastgeber ist und mit welcher Version („Gastgeber: Elias · 1.0.22“, bei einem eigenen Server „Server-Version …“); ist sie älter als die eigene, steht das dabei. Fehlt dem Gastgeber eine Funktion, sagt die Meldung, wer auf welche Version updaten muss („Bitte Elias auf 1.0.22 updaten …“). Ältere Gastgeber als 1.0.22 erkennt man als „Version vor 1.0.22“.
- 🧍 **Animierter Overlay-Avatar** – läuft herein, stiehlt nie den Fokus, verschwindet nach 30 Sekunden (die Anfrage bleibt im Tray offen).
- ✅ **Annehmen, Ablehnen, Später** – „Später“ in 5, 10 oder 15 Minuten, mit Erinnerung für beide.
- 🎨 **Avatar-Editor** – Frisuren, Bärte, Brillen, Hüte, Kleidung und Accessoires in beliebigen Farben.
- 💃 **Emotes** – Winken, Freuen, Enttäuscht, Salto, Karate, Tanzen … und ein gut verstecktes Easter Egg.
- 💬 **Nachrichten mit Emotion** – kurze Grüße an bestimmte Buddies, vom Avatar überbracht; auf Wunsch mit GIF oder einem Bild vom eigenen PC (Datei wählen, Strg+V oder hineinziehen).
- ✂️ **Schere, Stein, Papier** – im Tray-Menü beim Namen eines Buddies „Schere, Stein, Papier …“ wählen, eigene Hand festlegen und optional eine Nachricht dazuschreiben. Beim anderen läuft dein Avatar mit der Herausforderung herein; wer wählt, sieht sofort das Ergebnis (der Verlierer-Avatar ist traurig, der Gewinner tanzt) und kann Revanche fordern. Die Hand des Herausforderers kennt nur der Server, bis beide gewählt haben. Verpasste Herausforderungen stehen 3 Minuten lang im Tray-Menü unter „Herausforderungen“.
- 💪 **Mogg-Battle** – im Tray-Menü beim Namen eines Buddies „💪 Mogg-Battle“ wählen. Beim anderen läuft dein Avatar herein: „💪 Annehmen“ oder „Kneifen“. Wird angenommen, öffnet sich bei beiden die Mogg-Arena: die Kamera zoomt erst auf den einen Avatar, der mit dem Finger über seine Jawline fährt, sich fürs Seitenprofil umdreht und sein Mogg-Face macht, schwenkt dann zum anderen, der dasselbe tut, und zoomt wieder heraus. Dann werden Jawline, Seitenprofil, Hunter-Eyes und Aura „vermessen“ (vor allem Tagesform, ein bisschen Bart, Frisur, Brille und Hut). Der Sieger moggt weiter, der Verlierer lässt den Kopf hängen – Revanche mit einem Klick. Wer kneift, wird gemeldet. 📷 **Mit Foto:** statt des Avatars kann ein Bild vom PC antreten (am besten ein Foto von dir) – beim Herausfordern „💪 Mogg-Battle“ → „📷 Mit Foto …“, beim Annehmen „📷 Mit Foto“ im Overlay bzw. „📷 Mit Foto annehmen …“ im Tray-Menü. Das Foto wird verkleinert, steht gerahmt im Ring, wackelt mit dem Kinn, dreht sich fürs Seitenprofil um und funkelt; der Sieger bekommt eine Krone, der Verlierer wird grau. Fotos werden ohne Avatar-Boni vermessen und nur im Speicher gehalten. Braucht einen Server ab dieser Version.
- 🃏 **Kaffeeklatsch (Kartenspiel in der Gruppe)** – im Tray-Menü „🃏 Kaffeeklatsch …“ wählen (oder beim Namen eines Buddies), bis zu 7 Leute aus dem Raum ankreuzen und einladen. Bei den anderen geht der Tisch auf: „Mitspielen“ oder „Keine Zeit“; wer eröffnet hat, startet mit „Los geht's!“. Jeder bekommt 7 Karten in vier Sorten (Espresso, Cappuccino, Matcha, Chai). Abgelegt wird, was in Sorte oder Wert passt; Kaffeepause (der Nächste setzt aus), Kehrtwende (Richtung wechselt), Doppelter Shot (+2), Barista-Wahl (Sorte wünschen) und Vierfach-Shot (wünschen, +4) mischen mit. Wer nicht ablegen kann, zieht – und spielt die Karte oder passt. Vor der vorletzten Karte „☕ Letzte Bohne!“ rufen, sonst können die anderen einen erwischen (+2). Wer zuerst alle Karten los ist, gewinnt; „Nochmal“ startet die nächste Runde. Wer seinen Zug 45 Sekunden verschläft, zieht automatisch; nach drei verschlafenen Zügen muss er gehen. Braucht einen Server ab dieser Version.
- 🂡 **Blackjack am Kaffeeklatsch-Tisch** – beim Eröffnen „Blackjack“ statt „Ablegespiel“ wählen. Jeder spielt mit französischen Karten (♠♥♦♣, zwei Decks) gegen den Barista, also den Server: möglichst nah an 21, ohne drüber. „Ziehen“, „Bleiben“ oder mit den ersten zwei Karten „Verdoppeln“; danach deckt der Barista auf und zieht bis 17. Gespielt wird um Spaß-Bohnen: 100 zum Start, 10 Einsatz je Runde, Blackjack zahlt 3:2, und wer pleite ist, bekommt eine neue Tüte. Nach jeder Runde gibt es „Nächste Runde“ (oder nach 20 Sekunden von selbst). Wer 45 Sekunden nichts tut, bleibt stehen; nach drei verschlafenen Zügen muss er gehen. Der Tisch läuft weiter, solange noch jemand sitzt. Braucht einen Server ab dieser Version (das Ablegespiel geht weiter auch mit älteren).
- 🃏 **Durak am Kaffeeklatsch-Tisch** – beim Eröffnen „Durak“ wählen, 2–6 Leute. Gespielt wird mit 36 Karten (6 bis Ass), jeder bekommt 6; die unterste Karte des Talons liegt offen und bestimmt den Trumpf. Wer den kleinsten Trumpf hat, greift an. Der Verteidiger schlägt jede Karte mit einer höheren derselben Farbe oder mit Trumpf (Hand-Karte anklicken; liegen mehrere offene Angriffe, danach den Angriff anklicken) – oder er nimmt alles auf und setzt beim nächsten Angriff aus. Alle anderen dürfen Karten mit einem Wert beilegen, der schon auf dem Tisch liegt (höchstens 6, und nie mehr, als der Verteidiger Karten hat), oder „Fertig“ sagen. Ist alles geschlagen, kommen die Karten weg, alle ziehen auf 6 nach und der Verteidiger greift als Nächster an. Wer bei leerem Talon keine Karten mehr hat, ist raus – wer zuletzt noch Karten hat, ist der Durak. Wer seinen Zug verschläft: als Angreifer wird seine kleinste Karte gespielt, als Verteidiger nimmt er auf; nach drei verschlafenen Zügen muss er gehen.
- ⭕ **Tic-Tac-Toe** – beim Namen eines Buddies „⭕ Tic-Tac-Toe …“ wählen (oder im Kaffeeklatsch-Dialog „Tic-Tac-Toe“ mit genau einem Buddy). ✕ fängt an, wer drei in einer Reihe hat, gewinnt die Runde. Danach gibt es „Revanche!“ (oder nach 15 Sekunden von selbst); in jeder Runde fängt der andere an, und der Spielstand läuft mit. Wer 45 Sekunden nicht setzt, bekommt ein zufälliges Feld; nach drei verschlafenen Zügen ist das Spiel vorbei. Durak und Tic-Tac-Toe brauchen einen Server ab dieser Version.
- 🕵️ **Saboteur in der Rösterei** – Rechtsklick aufs Tray-Icon → „Online“ → „🕵️ Saboteur in der Rösterei …“, 3 bis 9 Buddies einladen (4–10 Leute). Jeder läuft mit seinem eigenen Avatar (WASD oder Pfeiltasten) durch die Rösterei – Pixel-Art von schräg oben mit Wänden, Möbeln und acht Räumen; die Kamera folgt einem, eine kleine Übersichtskarte zeigt, wo man ist und wo die eigenen Aufgaben warten, und man sieht nur, was in der Nähe ist. Das Team erledigt Aufgaben an den Stationen (E, drei Sekunden stehen bleiben); ein Saboteur (ab 7 Leuten zwei) macht heimlich Kollegen „koffeinfrei“ (Q) – die schlafen dann ein – und verschwindet durch die Lüftungsschächte (E), die mehrere Räume verbinden. Wer einen Schlafenden findet, meldet ihn (R), oder jemand läutet einmal pro Schicht die Glocke im Pausenraum: In der Krisensitzung wird gechattet und abgestimmt, wer nach Hause geht. Das Team gewinnt, wenn alle Aufgaben erledigt oder alle Saboteure entlarvt sind, die Saboteure, sobald sie so viele sind wie das Team. Eingeschlafene erledigen als Geist weiter Aufgaben. Braucht einen Server ab dieser Version.
- 🎰 **Bohnenrausch** – Spielautomat mit Kaffee-Motiven, im Kaffeeklatsch-Dialog auswählbar oder direkt über „🎰 Bohnenrausch …“ im Tray-Menü. Man spielt allein (gleich los, ohne Einladung) oder lädt bis zu 7 Buddies ein; dann hat jeder seinen eigenen Automaten und sieht die Guthaben der anderen. 5 Walzen, 3 Reihen, 10 feste Linien, Gewinne zählen von links. Die Goldene Bohne ersetzt jedes Symbol und zahlt überall; ab 3 Bohnen gibt es 10 Freispiele mit einem zufälligen Spezialsymbol, das sich über ganze Walzen ausbreitet und auf allen Linien zahlt (Freispiele laufen von selbst, neue Bohnen bringen 10 dazu). Gewinne aus dem Grundspiel lassen sich im Risiko verdoppeln: rot oder schwarz, bis zu fünfmal. Gespielt wird um Spaß-Bohnen (500 zum Start, eine neue Tüte, wenn sie alle sind); Leertaste dreht, alle Symbole sind eigene Pixel-Art. Braucht einen Server ab dieser Version.
- ♠️ **Poker** – Texas Hold'em im Kaffeeklatsch-Dialog: 1 bis 7 Buddies einladen (2–8 Leute). Alle sitzen mit ihrem Avatar um einen ovalen Filztisch, man selbst unten; jeder bekommt zwei verdeckte Karten, in der Mitte liegt der Flop (drei Karten) gleich offen, danach kommen Turn und River. Reihum passen, schieben, mitgehen oder erhöhen (No Limit, Schieberegler mit Min/½ Pot/Pot, All-in); Small und Big Blind (5/10) und der Geber-Knopf wandern mit. Bei All-ins gibt es Seitentöpfe, im Showdown werden die Karten aufgedeckt, die Gewinnerhand leuchtet und wird benannt („Zwei Paare, Asse und Achten“), Gleichstände werden geteilt. Gespielt wird um Spaß-Bohnen: 1000 zum Start; wer pleite ist, scheidet aus und schaut zu – wer als Letzte(r) noch Bohnen hat, gewinnt. 40 Sekunden pro Zug – wer schläft, schiebt bzw. passt automatisch und muss nach drei verpassten Zügen gehen. Braucht einen Server ab dieser Version.
- 🍸 **Kaffeebar** – „🍸 Kaffeebar“ im Tray-Menü öffnet mitten auf dem Bildschirm eine Pixel-Bar: Alle, die gerade online sind, sitzen mit ihrem Avatar nebeneinander am Tresen (du in der Mitte), mit Namensschild und Status (frei, beschäftigt, nicht stören, abwesend); links steht der Barista an der Siebträgermaschine, dahinter Regale voller Flaschen und ein Neon-Schild. Unten bestellt man von der Getränkekarte (Kaffee und alle Getränke aus dem Avatar-Editor) für sich, für jemanden (Platz anklicken) oder eine Runde für alle: Das Glas rutscht über den Tresen in die Hand, der Avatar nimmt einen Schluck und nippt danach ab und zu daran; Sprechblasen sagen, wer wem was ausgibt. Ein Glas hält 20 Minuten. Gibt dir jemand etwas aus, während die Bar zu ist, gibt es eine kurze Benachrichtigung. Wer dich stummgeschaltet hat, bekommt von dir nichts. Braucht einen Server (bzw. Gastgeber) ab dieser Version.
- 🔕 **Meeting-Erkennung** – Mikrofon, Kamera, Präsentationsmodus und „Nicht stören“ halten Anfragen zurück; dazu manueller Status.
- 🛡️ **Spam-Schutz** – Cooldown pro Absender, einzelne Personen stummschalten.
- 🔊 **8-Bit-Sounds** – erzeugt von einem kleinen Chiptune-Synth, abschaltbar.
- 🔄 **Automatische Updates** – über GitHub Releases mit [Velopack](https://velopack.io).

## Screenshots

<table>
  <tr>
    <td width="40%" align="center"><img src="docs/images/overlay.png" alt="Overlay: Lisa will Kaffee! mit Annehmen, Ablehnen, Später"><br><sub>Eingehende Anfrage unten rechts auf dem Bildschirm</sub></td>
    <td width="60%" align="center"><img src="docs/images/editor.png" alt="Avatar-Editor"><br><sub>Avatar-Editor beim ersten Start</sub></td>
  </tr>
</table>

<p align="center">
  <img src="docs/images/emotes.png" alt="Animationen: Stehen, Laufen, Benutzen, Winken, Freuen, Enttäuscht, Salto, Karate, Tanzen"><br>
  <sub>Animationen</sub>
</p>

<p align="center">
  <img src="docs/images/avatars.png" width="640" alt="Zehn verschiedene Avatare"><br>
  <sub>Jeder Avatar wird aus einem Rezept berechnet: keine gezeichneten Einzelbilder, beliebige Farben.</sub>
</p>

## Installation

1. Unter [Releases](https://github.com/eliashager05-dot/CoffeeBuddyLocal/releases/latest) `CoffeeBuddy-win-Setup.exe` herunterladen und starten.
2. Beim ersten Start die **Server-Adresse** eingeben – du siehst dann alle, die mit dem Server verbunden sind.
   Danach deinen Avatar bauen. Eigene **Räume** erstellen oder per Code beitreten geht jederzeit im Tray-Menü unter „Räume …“.
3. Fertig: Coffee Buddy startet ab jetzt automatisch mit Windows und aktualisiert sich selbst.

> Coffee Buddy ist ein internes Team-Projekt. Ohne Server (Betrieb: [deploy/README.md](deploy/README.md)) ist der Client nicht nutzbar;
> die Nutzung ist nur mit Erlaubnis des Rechteinhabers gestattet (siehe [Lizenz](#lizenz)).

## Architektur

```
Windows-Client (WPF, .NET 10)                       Server (ASP.NET Core, Docker)
┌────────────────────────────────┐   WSS / SignalR  ┌──────────────────────────────┐
│ Tray-Menü · Overlay · Editor   │ ───────────────► │ BuddyHub · RequestService    │
│ Avatar-Rig · Presence-Monitor  │   Raum-Code      │ Räume · PresenceRegistry     │
│                                │                  │ SQLite                       │
└────────────────────────────────┘                  └──────────────────────────────┘
```

| Projekt | Ziel | Inhalt |
| --- | --- | --- |
| `src/CoffeeBuddy.Shared` | net10.0 | DTOs, Hub-Verträge, Avatar-Rezept |
| `src/CoffeeBuddy.Server` | net10.0 | ASP.NET Core + SignalR, SQLite, Dockerfile |
| `src/CoffeeBuddy.Avatar` | net10.0-windows | Avatar-Rig und Rendering (WPF) |
| `src/CoffeeBuddy.Client` | net10.0-windows | WPF-Tray-App (H.NotifyIcon, Velopack) |
| `tools/sprite-lab` | Node.js | Avatar-Konfigurator, Rig-Quelle, Export der Grafiken |
| `tests/*` | | xUnit-Tests je Projekt |

Fachliche Grundlage: [docs/PLAN.md](docs/PLAN.md) · Server-Betrieb: [deploy/README.md](deploy/README.md) · Releases: [docs/release.md](docs/release.md)

## Entwicklung

```powershell
dotnet build CoffeeBuddy.sln -c Debug
dotnet test CoffeeBuddy.sln
dotnet run --project src/CoffeeBuddy.Server        # http://localhost:5080, GET /health
dotnet run --project src/CoffeeBuddy.Client -- --user Alice --data $env:TEMP\cb-alice --server http://localhost:5080
```

Mehrere Clients mit unterschiedlichem `--user` und `--data` simulieren ein Team auf einem Rechner.
Debug-Builds verbinden ohne Nachfrage mit `http://localhost:5080` und dem Raum-Code `dev-team-key`
(der feste Raum „Team“ aus `appsettings.Development.json`, gilt nur lokal). Release-Builds enthalten keinen
Server und fragen beim ersten Start. Echte Schlüssel gehören nicht ins Repo.

**Sprite-Lab:** `cd tools/sprite-lab && npm ci`, dann `node serve.js` (Konfigurator auf http://localhost:5178)
oder `node export.js`. Logo, App-/Installer-Icon, Splash und die Bilder in diesem README erzeugt
`node branding.js`.

## Lizenz

Copyright © 2026 Benjamin Biber. **Alle Rechte vorbehalten.**
Der Quellcode ist öffentlich einsehbar, aber **nicht** Open Source: Nutzung, Weitergabe, Änderung oder
Übernahme von Teilen (auch der Grafiken und des Avatar-Rigs) nur mit schriftlicher Erlaubnis.
Details in [LICENSE](LICENSE).
