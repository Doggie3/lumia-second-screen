"""Loopback MJPEG relay.

The Windows Firewall on this PC already permits inbound connections for this
particular python.exe.  Keeping the long-lived HTTP loopback-only in the C#
host and using this tiny TCP forwarder in front gives the phone a stable LAN
address without changing any firewall rule or requiring administrator rights.
"""
from __future__ import annotations

import argparse
import asyncio
import contextlib
import sys
import time


async def pump(reader: asyncio.StreamReader, writer: asyncio.StreamWriter,
               state: dict, direction: str) -> None:
    try:
        while True:
            chunk = await reader.read(65536)
            if not chunk:
                break
            state[direction] = state.get(direction, 0) + len(chunk)
            if direction == "up" and not state.get("request_line"):
                first_line = chunk.split(b"\r\n", 1)[0]
                state["request_line"] = first_line.decode("latin1", "replace")[:120]
            writer.write(chunk)
            await writer.drain()
    except (ConnectionError, OSError, asyncio.CancelledError):
        pass
    finally:
        with contextlib.suppress(Exception):
            writer.close()
            await writer.wait_closed()


async def handle(client_reader: asyncio.StreamReader, client_writer: asyncio.StreamWriter,
                 upstream_host: str, upstream_port: int, log_path: str | None) -> None:
    state: dict = {}
    started = time.monotonic()
    try:
        up_reader, up_writer = await asyncio.open_connection(upstream_host, upstream_port)
    except OSError:
        if log_path:
            _log(log_path, f"refused peer={client_writer.get_extra_info('peername')}")
        client_writer.close()
        with contextlib.suppress(Exception):
            await client_writer.wait_closed()
        return
    await asyncio.gather(
        pump(client_reader, up_writer, state, "up"),
        pump(up_reader, client_writer, state, "down"),
        return_exceptions=True,
    )
    if log_path:
        _log(log_path, f"close peer={client_writer.get_extra_info('peername')} "
                       f"ms={int((time.monotonic() - started) * 1000)} "
                       f"up={state.get('up', 0)} down={state.get('down', 0)} "
                       f"req={state.get('request_line', '')!r}")


def _log(path: str, line: str) -> None:
    try:
        with open(path, "a", encoding="utf-8") as handle:
            handle.write(time.strftime("%H:%M:%S ") + line + "\n")
    except OSError:
        pass


async def main_async(args: argparse.Namespace) -> None:
    async def callback(reader: asyncio.StreamReader, writer: asyncio.StreamWriter) -> None:
        await handle(reader, writer, args.upstream_host, args.upstream_port, args.log)

    server = await asyncio.start_server(
        callback, host=args.listen_host, port=args.listen_port, reuse_address=False
    )
    print(f"Lumia relay listening on {args.listen_host}:{args.listen_port} -> "
          f"{args.upstream_host}:{args.upstream_port}", flush=True)
    async with server:
        await server.serve_forever()


def main() -> int:
    parser = argparse.ArgumentParser(description="Loopback TCP relay for Lumia 副屏")
    parser.add_argument("--listen-host", default="0.0.0.0")
    parser.add_argument("--listen-port", type=int, default=47890)
    parser.add_argument("--upstream-host", default="127.0.0.1")
    parser.add_argument("--upstream-port", type=int, default=47892)
    parser.add_argument("--log", default=None)
    args = parser.parse_args()
    try:
        if sys.platform == "win32":
            asyncio.set_event_loop_policy(asyncio.WindowsSelectorEventLoopPolicy())
        asyncio.run(main_async(args))
    except KeyboardInterrupt:
        return 0
    except Exception as exc:
        print(f"relay error: {exc}", file=sys.stderr, flush=True)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
