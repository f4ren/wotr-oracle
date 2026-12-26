"""Startet server.py per stdio, listet die Tools und ruft eines auf: python smoke_test.py [tool] [name]"""
import asyncio
import sys
from pathlib import Path

from mcp import ClientSession, StdioServerParameters, stdio_client


async def main():
    params = StdioServerParameters(command=sys.executable, args=[str(Path(__file__).with_name("server.py"))])
    async with stdio_client(params) as (read, write), ClientSession(read, write) as session:
        await session.initialize()
        print([t.name for t in (await session.list_tools()).tools])
        tool = sys.argv[1] if len(sys.argv) > 1 else "get_state"
        args = {"name": sys.argv[2]} if len(sys.argv) > 2 else {}
        result = await session.call_tool(tool, args)
        print("Fehler:" if result.is_error else "OK:", result.content[0].text[:1500])


asyncio.run(main())
