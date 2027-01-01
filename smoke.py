"""Offline desktop test with a loopback-only HiBy simulator."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.parse import parse_qs, urlsplit
import hashlib
import json
import subprocess
import threading
import wave


class Player(BaseHTTPRequestHandler):
    files = {}
    uploads = 0

    def log_message(self, *args):
        pass

    def reply(self, body):
        self.send_response(200)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        url = urlsplit(self.path)
        path = parse_qs(url.query)["path"][0]
        if url.path == "/download":
            return self.reply(self.files[Path(path).name])
        assert url.path == "/list"
        if path == "/data/mnt/":
            entries = [{"name": "sd_0", "path": "/data/mnt/sd_0/"}]
        else:
            assert path == "/data/mnt/sd_0/"
            entries = [{"name": n, "size": len(v)} for n, v in self.files.items()]
        self.reply(json.dumps({"files": entries}).encode())

    def do_POST(self):
        assert self.path.startswith("/upload?")
        boundary = self.headers["Content-Type"].split("boundary=")[1].encode()
        raw = self.rfile.read(int(self.headers["Content-Length"]))
        assert b"\r\n\r\n/data/mnt/sd_0/\r\n" in raw
        part = raw.split(b'name="files[]"; filename="')[1]
        name = part.split(b'"')[0].decode()
        audio = part.split(b"\r\n\r\n", 1)[1].rsplit(b"\r\n--" + boundary, 1)[0]
        assert name not in self.files
        self.files[name] = audio if name != "10.wav" else b"!" + audio[1:]
        Player.uploads += 1
        self.reply(b"OK")


with TemporaryDirectory() as temp, ThreadingHTTPServer(("127.0.0.1", 0), Player) as server:
    root = Path(temp)
    album = root / "Тест"
    album.mkdir()
    for name in ("2.wav", "10.wav"):
        with wave.open(str(album / name), "wb") as wav:
            wav.setparams((1, 2, 44100, 0, "NONE", ""))
            wav.writeframes(bytes(44100 * 2 * 3))
    audio = (album / "2.wav").read_bytes()
    info = b"d6:lengthi%de4:name5:2.wav12:piece lengthi524288e6:pieces20:" % len(audio)
    (root / "test file.torrent").write_bytes(b"d4:info" + info + hashlib.sha1(audio).digest() + b"ee")
    threading.Thread(target=server.serve_forever, daemon=True).start()

    def change_file():
        Player.files["2.wav"] = b"!" + audio[1:]

    # Simulate another file taking the original name after the duplicate check.
    old_reply = Player.reply
    def reply(self, body):
        old_reply(self, body)
        if self.path.startswith("/download") and body == audio and Player.uploads == 1:
            self.__class__.reads += 1
            if self.reads == 2:
                change_file()
    Player.reads = 0
    Player.reply = reply
    try:
        subprocess.run(["out/Smoke.exe", temp, "127.0.0.1:%d" % server.server_port],
                       timeout=40, check=True)
        assert Player.uploads == 3
        assert Player.files["2__" + hashlib.sha256(audio).hexdigest()[:10].upper() + ".wav"] == audio
    finally:
        server.shutdown()
