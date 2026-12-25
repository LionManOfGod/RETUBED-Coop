# Takes recordings from the voice booth and saves them on this PC. Run: python receive.py <folder>
# It listens on this PC only. A tunnel gives it an https address, which goes into the link:
#   https://lionmanofgod.github.io/RETUBED-Coop/voices/?to=<https address>/<key>
# Only who has the key can send, only zips of recordings are kept, and nothing can be read back.
import http.server, io, os, re, secrets, sys, threading, time, zipfile
MOST, PORT = 80 * 1024 * 1024, 8791
folder = os.path.abspath(sys.argv[1])
os.makedirs(folder, exist_ok=True)
keyfile = os.path.join(folder, 'key.txt')
if not os.path.exists(keyfile): open(keyfile, 'w').write(secrets.token_urlsafe(18))
key = open(keyfile).read().strip()
lock = threading.Lock()

def good(data):
    try:
        with zipfile.ZipFile(io.BytesIO(data)) as z:
            files = z.infolist()
            return 0 < len(files) <= 500 and sum(f.file_size for f in files) <= 2 * MOST and \
                all(re.fullmatch(r'[a-z0-9-]+/([a-z0-9-]+\.wav|lines\.txt|credits\.txt)', f.filename) for f in files)
    except Exception: return False

class Take(http.server.BaseHTTPRequestHandler):
    timeout = 120
    def say(self, code, text):
        body = text.encode()
        self.send_response(code)
        self.send_header('Access-Control-Allow-Origin', '*')
        self.send_header('Access-Control-Allow-Methods', 'POST')
        self.send_header('Access-Control-Allow-Headers', '*')
        self.send_header('Content-Type', 'text/plain')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)
    def do_OPTIONS(self): self.say(204, '')
    def do_GET(self): self.say(404, 'Nothing here.')
    def do_POST(self):
        path, _, name = self.path.partition('?')
        if not secrets.compare_digest(path.strip('/').encode(), key.encode()): return self.say(404, 'Nothing here.')
        size = int(self.headers.get('Content-Length') or 0)
        if not 0 < size <= MOST: return self.say(413, 'Too large.')
        data = self.rfile.read(size)
        if len(data) != size or not good(data): return self.say(400, 'Not a voice file.')
        name = re.sub(r'[^a-z0-9-]', '', name.lower())[:60] or 'voices'
        with lock:
            if sum(os.path.getsize(os.path.join(folder, f)) for f in os.listdir(folder)) > 40 * MOST: return self.say(507, 'Full.')
            file = os.path.join(folder, f'{time.strftime("%Y%m%d-%H%M%S")}-{secrets.token_hex(2)}-{name}.zip')
            with open(file, 'wb') as out: out.write(data)
        print('RECEIVED', file, size, flush=True)
        self.say(200, 'Saved.')
    def log_message(self, *_): pass

print('ready', PORT, flush=True)
http.server.ThreadingHTTPServer(('127.0.0.1', PORT), Take).serve_forever()
