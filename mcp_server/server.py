"""MCP-Server für die UMM-Mod WrathStateExport. Schreibaktionen nur, wenn die Mod sie erlaubt."""
import json
import os
import urllib.error
import urllib.parse
import urllib.request

from mcp.server.mcpserver import MCPServer
from mcp.server.mcpserver.exceptions import ToolError
from mcp.types import ToolAnnotations

BASE = f"http://127.0.0.1:{int(os.environ.get('WRATH_EXPORT_PORT', '8765'))}"
# Ohne Proxy: die Anfrage darf den Rechner nie verlassen.
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))

mcp = MCPServer(
    "wrath",
    instructions="Liest den Spielzustand von Pathfinder: Wrath of the Righteous. Die Schreib-Tools ändern das laufende Spiel: "
    "nur auf ausdrücklichen Wunsch benutzen, nie von selbst wiederholen. "
    "Namen sind deutsch, 'bp' ist der eindeutige Blueprint-Name.",
)


def fetch(path: str, data: dict | None = None) -> str:
    request = urllib.request.Request(BASE + path)
    if data is not None:
        request.data = json.dumps(data).encode("utf-8")
        request.add_header("Content-Type", "application/json")
    try:
        with OPENER.open(request, timeout=15) as response:
            return response.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        body = e.read().decode("utf-8", "replace")
        try:
            data = json.loads(body)
            message = data["error"]
            if data.get("available"):
                message += " Verfügbar: " + ", ".join(data["available"])
        except (ValueError, KeyError, TypeError):
            message = f"HTTP {e.code}: {body[:200]}"
        raise ToolError(message) from None
    except (urllib.error.URLError, OSError) as e:
        reason = getattr(e, "reason", e)
        if isinstance(reason, TimeoutError):
            if data is not None:
                raise ToolError("Ergebnis unbekannt. Zustand prüfen, nicht blind wiederholen.") from None
            raise ToolError("Das Spiel antwortet nicht (lädt, hängt oder pausiert).") from None
        raise ToolError(
            "Keine Verbindung zum Spiel. Läuft Wrath of the Righteous und ist die Mod "
            "WrathStateExport im Unity Mod Manager aktiv?"
        ) from None


def tool(description: str):
    return mcp.tool(
        description=description,
        annotations=ToolAnnotations(read_only_hint=True, open_world_hint=False),
        structured_output=False,
    )


@tool("Gruppe: Namen, Klassen/Stufen, mythischer Rang, TP, RK, Rettungswürfe. Außerdem übrige Gefährten.")
def get_party() -> str:
    return fetch("/party")


@tool("Ein Charakter im Detail: Attribute, Fertigkeiten, Talente, Fähigkeiten, Zauber, Buffs, "
      "Ausrüstung, RK, Angriffe. Name wie in get_party.")
def get_character(name: str) -> str:
    return fetch("/character/" + urllib.parse.quote(name, safe=""))


@tool("Gruppeninventar (ohne angelegte Ausrüstung), Gold und Traglast.")
def get_inventory() -> str:
    return fetch("/inventory")


@tool("Gemeinsame Truhe (Lager), getrennt vom Gruppeninventar.")
def get_stash() -> str:
    return fetch("/stash")


@tool("Volle Beschreibung und Werte eines Gegenstands (Inventar, Truhe, angelegt oder beim offenen Händler). "
      "Name oder Teil davon.")
def get_item(name: str) -> str:
    return fetch("/item/" + urllib.parse.quote(name, safe=""))


@tool("Offenes Händlerfenster: Angebot mit Kaufpreisen, Warenkorb, Gold.")
def get_vendor() -> str:
    return fetch("/vendor")


@tool("Aktive Quests mit offenen Zielen.")
def get_quests() -> str:
    return fetch("/quests")


@tool("Tagebuch mit abgeschlossenen Quests. state: open oder done. brief=true lässt Beschreibungen weg "
      "(spart viel Kontext, zuerst so abfragen). quest (Name) liefert alle Texte einer Quest.")
