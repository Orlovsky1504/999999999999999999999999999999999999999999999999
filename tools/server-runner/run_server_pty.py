#!/usr/bin/env python3
"""Запуск SCP:SL dedicated server под PTY: имитация интерактивной консоли.

Использование: run_server_pty.py <секунды> <лог-файл> [команда1,команда2,...]
Команды отправляются в консоль сервера с интервалом 3 сек после старта.
"""
import os
import pty
import select
import sys
import time
import signal

SECONDS = int(sys.argv[1]) if len(sys.argv) > 1 else 60
OUT = sys.argv[2] if len(sys.argv) > 2 else "/home/user/pty_out.log"
CMDS = sys.argv[3].split(",") if len(sys.argv) > 3 and sys.argv[3] else []

SERVER_DIR = os.environ.get("SCPSL_DIR", "/home/user/scpsl_server")
ENV = os.environ.copy()
ENV["HOME"] = os.environ.get("SCPSL_HOME", "/home/user/fakehome")
ENV.pop("DISPLAY", None)

pid, fd = pty.fork()
if pid == 0:
    os.chdir(SERVER_DIR)
    port = os.environ.get("SCPSL_PORT", "7777")
    args = ["./SCPSL.x86_64", "-nographics", "-stdout", "-port" + port]
    os.execve(os.path.join(SERVER_DIR, "SCPSL.x86_64"), args, ENV)

start = time.time()
buf = b""
sent = 0
deadline_cmds = 6  # первая команда через ~6 сек
try:
    while time.time() - start < SECONDS:
        r, _, _ = select.select([fd], [], [], 0.5)
        if fd in r:
            try:
                data = os.read(fd, 65536)
            except OSError:
                break
            if not data:
                break
            buf += data
            if len(buf) > 4_000_000:
                buf = buf[-2_000_000:]
        # отправка команд
        if sent < len(CMDS) and time.time() - start >= deadline_cmds + sent * 3:
            os.write(fd, CMDS[sent].encode() + b"\n")
            sent += 1
        # жив ли процесс?
        try:
            done, _ = os.waitpid(pid, os.WNOHANG)
            if done != 0:
                break
        except ChildProcessError:
            break
finally:
    try:
        os.kill(pid, signal.SIGTERM)
    except ProcessLookupError:
        pass
    # добираем остаток вывода
    end = time.time() + 3
    while time.time() < end:
        r, _, _ = select.select([fd], [], [], 0.3)
        if fd in r:
            try:
                data = os.read(fd, 65536)
            except OSError:
                break
            if not data:
                break
            buf += data
        else:
            break
    try:
        os.waitpid(pid, os.WNOHANG)
    except ChildProcessError:
        pass

with open(OUT, "wb") as f:
    f.write(buf)
print(f"captured {len(buf)} bytes -> {OUT}")
