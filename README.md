# wotr-oracle

Lässt einen Claude-Assistenten den Spielstand von **Pathfinder: Wrath of the Righteous** lesen und Tipps zu
Level-Up, Ausrüstung, Dialogen, Quests und Kreuzzug geben. **Im Spiel wird nichts verändert.**

```
Spiel + Mod WrathStateExport  --HTTP, nur 127.0.0.1-->  MCP-Server (stdio)  -->  Claude Desktop
```

- `mod/`: Mod für den Unity Mod Manager (C#), liefert den Spielzustand als kompaktes JSON
- `mcp_server/`: MCP-Server (Python) mit einem Tool je Abfrage

Namen kommen so, wie das Spiel sie anzeigt, dazu der Blueprint-Name zur Eindeutigkeit.

## Tools

| Tool | Endpunkt | Inhalt |
|---|---|---|
| `get_state` | `/state` | Gebiet, Kapitel, Spieltag, Gold, Schwierigkeit |
| `get_party` | `/party` | Gruppe und Gefährten mit Status (aktiv, Reserve, nicht verfügbar) |
| `get_character` | `/character/{name}` | Werte, Angriffe, Talente, Fähigkeiten, Ausrüstung |
| `get_spells` | `/spells/{name}`, `/spells/{name}/{grad}` | Zauberbücher mit Beschreibungen |
| `get_inventory` | `/inventory` | Gruppeninventar, Gold, Traglast |
| `get_stash` | `/stash` | gemeinsame Truhe |
| `get_item` | `/item/{name}` | Beschreibung und Werte eines Gegenstands |
| `get_vendor` | `/vendor` | Angebot und Preise des offenen Händlers |
| `get_quests` | `/quests` | aktive Quests mit Kategorie, Zielorten, Fristen |
| `get_journal` | `/journal`, `/journal/{quest}`, `?state=open\|done&brief=1` | Tagebuch |
| `get_crusade` | `/crusade` | Ressourcen, Projekte, Ereignisse, Siedlungen, Armeen, Generäle |
| `get_decisions` | `/decisions` | bereits getroffene Entscheidungen |
| `get_dialog` | `/dialog` | laufender Dialog mit Antworten |
| `get_dialog_history` | `/dialoghistory?limit=50` | Gesprächsprotokoll seit Spielstart |
| `get_levelup` | `/levelup` | offenes Stufenaufstiegsfenster |

## Voraussetzungen

- macOS, Steam-Version des Spiels (entwickelt mit 2.7.0y)
- [Unity Mod Manager](https://www.nexusmods.com/site/mods/21) im Spiel eingerichtet
- .NET SDK und [uv](https://docs.astral.sh/uv/)

## Installation

```sh
./install.sh   # bauen, Mods-Ordner sichern, nach Wrath.app/Mods/WrathStateExport kopieren
cd mcp_server && uv venv .venv && uv pip install --python .venv/bin/python -r requirements.txt
```

Danach das Spiel neu starten (UMM lädt Mods nur beim Start). `install.sh` erwartet das Spiel im
Standardordner von Steam; bei anderem Ort `GAME` im Skript anpassen und `GameDir` als Umgebungsvariable setzen.

Claude Desktop, `~/Library/Application Support/Claude/claude_desktop_config.json`
(`/pfad/zu` durch den Ort des Repos ersetzen):

```json
"mcpServers": {
  "wrath": {
    "command": "/pfad/zu/wotr-oracle/mcp_server/.venv/bin/python",
    "args": ["/pfad/zu/wotr-oracle/mcp_server/server.py"]
  }
}
```

Danach Claude Desktop vollständig beenden (Cmd+Q) und neu öffnen.

## Testen

Bei laufendem Spiel und geladenem Spielstand:

```sh
curl -s http://127.0.0.1:8765/party
mcp_server/.venv/bin/python mcp_server/smoke_test.py get_character Seelah
```

Fehlercodes: 409 kein Spielstand geladen, 503 Spiel lädt, 504 Spiel antwortet nicht.

## Einstellungen

`Mods/WrathStateExport/config.json` entsteht beim ersten Start:

- `Port` (Standard 8765). Für den MCP-Server dann `"env": {"WRATH_EXPORT_PORT": "…"}` setzen.
- `AttackBonuses` (Standard `true`), siehe unten.

## Was "nur lesend" hier heißt

- Keine Harmony-Patches, nur GET, nur an 127.0.0.1 gebunden.
- Dialoge: gelesen wird der angezeigte Text. Bedingungen der Antworten werden nicht neu ausgewertet,
  weil das im Spiel Proben würfeln würde.
- Level-Up: gelesen wird nur, was das offene Fenster bereits aufgebaut hat.
- Ausnahme zum reinen Auslesen: Für **Angriffsboni und Schaden** ruft die Mod dieselbe Funktion auf wie der
  Charakterbogen. Sie löst Berechnungsregeln im Speicher aus. In deren Handlern wurde per Suche im
  dekompilierten Code keine dauerhafte Änderung gefunden (einzelne würfeln, verschieben also den
  Zufallsgenerator). Mit `"AttackBonuses": false` unterbleibt der Aufruf; dann fehlen diese Werte.
- Nicht identifizierte Gegenstände werden ohne Blueprint-Namen und Eigenschaften ausgegeben.

## Deinstallation

1. Spiel beenden.
2. `rm -r "$HOME/Library/Application Support/Steam/steamapps/common/Pathfinder Second Adventure/Wrath.app/Mods/WrathStateExport"`
3. Den Eintrag `wrath` aus `claude_desktop_config.json` entfernen, Claude Desktop neu starten.

`install.sh` legt Sicherungen in `backups/` ab (nicht Teil des Repos). Andere Mods und `Managed/` werden
nicht verändert.

## Hinweis

Inoffizielles Fanprojekt, nicht mit Owlcat Games oder Paizo verbunden. Das Repo enthält keine Spieldateien.