def get_journal(quest: str | None = None, state: str | None = None, brief: bool = True) -> str:
    query = {}
    if state:
        query["state"] = state
    if brief and not quest:
        query["brief"] = "1"
    path = "/journal" + ("/" + urllib.parse.quote(quest, safe="") if quest else "")
    return fetch(path + ("?" + urllib.parse.urlencode(query) if query else ""))


@tool("Kreuzzug: Ressourcen, Moral, Stabsrat-Ränge, laufende und offene Projekte/Ereignisse, "
      "Siedlungen, Armeen und sichtbare Feinde mit Position, Bewegungspunkten und Wegkosten, Generäle. "
      "Ereignisoptionen mit Auswirkungen (effects), Wählbarkeit und Voraussetzungen, bei aufstiegsbereiten Generälen die angebotenen Fähigkeiten (levelUp).")
def get_crusade() -> str:
    return fetch("/crusade")


@tool("Bereits getroffene Story-Entscheidungen (nur Gewähltes, keine Spoiler).")
def get_decisions() -> str:
    return fetch("/decisions")


@tool("Zauberbücher eines Charakters: vorbereitend oder spontan, pro Grad Plätze (gesamt/belegt/frei), "
      "Sonderplätze mit erlaubten Zaubern, vorbereitete Zauber, alle Zauber. compact=true ohne Beschreibungen "
      "(für die Verwaltung bevorzugen).")
def get_spells(name: str, level: int | None = None, compact: bool = False) -> str:
    path = "/spells/" + urllib.parse.quote(name, safe="")
    if level is not None:
        path += f"/{level}"
    return fetch(path + ("?compact=1" if compact else ""))


@tool("Laufender Dialog: Sprecher, Text, Antworten mit den angezeigten Bedingungen, Folgen (effects) und Voraussetzungen. "
      "lastSave: Alter des letzten Spielstands in Spielminuten (auch ohne Dialog).")
def get_dialog() -> str:
    return fetch("/dialog")


@tool("Gesprächsprotokoll seit Spielstart (älteste zuerst), mit Proben. limit: Anzahl der letzten Zeilen.")
def get_dialog_history(limit: int = 50) -> str:
    return fetch(f"/dialoghistory?limit={limit}")


@tool("Offenes Stufenaufstiegsfenster: Seiten, Optionen der aktuellen Seite mit Beschreibung, Voraussetzungen "
      "und selectable, bisher Gewähltes. suche (Name) liefert volle Beschreibungen der passenden Optionen.")
def get_levelup(suche: str | None = None) -> str:
    return fetch("/levelup" + ("?" + urllib.parse.urlencode({"suche": suche}) if suche else ""))


@tool("Gebiet, Spielzeit, Gold, Schwierigkeitsgrad.")
def get_state() -> str:
    return fetch("/state")


def write_tool(description: str):
    return mcp.tool(
        description=description,
        annotations=ToolAnnotations(read_only_hint=False, destructive_hint=True, open_world_hint=False),
        structured_output=False,
    )


@write_tool("ÄNDERT DAS SPIEL: legt einen Gegenstand aus Inventar oder Truhe an. item: voller Name, bp oder die id aus einer Rückfrage. "
            "slot nur bei Rückfrage (Namen wie in get_character, z. B. ring1, mainHand).")
def equip_item(character: str, item: str, slot: str | None = None) -> str:
    return fetch("/action/equip", {"character": character, "item": item, "slot": slot})


@write_tool("ÄNDERT DAS SPIEL: legt den Gegenstand in diesem Platz ab (ins Inventar).")
def unequip_item(character: str, slot: str) -> str:
    return fetch("/action/unequip", {"character": character, "slot": slot})


@write_tool("ÄNDERT DAS SPIEL: setzt die automatisch benutzte Fähigkeit oder den Zaubertrick. "
            "Ohne ability wird die Automatik abgeschaltet. Zum Zurückstellen bp und spellbook aus 'before' nehmen.")
def set_auto_ability(character: str, ability: str | None = None, spellbook: str | None = None) -> str:
    return fetch("/action/auto", {"character": character, "ability": ability, "spellbook": spellbook})


@write_tool("ÄNDERT DAS SPIEL: schaltet eine umschaltbare Fähigkeit (z. B. Heftiger Angriff) ein oder aus.")
def set_toggle(character: str, ability: str, on: bool) -> str:
    return fetch("/action/toggle", {"character": character, "ability": ability, "on": on})


