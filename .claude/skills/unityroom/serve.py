"""Serves Builds/unityroom on localhost to try the gzip WebGL build as unityroom would."""
import functools
import http.server
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[3] / "Builds" / "unityroom"
TYPES = {".js": "application/javascript", ".wasm": "application/wasm", ".data": "application/octet-stream"}


class Handler(http.server.SimpleHTTPRequestHandler):
    def guess_type(self, path):
        name = str(path)
        if name.endswith(".gz"):
            name = name[:-3]
        return TYPES.get(pathlib.Path(name).suffix) or super().guess_type(name)

    def end_headers(self):
        if self.path.split("?")[0].endswith(".gz"):
            self.send_header("Content-Encoding", "gzip")
        self.send_header("Cache-Control", "no-store")
        super().end_headers()


if __name__ == "__main__":
    handler = functools.partial(Handler, directory=str(ROOT))
    http.server.ThreadingHTTPServer(("127.0.0.1", 8765), handler).serve_forever()
