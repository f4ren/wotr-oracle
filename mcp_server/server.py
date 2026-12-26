"""Nur lesender MCP-Server für die UMM-Mod WrathStateExport."""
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
    instructions="Liest den Spielzustand von Pathfinder: Wrath of the Righteous (nur lesend). "
    "Namen sind deutsch, 'bp' ist der eindeutige Blueprint-Name.",
)


def fetch(path: str) -> str:
    try:
        with OPENER.open(BASE + path, timeout=15) as response:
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
      "Ereignisoptionen mit Auswirkungen (effects), bei aufstiegsbereiten Generälen die angebotenen Fähigkeiten (levelUp).")
def get_crusade() -> str:
    return fetch("/crusade")


@tool("Bereits getroffene Story-Entscheidungen (nur Gewähltes, keine Spoiler).")
def get_decisions() -> str:
    return fetch("/decisions")


@tool("Zauber eines Charakters mit Beschreibungen aus dem Spiel. level begrenzt auf einen Zaubergrad.")
def get_spells(name: str, level: int | None = None) -> str:
    path = "/spells/" + urllib.parse.quote(name, safe="")
    return fetch(path if level is None else f"{path}/{level}")


@tool("Laufender Dialog: Sprecher, Text, Antworten mit den angezeigten Bedingungen.")
def get_dialog() -> str:
    return fetch("/dialog")


@tool("Gesprächsprotokoll seit Spielstart (älteste zuerst), mit Proben. limit: Anzahl der letzten Zeilen.")
def get_dialog_history(limit: int = 50) -> str:
    return fetch(f"/dialoghistory?limit={limit}")


@tool("Offenes Level-Up-Fenster: Optionen der aktiven Seite und bisherige Auswahl.")
def get_levelup() -> str:
    return fetch("/levelup")


@tool("Gebiet, Spielzeit, Gold, Schwierigkeitsgrad.")
def get_state() -> str:
    return fetch("/state")


if __name__ == "__main__":
    mcp.run("stdio")
