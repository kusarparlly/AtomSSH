"""Loopback SSH fixture. The shell echoes test input and never starts a subprocess."""

import asyncio
import pathlib
import sys
import tempfile

import asyncssh


class TestServer(asyncssh.SSHServer):
    fixture_port = 0

    def connection_requested(self, dest_host, dest_port, orig_host, orig_port):
        return dest_host == "127.0.0.1" and (
            dest_port == TestServer.fixture_port or (len(sys.argv) == 3 and dest_port == int(sys.argv[2]))
        )

    def auth_completed(self):
        with open(sys.argv[1], "a", encoding="utf-8") as log:
            log.write("login\n")

    def password_auth_supported(self):
        return True

    def public_key_auth_supported(self):
        return pathlib.Path(sys.argv[1]).with_name("authorized.pub").is_file()

    def validate_public_key(self, username, key):
        return username == "operator" and key == asyncssh.read_public_key(pathlib.Path(sys.argv[1]).with_name("authorized.pub"))

    def validate_password(self, username, password):
        return username == "operator" and password == "loopback-test-only"


async def echo_shell(process):
    if process.command:
        if "head -n1 /proc/stat" in process.command:
            process.stdout.write("cpu  40 0 10 50 0 0 0 0\nMemTotal: 1000\nMemAvailable: 250\ndisk 68% /\nnet 4096 512\n")
            process.exit(0)
        else:
            process.exit(1)
        return
    process.stdout.write("atomssh-pty-ready\r\n")
    while True:
        try:
            line = await process.stdin.readline()
        except asyncssh.TerminalSizeChanged:
            continue
        if not line:
            break
        if line.startswith("term-test "):
            payload = line.rstrip("\r\n").removeprefix("term-test ")
            process.stdout.write("bytes=" + payload.encode("latin-1").hex() + "\r\n")
        process.stdout.write("received: " + line)
    process.exit(0)


async def fixture_proxy(reader, writer, protocol):
    # Test relays accept only the SSH fixture's loopback address and ephemeral port.
    upstream = None
    try:
        if protocol == "http":
            request = (await reader.readuntil(b"\r\n\r\n")).split(b"\r\n")[0].split()
            if request[:2] != [b"CONNECT", f"127.0.0.1:{TestServer.fixture_port}".encode()]:
                return
            reply = b"HTTP/1.1 200 Connection established\r\n\r\n"
        else:
            version, count = await reader.readexactly(2)
            methods = await reader.readexactly(count)
            if version != 5 or 0 not in methods:
                return
            writer.write(bytes((5, 0)))
            await writer.drain()
            version, command, _, atyp = await reader.readexactly(4)
            if atyp == 1:
                host = ".".join(str(n) for n in await reader.readexactly(4))
            elif atyp == 3:
                host = (await reader.readexactly((await reader.readexactly(1))[0])).decode()
            else:
                return
            port = int.from_bytes(await reader.readexactly(2), "big")
            if (version, command, host, port) != (5, 1, "127.0.0.1", TestServer.fixture_port):
                return
            reply = bytes((5, 0, 0, 1, 127, 0, 0, 1, 0, 0))
        remote, upstream = await asyncio.open_connection("127.0.0.1", TestServer.fixture_port)
        writer.write(reply)
        await writer.drain()

        async def pipe(source, dest):
            while data := await source.read(8192):
                dest.write(data)
                await dest.drain()
        tasks = [asyncio.create_task(pipe(reader, upstream)), asyncio.create_task(pipe(remote, writer))]
        done, pending = await asyncio.wait(tasks, return_when=asyncio.FIRST_COMPLETED)
        for task in pending:
            task.cancel()
        await asyncio.gather(*tasks, return_exceptions=True)
    except (OSError, asyncio.IncompleteReadError):
        pass
    finally:
        writer.close()
        if upstream:
            upstream.close()


async def main():
    with tempfile.TemporaryDirectory() as directory:
        pathlib.Path(directory, "fixture.txt").write_text("AtomSSH", encoding="utf-8")
        pathlib.Path(directory, "logs").mkdir()
        server = await asyncssh.create_server(
            TestServer, "127.0.0.1", 0,
            server_host_keys=[asyncssh.generate_private_key("ssh-ed25519")],
            process_factory=echo_shell,
            encoding="latin-1",
            line_editor=False,
            sftp_factory=lambda channel: asyncssh.SFTPServer(channel, chroot=directory),
        )
        TestServer.fixture_port = server.get_port()
        socks = await asyncio.start_server(lambda r,w: fixture_proxy(r,w,"socks"), "127.0.0.1", 0)
        http = await asyncio.start_server(lambda r,w: fixture_proxy(r,w,"http"), "127.0.0.1", 0)
        print(server.get_port(), socks.sockets[0].getsockname()[1], http.sockets[0].getsockname()[1], flush=True)
        await asyncio.to_thread(sys.stdin.read)
        socks.close()
        http.close()
        server.close()
        await server.wait_closed()


asyncio.run(main())