@write_tool("ÄNDERT DAS SPIEL (noch nicht endgültig): wählt im offenen Level-Up-Fenster eine Option der aktuellen "
            "Seite (name oder bp) oder wechselt mit page (Name oder Nummer) auf eine andere Seite. remove=true nimmt bei Fertigkeiten, "
            "Attributen und Zaubern etwas zurück.")
def levelup_select(option: str | None = None, page: str | None = None, remove: bool = False) -> str:
    return fetch("/action/levelup_select", {"option": option, "page": page, "remove": remove})


@write_tool("ENDGÜLTIG: schließt den Stufenaufstieg ab. Nur aufrufen, wenn der Nutzer das ausdrücklich verlangt, "
            "nie direkt im Anschluss an eine Auswahl ohne Rückfrage.")
def levelup_confirm() -> str:
    return fetch("/action/levelup_confirm", {})


@write_tool("Legt einen eigenen Spielstand 'Claude <Datum>' an. Vor einem Gespräch aufrufen: im Dialog geht es nicht.")
def create_save() -> str:
    return fetch("/action/create_save", {})


@write_tool("ÄNDERT DAS SPIEL, Story-Folgen möglich: wählt eine Dialogantwort. Nur auf ausdrücklichen Wunsch. "
            "answer_bp: id der Antwort, expected_dialog_bp: id des Dialogs, expected_cue: cue, alle aus get_dialog. "
            "Die erste Antwort eines Gesprächs braucht einen Spielstand aus den letzten 15 Spielminuten.")
def select_answer(answer_bp: str, expected_dialog_bp: str, expected_cue: str) -> str:
    return fetch("/action/select_answer",
                 {"answer_bp": answer_bp, "expected_dialog_bp": expected_dialog_bp, "expected_cue": expected_cue})


@write_tool("ÄNDERT DAS SPIEL: bereitet einen Zauber auf einem Grad vor (count-mal, ganz oder gar nicht). "
            "spell: Kennung aus get_spells (bp#Metamagie), bp oder deutscher Name.")
def prepare_spell(character: str, spellbook: str, spell: str, level: int, count: int = 1) -> str:
    return fetch("/action/prepare_spell",
                 {"character": character, "spellbook": spellbook, "spell": spell, "level": level, "count": count})


@write_tool("ÄNDERT DAS SPIEL: entfernt einen vorbereiteten Zauber (count-mal). "
            "slot: \"normal\" oder \"sonder\", falls es auf die Platzart ankommt (sonst zuerst normale Plätze).")
def unprepare_spell(character: str, spellbook: str, spell: str, level: int, count: int = 1,
                    slot: str | None = None) -> str:
    return fetch("/action/unprepare_spell",
                 {"character": character, "spellbook": spellbook, "spell": spell, "level": level, "count": count,
                  "slot": slot})


@tool("Plattenrätsel im aktuellen Gebiet: Felder mit Partner und Nachbarbeziehungen, gelegten Platten, alle Platten "
      "mit Symbol-IDs und ob es gelöst ist. Das Spiel prüft beim Einlegen keine Nachbarn. "
      "with_solution nur setzen, wenn ausdrücklich nach der Lösung gefragt wird (Spoiler).")
def get_puzzle(with_solution: bool = False) -> str:
    return fetch("/puzzle" + ("?with_solution=1" if with_solution else ""))


@write_tool("ÄNDERT DAS SPIEL: legt eine Platte (bp) auf ein Plattenfeld. drehung 0: erste Hälfte auf feld, "
            "180: erste Hälfte auf dem Partnerfeld. Das Spiel prüft keine Nachbarn, auch Unpassendes wird angenommen.")
def place_slab(feld: str, item: str, drehung: int = 0) -> str:
    return fetch("/action/place_slab", {"feld": feld, "item": item, "drehung": drehung})


@write_tool("ÄNDERT DAS SPIEL: nimmt die Platte von einem Plattenfeld zurück ins Inventar.")
def remove_slab(feld: str) -> str:
    return fetch("/action/remove_slab", {"feld": feld})


if __name__ == "__main__":
    mcp.run("stdio")
