"""A throwaway SSH server on 127.0.0.1 for tests/ssh.ps1: what Sessionwright's terminal needs of a server, and no more.

    python server.py <port> <folder>

<folder> holds host_key and client_key.pub (made by the test), gets home/ (what SFTP and SCP see) and server.log (what
the test reads: who signed in how, what was forwarded, which sizes the terminal had).

Two accounts: "demo" signs in with the password "password", "keyuser" with the client key. The shell is a toy: it sets a
title, greets, and answers every line with "you said: <line>"; "exit" ends it. Needs asyncssh (pip install asyncssh).
"""
import asyncio
import os
import sys
import time

import asyncssh

PORT, BASE = int(sys.argv[1]), os.path.abspath(sys.argv[2])
HOME = os.path.join(BASE, "home")
PUBLIC = asyncssh.read_public_key(os.path.join(BASE, "client_key.pub")).public_data


def note(text):
    with open(os.path.join(BASE, "server.log"), "a", encoding="utf-8") as log:
        log.write(text + "\n")


class Server(asyncssh.SSHServer):
    def begin_auth(self, username):
        return True

    def password_auth_supported(self):
        return True

    def validate_password(self, username, password):
        ok = username == "demo" and password == "password"
        note(f"password auth for {username}: {ok}")
        return ok

    def public_key_auth_supported(self):
        return True

    def validate_public_key(self, username, key):
        ok = username == "keyuser" and key.public_data == PUBLIC
        note(f"key auth for {username}: {ok}")
        return ok

    def connection_requested(self, dest_host, dest_port, orig_host, orig_port):
        # Connections on from here: a jump host's, a port forwarded with -L or -D.
        note(f"forward to {dest_host}:{dest_port}")
        return True

    def server_requested(self, listen_host, listen_port):
        # A port opened here that leads back to the client: -R.
        note(f"listen on {listen_host}:{listen_port}")
        return True


class SlowSftp(asyncssh.SFTPServer):
    def __init__(self, chan):
        super().__init__(chan, chroot=HOME)

    async def write(self, file_obj, offset, data):
        # Slow on purpose, and really so: scp sends many blocks at a time, sleeps side by side would not add up.
        time.sleep(0.008)
        return super().write(file_obj, offset, data)

    def exit(self):
        # As OpenSSH's sftp-server ends: with a status, which scp takes for success (none is a failure to it).
        try:
            self.channel.exit(0)
        except Exception as ex:  # noqa: BLE001
            note(f"exit status not sent: {ex}")


async def shell(process):
    user = process.get_extra_info("username")
    note(f"shell for {user}")
    process.stdout.write(f"\x1b]0;{user}@local: ~\x07Welcome to the local test server\r\n{user}@local:~$ ")
    while True:
        try:
            line = await process.stdin.readline()
        except asyncssh.TerminalSizeChanged as size:
            note(f"size {size.width}x{size.height}")
            continue
        except asyncssh.BreakReceived:
            break
        if not line or line.strip() == "exit":
            break
        process.stdout.write(f"you said: {line.strip()}\r\n{user}@local:~$ ")
    process.exit(0)


async def main():
    os.makedirs(HOME, exist_ok=True)
    await asyncssh.listen("127.0.0.1", PORT, server_factory=Server, server_host_keys=[os.path.join(BASE, "host_key")],
                          process_factory=shell, sftp_factory=SlowSftp, allow_scp=True)
    note("listening")
    await asyncio.Future()


asyncio.run(main())
