"""Local integration fixture. Serves a generated MP4 with HTTP Range and throttling."""
import argparse
import http.server
import pathlib
import re
import time

parser = argparse.ArgumentParser()
parser.add_argument("root", type=pathlib.Path)
parser.add_argument("--port", type=int, default=18761)
args = parser.parse_args()


class Handler(http.server.BaseHTTPRequestHandler):
    def do_HEAD(self):
        self.serve(False)

    def do_GET(self):
        self.serve(True)

    def serve(self, body):
        name = self.path.split("?", 1)[0]
        if name not in ("/sample.mp4", "/slow.mp4"):
            self.send_error(404)
            return
        data = args.root / "sample.mp4"
        size = data.stat().st_size
        start, end = 0, size - 1
        match = re.fullmatch(r"bytes=(\d+)-(\d*)", self.headers.get("Range", ""))
        if match:
            start = int(match[1])
            end = min(int(match[2]) if match[2] else end, end)
            if start >= size or start > end:
                self.send_response(416)
                self.send_header("Content-Range", f"bytes */{size}")
                self.end_headers()
                return
        self.send_response(206 if match else 200)
        self.send_header("Content-Type", "video/mp4")
        self.send_header("Content-Length", str(end - start + 1))
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("Last-Modified", "Wed, 01 Jan 2025 00:00:00 GMT")
        if match:
            self.send_header("Content-Range", f"bytes {start}-{end}/{size}")
        self.end_headers()
        if not body:
            return
        # yt-dlp can start its first transfer with Range: bytes=0-. Slow that
        # request too; a positive offset marks the actual resumed transfer.
        slow = name == "/slow.mp4" and start == 0
        try:
            with data.open("rb") as stream:
                stream.seek(start)
                left = end - start + 1
                while left:
                    chunk = stream.read(min(24576, left))
                    if not chunk:
                        break
                    self.wfile.write(chunk)
                    self.wfile.flush()
                    left -= len(chunk)
                    if slow:
                        time.sleep(0.2)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass


server = http.server.ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
print(f"FIXTURE http://127.0.0.1:{args.port}", flush=True)
server.serve_forever()
