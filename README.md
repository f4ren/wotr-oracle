# wotr-oracle

Lets a Claude assistant read your **Pathfinder: Wrath of the Righteous** game state and give advice on
level-ups, gear, dialogs, quests and the crusade. Reading changes nothing in the game; a few **write actions** exist
and are **off by default**.

```
Game + WrathStateExport mod  --HTTP, 127.0.0.1 only-->  MCP server (stdio)  -->  Claude Desktop
```

- `mod/`: Unity Mod Manager mod (C#) that serves the game state as compact JSON
- `mcp_server/`: MCP server (Python) with one tool per query

Names are returned as the game displays them (in your game language), plus the blueprint name to tell them
apart. Tool descriptions, error messages and a few fixed values (such as the companion status `aktiv` /
`reserve`) are in German.

## Tools

| Tool | Endpoint | Content |
|---|---|---|
| `get_state` | `/state` | area, chapter, game day, gold, difficulty |
| `get_party` | `/party` | party and companions with status (active, reserve, unavailable) |
| `get_character` | `/character/{name}` | stats, attacks, feats, abilities, equipment |
| `get_spells` | `/spells/{name}`, `/spells/{name}/{level}` | spellbooks with descriptions |
| `get_inventory` | `/inventory` | party inventory, gold, encumbrance |
| `get_stash` | `/stash` | shared stash |
| `get_item` | `/item/{name}` | description and stats of an item |
| `get_vendor` | `/vendor` | goods and prices of the open vendor |
| `get_quests` | `/quests` | active quests with category, target locations, deadlines |
| `get_journal` | `/journal`, `/journal/{quest}`, `?state=open\|done&brief=1` | journal |
| `get_crusade` | `/crusade` | resources, projects, events, settlements, armies, generals |
| `get_decisions` | `/decisions` | decisions you have already made |
| `get_dialog` | `/dialog` | current dialog with its answers |
| `get_dialog_history` | `/dialoghistory?limit=50` | dialog log since the game was started |
| `get_levelup` | `/levelup` | the open level-up window |

## Write actions (off by default)

Enable them in the mod's settings in Unity Mod Manager. They change your running game, so save first.

| Tool | Endpoint (POST, JSON) | Action |
|---|---|---|
| `equip_item` | `/action/equip` | equip from the inventory, or from a chest in the current area |
| `unequip_item` | `/action/unequip` | move an equipped item to the inventory |
| `set_auto_ability` | `/action/auto` | set or clear the automatically used ability |
| `set_toggle` | `/action/toggle` | switch a toggle ability on or off |
| `get_puzzle` | `/puzzle` | plate (domino) puzzle of the current area: fields, neighbour relations, plates, solved (the game only checks the plate colour on insert); the stored solution only with `with_solution` |
| `place_slab` | `/action/place_slab` | place a plate on a puzzle field |
| `remove_slab` | `/action/remove_slab` | take a plate back |
| `prepare_spell` | `/action/prepare_spell` | prepare a spell (all copies or none) |
| `unprepare_spell` | `/action/unprepare_spell` | remove a prepared spell |
| `levelup_select` | `/action/levelup_select` | pick an option or switch pages in the open level-up window |
| `levelup_confirm` | `/action/levelup_confirm` | finish the level-up (permanent) |
| `create_save` | `/action/create_save` | make a new save named `Claude <date>` |
| `select_answer` | `/action/select_answer` | choose a dialog answer |

The game does not allow saving during a dialog. The first `select_answer` of a conversation therefore requires a save from the last 15
minutes of play time (later answers of the same conversation reuse it), it is refused if the dialog changed since it was read, and is disabled in single-save mode.

They use the same game methods as the interface, are refused in combat and, apart from the level-up and dialog actions, in dialogs, cutscenes, rest, trading and level-up,
do nothing when a name is ambiguous, and are logged to `Mods/WrathStateExport/actions.log`.

## Platforms

Developed and used on **macOS** with the Steam version of the game (2.7.0y). **Windows and Linux should work
but have not been tested**: the mod and the server contain nothing Mac-specific, only the paths differ.
On Linux the game runs through Proton (Steam Deck included), while the build and the MCP server run natively.

## Status

Not yet verified in a running game: movement costs in `get_crusade`, effects of dialog answers, effects of choices
that reward items, the level-up offer for generals, equipping from a chest, `levelup_select`,
`levelup_confirm`, `create_save`, `select_answer`,
`prepare_spell`, `unprepare_spell`, `get_puzzle`, `place_slab` and `remove_slab`.

## Requirements

- [Unity Mod Manager](https://www.nexusmods.com/site/mods/21) set up for the game
- .NET SDK and [uv](https://docs.astral.sh/uv/)

## Installation

macOS and Linux:

```sh
./install.sh   # build, back up the Mods folder, copy to the game's Mods folder
cd mcp_server && uv venv .venv && uv pip install --python .venv/bin/python -r requirements.txt
```

Windows (PowerShell):

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
cd mcp_server; uv venv .venv; uv pip install --python .venv\Scripts\python.exe -r requirements.txt
```

If the game is not in Steam's default folder, set the `GameDir` environment variable to the game folder
(on macOS: the path to `Wrath.app`; for example another Steam library) before running the script.

Restart the game afterwards (UMM only loads mods at startup).

Then register the server in Claude Desktop's `claude_desktop_config.json`
(macOS: `~/Library/Application Support/Claude/`, Windows: `%APPDATA%\Claude\`,
Linux: `~/.config/Claude/`):

```json
"mcpServers": {
  "wrath": {
    "command": "/path/to/wotr-oracle/mcp_server/.venv/bin/python",
    "args": ["/path/to/wotr-oracle/mcp_server/server.py"]
  }
}
```

On Windows the command is `C:\\path\\to\\wotr-oracle\\mcp_server\\.venv\\Scripts\\python.exe`.
Quit Claude Desktop completely and open it again. With Claude Code instead:
`claude mcp add wrath -- /path/to/wotr-oracle/mcp_server/.venv/bin/python /path/to/wotr-oracle/mcp_server/server.py`

## Testing

With the game running and a save loaded:

```sh
curl -s http://127.0.0.1:8765/party
mcp_server/.venv/bin/python mcp_server/smoke_test.py get_character Seelah
```

Error codes: 409 no save loaded, 503 game is loading, 504 game does not respond.

## Settings

`Mods/WrathStateExport/config.json` is created on first start:

- `Port` (default 8765). If you change it, set `"env": {"WRATH_EXPORT_PORT": "..."}` for the MCP server.
- `AttackBonuses` (default `true`), see below.

## What "reading" means here

- No Harmony patches, bound to 127.0.0.1 only. Reading uses GET; write actions require POST with a JSON body
  and are refused for requests sent by a browser.
- Dialogs: the displayed text is read. Answer conditions are not re-evaluated, because doing so would roll
  skill checks in the game.
- Level-up: only what the open window has already built is read.
- One exception to plain reading: for **attack bonuses and damage** the mod calls the same function the
  character sheet uses. It runs calculation rules in memory. Searching the handlers in the decompiled code
  found no persistent change (some roll dice and therefore advance the random number generator). With
  `"AttackBonuses": false` the call is skipped and these values are omitted.
- Unidentified items are returned without blueprint name and properties.

## Uninstall

1. Quit the game.
2. Delete the `WrathStateExport` folder in `Wrath.app/Mods` (macOS) or in the `Mods` folder of the game
   directory (Windows, Linux).
3. Remove the `wrath` entry from `claude_desktop_config.json` and restart Claude Desktop.

The install scripts put backups into `backups/` (not part of the repository). Other mods and `Managed/` are
not modified.

## License

[MIT](LICENSE)

## Disclaimer

Unofficial fan project, not affiliated with Owlcat Games or Paizo. The repository contains no game files.
