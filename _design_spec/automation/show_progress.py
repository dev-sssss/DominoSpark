#!/usr/bin/env python3
"""Turns Claude Code's stream-json output into a readable live log in the Terminal window."""
import json
import sys

for raw in sys.stdin:
    line = raw.strip()
    if not line:
        continue
    try:
        ev = json.loads(line)
    except ValueError:
        print(line[:300], flush=True)
        continue
    kind = ev.get("type")
    if kind == "assistant":
        for part in ev.get("message", {}).get("content", []):
            if part.get("type") == "text" and part.get("text", "").strip():
                print("\n" + part["text"].strip()[:1500], flush=True)
            elif part.get("type") == "tool_use":
                inp = part.get("input", {})
                detail = inp.get("command") or inp.get("file_path") or inp.get("pattern") or inp.get("description") or ""
                print(f"  -> {part.get('name')}: {str(detail).splitlines()[0][:160] if detail else ''}", flush=True)
    elif kind == "result":
        print("\n==== run finished: {} | turns={} | cost=${:.2f}".format(
            ev.get("subtype"), ev.get("num_turns"), float(ev.get("total_cost_usd") or 0)), flush=True)
