"""End-to-end test of the browser extension, with screenshots of every state. Standard library only, no Node.

  python tools/test-extension.py [--exe SOURDOH.exe] [--hid hid.py] [--shots DIR] [--only NAME[,NAME]]

Runs Microsoft Edge headless with a throw-away profile and the extension loaded, and drives it over the DevTools protocol:
  links     address rules (clean links, page kinds, cookie domains) inside the service worker
  states    the panel in every state, dark and light, against a stand-in for the app (it can also play older and future versions)
  themes    the app's theme and accent on every page, changed while open, with an app that sends none or nonsense
  flow      buttons, keyboard, menus, cookies, starting a closed app, service worker stopped in between
  app       the same panel against the real SOURDOH.exe (needs --exe; --hid runs it on a desktop of its own)
  readme    draws the panel for the README (only when asked for)
Give each of several runs its own --lane number and they can run at the same time.
Everything lives in out/ext-test. Real settings, browsers and ports are not touched."""
import argparse, base64, hashlib, http.server, json, os, shutil, socket, struct, subprocess, sys, threading, time, urllib.parse, urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXT = os.path.join(ROOT, 'extension')
ap = argparse.ArgumentParser()
ap.add_argument('--exe'); ap.add_argument('--hid'); ap.add_argument('--shots'); ap.add_argument('--only', default='links,states,themes,flow,app')
ap.add_argument('--lane', type=int, default=0); ap.add_argument('--edge', default=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe')
A = ap.parse_args()
OUT = os.path.join(ROOT, 'out', 'ext-test' + (str(A.lane) if A.lane else '')); SHOTS = A.shots or os.path.join(OUT, 'shots')
FAKE, REAL, OTHER = (p + 10 * A.lane for p in (41831, 41827, 41833))
passed = failed = 0


def check(name, ok, detail=''):
    global passed, failed
    if ok: passed += 1
    else: failed += 1
    print(('PASS  ' if ok else 'FAIL  ') + name + ('' if ok or detail == '' else '  -  ' + str(detail)[:400]), flush=True)


# ------------------------------------------------------------------ a tiny WebSocket / DevTools client
class Ws:
    def __init__(self, url):
        u = urllib.parse.urlparse(url)
        self.s = socket.create_connection((u.hostname, u.port), 10); self.s.settimeout(None)
        self.s.sendall((f'GET {u.path} HTTP/1.1\r\nHost: {u.netloc}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\n'
                        f'Sec-WebSocket-Key: {base64.b64encode(os.urandom(16)).decode()}\r\n\r\n').encode())
        self.f = self.s.makefile('rb')
        if b'101' not in self.f.readline(): raise OSError('no websocket')
        while self.f.readline().strip(): pass

    def send(self, text):
        b, m = text.encode(), os.urandom(4)
        n = len(b)
        head = bytes([0x81]) + (bytes([0x80 | n]) if n < 126 else bytes([0xFE]) + struct.pack('>H', n) if n < 65536 else bytes([0xFF]) + struct.pack('>Q', n))
        k = (m * (n // 4 + 1))[:n]
        self.s.sendall(head + m + (int.from_bytes(b, 'big') ^ int.from_bytes(k, 'big')).to_bytes(n, 'big'))

    def recv(self):
        out = b''
        while True:
            h = self.f.read(2)
            if len(h) < 2: return None
            n = h[1] & 127
            if n == 126: n = struct.unpack('>H', self.f.read(2))[0]
            elif n == 127: n = struct.unpack('>Q', self.f.read(8))[0]
            d = self.f.read(n)
            if h[0] & 15 == 8: return None
            if h[0] & 15 in (0, 1): out += d
            if h[0] & 128 and h[0] & 15 in (0, 1): return out.decode('utf-8', 'replace')


class Cdp:
    """one browser connection; sessions are addressed by id"""
    def __init__(self, url):
        self.ws, self.n, self.wait, self.events, self.lock = Ws(url), 0, {}, [], threading.Lock()
        threading.Thread(target=self.read, daemon=True).start()

    def read(self):
        while True:
            try: t = self.ws.recv()
            except OSError: t = None
            if t is None: return
            m = json.loads(t)
            if 'id' in m:
                w = self.wait.get(m['id'])
                if w: w[1] = m; w[0].set()
            else: self.events.append(m)

    def call(self, method, params=None, session=None, timeout=15):
        with self.lock:
            self.n += 1; i = self.n; w = self.wait[i] = [threading.Event(), None]
            self.ws.send(json.dumps(dict({'id': i, 'method': method, 'params': params or {}}, **({'sessionId': session} if session else {}))))
        if not w[0].wait(timeout): raise TimeoutError(method)
        del self.wait[i]
        if 'error' in w[1]: raise RuntimeError(method + ': ' + w[1]['error'].get('message', ''))
        return w[1]['result']


class Page:
    def __init__(self, target): self.t = target; self.s = B.call('Target.attachToTarget', {'targetId': target, 'flatten': True})['sessionId']
    def call(self, m, p=None, timeout=15): return B.call(m, p, self.s, timeout)

    def js(self, code, timeout=15):
        r = self.call('Runtime.evaluate', {'expression': code, 'awaitPromise': True, 'returnByValue': True, 'userGesture': True}, timeout)
        if 'exceptionDetails' in r: raise RuntimeError(code[:120] + ' -> ' + (r['exceptionDetails'].get('exception', {}).get('description') or r['exceptionDetails']['text']))
        return r['result'].get('value')

    def until(self, code, seconds=6):
        end = time.time() + seconds
        while time.time() < end:
            try:
                if self.js(code): return True
            except (RuntimeError, TimeoutError): pass
            time.sleep(0.04)
        return False

    def key(self, key, code=None, text=None):
        vk = {'Enter': 13, 'ArrowRight': 39, 'ArrowLeft': 37, 'ArrowDown': 40, 'ArrowUp': 38, 'Tab': 9, 'Home': 36, 'End': 35, ' ': 32}.get(key, 0)
        p = {'key': key, 'code': code or key, 'windowsVirtualKeyCode': vk}
        if key == 'Enter': text = '\r'
        self.call('Input.dispatchKeyEvent', dict(p, type='keyDown', **({'text': text} if text else {})))
        self.call('Input.dispatchKeyEvent', dict(p, type='keyUp'))

    def shot(self, name, full=False):
        os.makedirs(SHOTS, exist_ok=True)
        d = self.call('Page.captureScreenshot', {'format': 'png', 'captureBeyondViewport': full})['data']
        with open(os.path.join(SHOTS, name + '.png'), 'wb') as f: f.write(base64.b64decode(d))

    def close(self):
        try: B.call('Target.closeTarget', {'targetId': self.t})
        except (RuntimeError, TimeoutError): pass


def targets(): return B.call('Target.getTargets')['targetInfos']


WORKER = None
def worker():
    """the service worker, started if the browser has stopped it"""
    global WORKER
    for i in range(80):
        for t in targets():
            if t['type'] != 'service_worker' or EID not in t['url']: continue
            if not WORKER or WORKER.t != t['targetId']: WORKER = Page(t['targetId'])
            # a session opened while the worker is still starting never answers: open another one
            try: WORKER.call('Runtime.evaluate', {'expression': 'chrome.storage.sync.get(null).then(() => buildMenus && 1)', 'awaitPromise': True}, 1.5); return WORKER
            except (TimeoutError, RuntimeError): WORKER = None
        if i % 20 == 5:
            p = open_page('about:blank'); p.call('Page.navigate', {'url': f'chrome-extension://{EID}/options.html'}); time.sleep(0.5)
            p.js('chrome.runtime.sendMessage({type:"launchInfo",id:"none"})'); p.close()
        time.sleep(0.05)
    raise RuntimeError('no service worker')


def open_page(url, w=360, h=600, scheme='dark', scale=2):
    p = Page(B.call('Target.createTarget', {'url': 'about:blank'})['targetId'])
    p.call('Page.enable'); p.call('Runtime.enable')
    p.call('Network.enable'); p.call('Network.setBlockedURLs', {'urls': ['*127.0.0.1:41717/*']})   # a real SOURDOH may be running there
    p.call('Emulation.setDeviceMetricsOverride', {'width': w, 'height': h, 'deviceScaleFactor': scale, 'mobile': False})
    p.call('Emulation.setEmulatedMedia', {'features': [{'name': 'prefers-color-scheme', 'value': scheme}]})
    if url != 'about:blank':
        p.call('Page.navigate', {'url': url})
        p.until('document.readyState === "complete" && location.href !== "about:blank"')
    return p


def ext(path): return f'chrome-extension://{EID}/{path}'
def popup(url='', title='', status='', scheme='dark'):
    return open_page(ext('popup.html') + '?' + urllib.parse.urlencode({'url': url, 'title': title, 'status': status}), scheme=scheme)


# ------------------------------------------------------------------ a stand-in for the app
class App:
    PRESETS = [dict(id=i, name=n, hint='', builtin=True, mode='video') for i, n in [
        ('best', 'Best quality (MKV)'), ('mp4', 'Best quality MP4'), ('h264', 'Editor-ready MP4 (H.264)'), ('1080', '1080p MP4'), ('720', '720p MP4'), ('mp3', 'MP3 audio (320 kbps)'),
        ('m4a', 'M4A audio (original AAC)'), ('audio', 'Best audio (original format)'), ('thumb', 'Thumbnail (JPG)'), ('subs', 'Subtitles only (SRT)')]]

    def __init__(self): self.reset()
    def reset(self):
        self.jobs, self.known, self.trusted, self.ready, self.hold, self.paused, self.log, self.app, self.presets = [], None, True, True, None, False, [], 'SOURDOH', list(self.PRESETS)
        self.old = False; self.delay = 0; self.summary = ''; self.answer = None; self.accent = '#3B82F6'; self.theme = None

    def handle(self, method, path, query, body, origin):
        self.log.append((method, path, body, origin))
        if self.old and method == 'POST' and path == '/api/known': return 404, dict(ok=False, error='not found')
        if path == '/api/ping': return 200, dict(ok=True, app=self.app, version='1.0.0', ready=self.ready, trusted=self.trusted, accent=self.accent, **({'theme': self.theme} if isinstance(self.theme, dict) else {}))
        if method == 'POST' and not self.trusted:
            if self.answer is None: return 403, dict(ok=False, error='This extension is not allowed yet.', needsApproval=True)
            time.sleep(self.answer); self.trusted = True
        if path == '/api/pair': return 200, dict(ok=True, trusted=True)
        if path == '/api/presets': return 200, {'ok': True, 'presets': self.presets, 'default': 'mp4'}
        if path == '/api/jobs': return 200, dict({'ok': True, 'jobs': self.jobs, 'summary': self.summary, 'paused': self.paused}, **({} if self.old else {'hold': self.hold}), **({'themeId': self.theme['id']} if isinstance(self.theme, dict) else {}))
        if path == '/api/known' and not self.old: return 200, dict(ok=True, known=self.known and dict(dict(exists=True), **self.known))
        if path == '/api/download':
            time.sleep(self.delay)
            self.jobs.insert(0, job('n%d' % len(self.jobs), body.get('title') or body['url'], 'queued', statusText='Queued'))
            return 200, dict(ok=True, queued=1, preset='Best quality MP4')
        if path == '/api/action':
            for j in self.jobs:
                if j['id'] == body.get('id'): j['status'] = {'pause': 'paused', 'resume': 'queued', 'cancel': 'cancelled', 'retry': 'queued'}.get(body['action'], j['status']); j['statusText'] = j['status'].capitalize()
            if body['action'] in ('pauseAll', 'resumeAll'): self.paused = body['action'] == 'pauseAll'
            return 200, dict(ok=True)
        if path in ('/api/open', '/api/show'): return 200, dict(ok=True)
        return 404, dict(ok=False, error='not found')

    def calls(self, path): return [c for c in self.log if c[1] == path]


def job(i, title, status, progress=0, **k): return dict(dict(id=i, title=title, status=status, statusText=status.capitalize(), progress=progress, speed='', eta='', info='', error='', sub=''), **k)


def serve(app, port):
    class H(http.server.BaseHTTPRequestHandler):
        def log_message(self, *a): pass
        def go(self):
            u = urllib.parse.urlparse(self.path); n = int(self.headers.get('Content-Length') or 0); raw = self.rfile.read(n)
            if app is None: code, res = 200, None
            else: code, res = app.handle(self.command, u.path, urllib.parse.parse_qs(u.query), json.loads(raw) if raw.strip() else {}, self.headers.get('Origin'))
            b = b'<html>It works!</html>' if res is None else json.dumps(res).encode()
            try:
                self.send_response(code)
                if (self.headers.get('Origin') or '').startswith('chrome-extension://'):
                    for h, v in (('Origin', self.headers['Origin']), ('Headers', 'Content-Type'), ('Methods', 'GET, POST, OPTIONS')): self.send_header('Access-Control-Allow-' + h, v)
                self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
            except OSError: pass
        do_GET = do_POST = do_OPTIONS = go
    s = http.server.ThreadingHTTPServer(('127.0.0.1', port), H); s.daemon_threads = True
    threading.Thread(target=s.serve_forever, daemon=True).start()
    return s


def options(**k):
    """fresh options for the next test, and nothing remembered"""
    for _ in range(4):
        W = worker()
        try:
            W.js(f'''(async () => {{ self.step = 1; await chrome.storage.sync.clear(); self.step = 2; await chrome.storage.local.clear(); self.step = 3; await chrome.storage.session.clear(); self.step = 4;
              await chrome.storage.sync.set({json.dumps(dict({"port": FAKE}, **k))}); self.step = 5; await buildMenus(); self.step = 6; }})()''', 4)
            return W
        except TimeoutError:
            try: print('      options: stuck at step', W.call('Runtime.evaluate', {'expression': 'self.step'}, 2)['result'].get('value'))
            except TimeoutError: print('      options: the worker does not answer')
    raise RuntimeError('options could not be set')


VIDEO = 'https://www.youtube.com/watch?v=jNQXAC9IVRw&t=4s&pp=ygU'
TITLE = '(3) Building a Tiny Cabin in the Woods Start to Finish - Full Documentary, No Talking - YouTube'


# ------------------------------------------------------------------ tests
def test_links():
    W = options()
    js = lambda f, *a: W.js(f + '(' + ','.join(json.dumps(x) for x in a) + ')')
    Y = 'https://www.youtube.com/watch?v=jNQXAC9IVRw'
    for keep, url, want in [
        (0, 'https://youtu.be/jNQXAC9IVRw?si=abc&t=10', Y), (1, 'https://youtu.be/jNQXAC9IVRw?list=PL12', Y + '&list=PL12'), (0, 'https://m.youtube.com/watch?v=jNQXAC9IVRw&feature=share', Y),
        (0, 'https://www.youtube.com/watch?v=jNQXAC9IVRw&list=PL12&index=3', Y), (1, 'https://www.youtube.com/watch?v=jNQXAC9IVRw&list=PL12&index=3', Y + '&list=PL12'),
        (0, 'https://www.youtube.com/live/jNQXAC9IVRw?feature=x', Y), (0, 'https://www.youtube-nocookie.com/embed/jNQXAC9IVRw?rel=0', Y), (0, 'https://www.youtube.com/shorts/jNQXAC9IVRw?feature=share', 'https://www.youtube.com/shorts/jNQXAC9IVRw'),
        (0, 'https://www.youtube.com/embed/videoseries?list=PL12', 'https://www.youtube.com/playlist?list=PL12'), (0, 'https://www.youtube.com/embed/live_stream?channel=UCabc', 'https://www.youtube.com/channel/UCabc/live'),
        (0, 'https://music.youtube.com/watch?v=jNQXAC9IVRw&si=x', 'https://music.youtube.com/watch?v=jNQXAC9IVRw'), (0, 'https://www.youtube.com/playlist?list=PL12&si=x', 'https://www.youtube.com/playlist?list=PL12'),
        (0, 'https://www.youtube.com/redirect?event=d&q=https%3A%2F%2Fvimeo.com%2F1234567', 'https://vimeo.com/1234567'), (0, 'https://www.youtube.com/@name/videos', 'https://www.youtube.com/@name/videos'),
        (0, 'https://www.instagram.com/reel/Cabc/?igsh=xyz&utm_source=qr', 'https://www.instagram.com/reel/Cabc/'), (0, 'https://x.com/a/status/12?s=20&t=ab', 'https://x.com/a/status/12'),
        (0, 'https://www.tiktok.com/@a/video/712?is_from_webapp=1&sender_device=pc', 'https://www.tiktok.com/@a/video/712'), (0, 'https://vimeo.com/123456789/ab12cd?share=copy', 'https://vimeo.com/123456789/ab12cd'),
        (0, 'https://player.vimeo.com/video/123456789?h=ab12', 'https://player.vimeo.com/video/123456789?h=ab12'), (0, 'https://www.bilibili.com/video/BV1x?p=2&spm_id_from=3.1&vd_source=9', 'https://www.bilibili.com/video/BV1x?p=2'),
        (0, 'https://soundcloud.com/a/b?si=1&utm_medium=text', 'https://soundcloud.com/a/b'), (0, 'https://example.com/v?id=5&utm_source=x&fbclid=y', 'https://example.com/v?id=5'),
        (0, 'https://example.com/a?q=a+b%20c&x', 'https://example.com/a?q=a+b%20c&x'), (0, 'https://www.facebook.com/watch/?v=123&fbclid=1', 'https://www.facebook.com/watch/?v=123'), (0, 'not a link', 'not a link')]:
        got = js('sourdohCleanUrl', url, bool(keep)); check('clean ' + url[:70], got == want, got)
    for want, urls in {
        'video': [VIDEO, 'https://youtu.be/abc', 'https://www.youtube.com/shorts/abcdef', 'https://www.instagram.com/p/abc/', 'https://www.instagram.com/name/reel/abc/', 'https://www.facebook.com/watch/?v=1', 'https://www.facebook.com/share/v/abc/',
                  'https://x.com/a/status/1', 'https://www.tiktok.com/@a/video/7', 'https://vm.tiktok.com/ZM/', 'https://www.twitch.tv/videos/1', 'https://www.twitch.tv/name', 'https://clips.twitch.tv/Slug', 'https://soundcloud.com/a/b',
                  'https://vimeo.com/12345678', 'https://www.reddit.com/r/a/comments/1/b/', 'https://v.redd.it/abc', 'https://www.dailymotion.com/video/x1', 'https://a.bandcamp.com/track/b', 'https://streamable.com/abc', 'https://kick.com/name',
                  'https://rumble.com/v1abc-title.html', 'https://bsky.app/profile/a/post/b', 'https://example.com/some/video'],
        'list': ['https://www.youtube.com/playlist?list=PL1', 'https://www.youtube.com/@name', 'https://www.youtube.com/channel/UC1', 'https://www.tiktok.com/@name', 'https://soundcloud.com/a/sets/b', 'https://soundcloud.com/a', 'https://a.bandcamp.com/album/b', 'https://a.bandcamp.com/', 'https://www.twitch.tv/name/videos'],
        'none': ['https://www.youtube.com/', 'https://www.youtube.com/feed/subscriptions', 'https://www.youtube.com/results?search_query=a', 'https://www.youtube.com/watch', 'https://www.instagram.com/', 'https://www.instagram.com/explore/', 'https://www.instagram.com/reels/audio/123/',
                 'https://www.facebook.com/', 'https://x.com/home', 'https://www.tiktok.com/foryou', 'https://www.twitch.tv/', 'https://www.twitch.tv/directory/game', 'https://soundcloud.com/discover', 'https://vimeo.com/', 'https://www.reddit.com/r/videos/',
                 'https://example.com/', 'chrome://extensions/', '']}.items():
        bad = [(u, js('sourdohPageKind', u)) for u in urls if js('sourdohPageKind', u) != want]; check('page kind: ' + want, not bad, bad)
    for url, want in [('https://youtu.be/a', 'youtube.com'), ('https://m.youtube.com/watch?v=1', 'youtube.com'), ('https://www.bbc.co.uk/x', 'bbc.co.uk'), ('https://twitter.com/a/status/1', 'x.com'), ('http://192.168.1.20/v', '192.168.1.20'), ('http://nas/v', 'nas')]:
        got = js('sourdohCookieDomain', url); check('cookie domain ' + url, got == want, got)
    fits = lambda d, u, host=False: js('sourdohCookieFits', dict(domain=d, hostOnly=host), u)
    check('cookies: a neighbour on a shared domain is left out', fits('alice.github.io', 'https://alice.github.io/v') and not fits('bob.github.io', 'https://alice.github.io/v'))
    check('cookies: youtube.com yes, google.com no', fits('.youtube.com', VIDEO) and not fits('.google.com', VIDEO) and not fits('.notyoutube.com', VIDEO))
    for t, u, want in [(TITLE, VIDEO, 'Building a Tiny Cabin in the Woods Start to Finish - Full Documentary, No Talking'), ('YouTube', VIDEO, ''), ('Clip | TikTok', 'https://www.tiktok.com/@a/video/7', 'Clip'), ('A - B', VIDEO, 'A - B')]:
        got = js('sourdohCleanTitle', t, u); check('title ' + t[:30], got == want, got)
    o = js('sourdohOptions', dict(feedback='toast', contextScope='video', port='abc', menuPresets='x', accentCustom='red'))
    check('options of older versions are repaired', o['feedback'] == 'notification' and o['contextScope'] == 'major' and o['port'] == 41717 and o['menuPresets'] == [], o)


def settle(p): p.until('document.body.style.visibility === "" && $("status").textContent !== "Connecting…"', 8); time.sleep(0.35)


MEASURE = '''(() => { const m = document.querySelector("main"), b = document.body.getBoundingClientRect(), out = [];
  for (const e of document.querySelectorAll("body *")) { const r = e.getBoundingClientRect(); if (r.width && !e.closest("#jobs, #presets, svg") && (r.right > b.right + 0.5 || r.left < -0.5)) out.push(e.id || e.className || e.tagName); }
  return { h: Math.ceil(b.height), scroll: m.scrollHeight - m.clientHeight, page: document.documentElement.scrollHeight - innerHeight, out }; })()'''
CONTRAST = r'''(() => { const lum = c => { const f = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2]); };
  const cv = document.createElement("canvas"); cv.width = cv.height = 1; const g = cv.getContext("2d", { willReadFrequently: true }); const rgb = s => { g.clearRect(0, 0, 1, 1); g.fillStyle = s; g.fillRect(0, 0, 1, 1); return Array.from(g.getImageData(0, 0, 1, 1).data); };
  const bad = []; const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  while (walk.nextNode()) { const e = walk.currentNode.parentElement; if (!walk.currentNode.data.trim() || /^(SCRIPT|STYLE|OPTION)$/.test(e.tagName) || !e.checkVisibility() || e.closest("button:disabled, .saved")) continue;
    let b = e, bg = [0, 0, 0, 0]; while (b && bg[3] < 255) { bg = rgb(getComputedStyle(b).backgroundColor); b = b.parentElement; }
    const a = lum(rgb(getComputedStyle(e).color)), c = lum(bg), r = (Math.max(a, c) + 0.05) / (Math.min(a, c) + 0.05); if (r < 4.5) bad.push(walk.currentNode.data.trim().slice(0, 30) + " " + r.toFixed(2)); }
  return bad; })()'''
NAMES = r'''Array.from(document.querySelectorAll("button, input, select")).filter(e => e.checkVisibility() && !(e.getAttribute("aria-label") || e.getAttribute("aria-labelledby") || e.textContent.trim() || (e.labels && e.labels.length))).map(e => e.id || e.outerHTML.slice(0, 80))'''

JOBS = lambda: [job('a', 'Lighthouse at Dawn - 4K Drone Film', 'queued', statusText='Queued', place=2), job('b', 'Orchestral Sketches (Live at the Harbour Festival, Full Concert)', 'running', 42.4, speed='8.1 MB/s', eta='0:48', statusText='Downloading'),
                job('c', 'Making Sourdough Bread', 'done', 100, statusText='Done'), job('d', 'Private rehearsal', 'failed', error='This video is private.\nSign in to see it.'), job('e', 'Paused one', 'paused', 31, statusText='Paused')]


def state_ok(p, name, scheme, idle=True):
    m = p.js(MEASURE)
    check(f'{name} ({scheme}): fits the popup', m['h'] <= 600 and m['page'] <= 0 and (not idle or m['scroll'] <= 0) and not m['out'], m)
    low = p.js(CONTRAST); check(f'{name} ({scheme}): text contrast', not low, low)
    un = p.js(NAMES); check(f'{name} ({scheme}): every control has a name', not un, un)
    p.shot(f'popup-{name}-{scheme}')


def test_states():
    global F
    day = 86400000
    def st(name, setup=None, url=VIDEO, title=TITLE, status='', idle=True, want=None, **opts):
        for scheme in ('dark', 'light'):
            F.reset(); options(**opts)
            if setup: setup()
            p = popup(url, title, status, scheme); settle(p)
            if want: got = p.js('document.body.innerText'); check(f'{name} ({scheme}): says "{want}"', want in got, got)
            state_ok(p, name, scheme, idle); p.close()
    st('video', want='Building a Tiny Cabin')
    st('jobs', lambda: setattr(F, 'jobs', JOBS()), idle=False, want='number 2 in line')
    def held(): F.jobs = JOBS()[:1]; F.hold = 'Waiting for quiet hours (01:00)'
    st('hold', held, want='Waiting for quiet hours (01:00)')
    st('known', lambda: setattr(F, 'known', dict(date=int(time.time() * 1000) - 9 * day, preset='Best quality MP4', title='x')), want='Downloaded ')
    st('list', url='https://www.youtube.com/@SomeChannel/videos', title='Some Channel - YouTube', want='Choose videos in SOURDOH')
    st('none', url='https://www.youtube.com/', title='YouTube', want='No video on this page')
    st('scope', url='https://example.org/watch/5', title='Example', want="isn't on the list")
    st('blocked', url='chrome://extensions/', title='Extensions', want='Nothing to download here')
    st('loading', url='about:blank', status='loading', want='still loading')
    st('untrusted', lambda: setattr(F, 'trusted', False), want='Connect to SOURDOH')
    st('setup', lambda: setattr(F, 'ready', False), want="yt-dlp isn't installed yet")
    st('offline', want='Download starts it for you', port=OTHER + 1)
    st('offline-manual', want='Start it to download', port=OTHER + 1, launchIfClosed=False)
    st('foreign', want=f'Another program uses port {OTHER}', port=OTHER)
    def many(): F.presets = F.PRESETS + [dict(id=f'u{i}', name=f'My own preset with a long name {i}', hint='', builtin=False) for i in range(9)]; F.jobs = JOBS() * 1
    st('many', many, idle=False)
    st('amber', lambda: setattr(F, 'accent', '#F59E0B'))
    for scheme in ('dark', 'light'):
        F.reset(); options()
        p = open_page(ext('options.html'), 900, 1500, scheme, 1); p.until('$("connText").textContent === "Connected"'); time.sleep(0.4)
        low = p.js(CONTRAST); check(f'options ({scheme}): text contrast', not low, low); un = p.js(NAMES); check(f'options ({scheme}): every control has a name', not un, un)
        check(f'options ({scheme}): shortcuts are the real ones', 'Alt+Shift+S' in p.js('$("keys").innerText'), p.js('$("keys").innerText'))
        p.shot('options-' + scheme); p.close()
        p = open_page(ext('options.html'), 420, 900, scheme, 1); time.sleep(0.5); check(f'options narrow ({scheme}): no sideways scrolling', p.js('document.documentElement.scrollWidth <= innerWidth'), p.js('document.documentElement.scrollWidth')); p.shot('options-narrow-' + scheme); p.close()
        options(port=OTHER + 1); p = open_page(ext('launch.html'), 700, 500, scheme, 1); time.sleep(0.6); p.shot('launch-' + scheme); p.js('WAIT, say("SOURDOH isn\'t answering", "Is it installed on this PC, with the browser extension turned on in its settings and the same port as in the options here?", "unreachable")'); p.shot('launch-help-' + scheme)
        low = p.js(CONTRAST); check(f'launch ({scheme}): text contrast', not low, low); p.close()


# palettes as the app computes them (Themes.cs): base colours and an accent
def theme(name, accent, dark, *c):
    rgb = lambda h: [int(h[i:i + 2], 16) for i in (1, 3, 5)]
    mix = lambda a, b, t: '#' + ''.join('%02X' % round(x + (y - x) * t) for x, y in zip(rgb(a), rgb(b)))
    col = dict(zip(('bg', 'panel', 'card', 'card2', 'field', 'line', 'lineSoft', 'hover', 'text', 'muted', 'faint'), c))
    col.update(accent=accent, accentHi=mix(accent, '#FFFFFF', 0.3) if dark else mix(accent, '#000000', 0.15), accentFill=mix(accent, '#000000', 0.13), accentSoft=mix(col['card'], accent, 0.3), onAccent='#FFFFFF')
    col.update(dict(ok='#34D399', warn='#FBBF24', err='#F87171') if dark else dict(ok='#059669', warn='#B45309', err='#DC2626'))
    return dict(id=f'{name}|{accent[1:]}', dark=dark, colors=col)


THEMES = [
    theme('midnight', '#3B82F6', True, '#07080B', '#0C0D11', '#111318', '#181B22', '#0B0C10', '#262A33', '#1B1E25', '#1E222A', '#ECEEF2', '#9399A6', '#5F6573'),
    theme('oled', '#0EA5E9', True, '#000000', '#050505', '#0B0B0C', '#141416', '#070708', '#232326', '#18181A', '#1A1A1D', '#F2F2F3', '#96969C', '#5C5C62'),
    theme('plum', '#F43F5E', True, '#120B18', '#170F1F', '#1D1427', '#261A33', '#140D1B', '#36264A', '#2B1F3B', '#30223F', '#F0E9F6', '#A99BB8', '#6F6180'),
    theme('forest', '#65A30D', True, '#0A120D', '#0E1812', '#121F17', '#18291F', '#0C150F', '#24392C', '#1C2E23', '#1F3427', '#E7F1EA', '#95AE9D', '#5F7A67'),
    theme('graphite', '#7C5CFF', True, '#1A1A1D', '#202023', '#252528', '#2E2E32', '#1D1D20', '#3A3A40', '#303035', '#35353B', '#EDEDEF', '#A1A1AA', '#6E6E77'),
    theme('paper', '#10B981', False, '#F7F4EE', '#FFFDF9', '#FFFDF9', '#F1ECE3', '#FBF9F5', '#E0D8CB', '#EAE4DA', '#F0EAE0', '#221C15', '#6B5F52', '#9C9183'),
    theme('blossom', '#EC4899', False, '#F8F1F4', '#FFFAFC', '#FFFAFC', '#F3E7EC', '#FCF7F9', '#E6D3DB', '#EFE2E8', '#F2E5EB', '#24161C', '#6E5662', '#A08994')]
SHOWN = '''(() => { const v = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim().toUpperCase(); return { bg: v("--bg"), panel: v("--panel"), card: v("--card"), text: v("--text"), line: v("--line"), accent: v("--accent"), accentFill: v("--accent-fill"), scheme: getComputedStyle(document.documentElement).colorScheme }; })()'''
def wears(p, t, accent=None):
    c = t['colors']; got = p.js(SHOWN); want = dict({k: c[k] for k in ('bg', 'panel', 'card', 'text', 'line', 'accent', 'accentFill')}, scheme='dark' if t['dark'] else 'light')
    if accent: want['accent'] = accent; got.pop('accentFill'); want.pop('accentFill')
    return got == want, [got, want]


def test_themes():
    for t in THEMES:
        name = t['id'].split('|')[0]; F.reset(); F.theme = t; F.jobs = JOBS()[1:4]; options(); system = 'light' if t['dark'] else 'dark'   # the app wins over the system
        p = popup(VIDEO, TITLE, scheme=system); settle(p); check(f'{name}: the panel wears the theme of the app', *wears(p, t))
        low = [x for x in p.js(CONTRAST) if not x.startswith('Download ')]; check(f'{name}: panel text contrast', not low, low)   # the button is exactly the app's
        p.shot('theme-popup-' + name); p.close()
        p = open_page(ext('options.html'), 900, 1500, system, 1); p.until('$("connText").textContent === "Connected"'); time.sleep(0.2); check(f'{name}: so do the options', *wears(p, t)); low = p.js(CONTRAST); check(f'{name}: options text contrast', not low, low)
        p.shot('theme-options-' + name); p.close()
    paper, plum = THEMES[5], THEMES[2]
    # before the first paint: the look is in place while the page is still being read, with the app closed
    F.reset(); F.theme = plum; options(); p = popup(VIDEO, TITLE); settle(p); p.close(); worker().js(f'chrome.storage.sync.set({{ port: {OTHER + 1} }})')
    p = open_page(ext('icons/icon16.png'), scheme='light'); p.call('Page.addScriptToEvaluateOnNewDocument', {'source': 'window.first = window.early = ""; addEventListener("DOMContentLoaded", () => { window.early = getComputedStyle(document.documentElement).backgroundColor; }); new MutationObserver((m, o) => { if (document.body && !window.first) { window.first = getComputedStyle(document.documentElement).backgroundColor; o.disconnect(); } }).observe(document, { childList: true, subtree: true });'})
    for page in ('popup.html?url=' + urllib.parse.quote(VIDEO), 'options.html', 'launch.html'):
        p.call('Page.navigate', {'url': ext(page)}); p.until(f'location.href.includes("{page[:8]}") && !!window.early'); got = p.js('[window.first, window.early]'); check(f'{page[:12]}: no flash, the theme is there before anything is drawn', got == ['rgb(18, 11, 24)'] * 2, got)
    time.sleep(0.4); p.shot('theme-launch-plum'); check('launch page wears the theme too', *wears(p, plum)); p.close()
    # changed in the app while the panel is open
    F.reset(); F.theme = plum; options(); p = popup(VIDEO, TITLE); settle(p); n = len(F.calls('/api/ping')); F.theme = paper; ok = p.until('document.documentElement.dataset.theme === "light"', 5); check('an open panel follows a new theme', ok and wears(p, paper)[0], wears(p, paper)[1])
    time.sleep(3); check('and asks for it once', len(F.calls('/api/ping')) == n + 1, len(F.calls('/api/ping')) - n); p.close()
    # the extension's own choices
    options(accent='custom', accentCustom='#AB34CD'); p = popup(VIDEO, TITLE); settle(p); check('an accent of its own wins, the theme stays', *wears(p, paper, '#AB34CD')); p.close()
    options(theme='dark'); p = popup(VIDEO, TITLE, scheme='light'); settle(p); got = p.js(SHOWN); check('Dark stays dark, with the accent of the app', got['bg'] == '#07080B' and got['scheme'] == 'dark' and got['accent'] == F.accent, got); p.close()
    options(theme='system'); p = popup(VIDEO, TITLE, scheme='light'); settle(p); got = p.js(SHOWN); check('Same as Windows follows the system', got['bg'] == '#F2F4F8' and got['scheme'] == 'light', got); p.close()
    options(theme='auto'); check('"auto" becomes Same as SOURDOH', worker().js('sourdohSettings().then(s => s.theme)') == 'app')
    # nonsense from the port
    F.theme = dict(id='x', dark=True, colors=dict(THEMES[1]['colors'], panel='url(https://evil.example/x)', line='red', accent='#12')); options(); p = popup(VIDEO, TITLE); settle(p); got = p.js(SHOWN)
    check('values that are no #RRGGBB are ignored', got['bg'] == '#000000' and got['panel'] == '#0C0D11' and got['line'] == '#262A33' and got['accent'] == '#3B82F6', got); p.close()
    F.theme = 'midnight'; options(); p = popup(VIDEO, TITLE); settle(p); check('a broken theme falls back to the built-in one', p.js('conn') == 'ok' and p.js(SHOWN)['bg'] == '#07080B', p.js(SHOWN)); p.close(); F.reset()


def stop_worker():
    for t in targets():
        if t['type'] == 'service_worker' and EID in t['url']: B.call('Target.closeTarget', {'targetId': t['targetId']})
    time.sleep(0.4)


# notifications are recorded instead of shown
RECORD = 'self.said = []; chrome.notifications.create = (id, o, cb) => { self.said.push(o.message); if (cb) cb(id); }; 0'


def test_flow():
    F.reset(); W = options()
    # the panel: first picture from the cache, no rebuilt rows while polling
    F.jobs = JOBS(); p = popup(VIDEO, TITLE); settle(p)
    p.until('rows.size === 5')
    p.js('window.keep = Array.from(document.querySelectorAll(".job, .preset, .job button")); document.querySelector(".job button").focus(); window.muts = 0; new MutationObserver(m => muts += m.length).observe($("jobs"), { childList: true, subtree: true }); 0')
    F.jobs[1]['progress'] = 55.0; ok = p.until('document.body.innerText.includes("55%")', 4); time.sleep(1.2)
    check('polling updates in place', ok and p.js('muts <= 2 && keep.every(e => e.isConnected) && document.activeElement === document.querySelector(".job button")'), p.js('muts'))
    F.jobs.insert(0, job('z', 'Newest', 'queued')); p.until('rows.size === 6', 4); check('rows follow the order of the app (newest first)', p.js('document.querySelector(".job .t").textContent') == 'Newest')
    n = len(F.calls('/api/jobs')); p.js('Object.defineProperty(document, "hidden", { value: true, configurable: true }); document.dispatchEvent(new Event("visibilitychange"))'); time.sleep(2.2)
    check('a hidden panel stops asking', len(F.calls('/api/jobs')) <= n + 1, len(F.calls('/api/jobs')) - n); p.close(); n = len(F.log); time.sleep(1.5); check('a closed panel stops asking', len(F.log) == n)
    # keyboard
    F.reset(); options(); p = popup(VIDEO, TITLE); settle(p)
    check('one Tab stop in the preset list', p.js('document.querySelectorAll(".preset[tabindex=\'0\']").length') == 1)
    p.js('document.querySelector(".preset[tabindex=\'0\']").focus()')
    for k, want in (('ArrowRight', 'h264'), ('ArrowDown', '720'), ('ArrowUp', 'h264'), ('Home', 'best'), ('End', 'subs'), ('ArrowRight', 'subs'), ('ArrowUp', 'thumb')):
        p.key(k); got = p.js('document.activeElement.dataset.id + "/" + chosen'); check('preset list: ' + k, got == f'{want}/{want}' or (k == 'ArrowUp' and got == 'audio/audio'), got)
    last = p.js('chosen'); p.key('Enter'); ok = p.until('$("note").innerText.includes("Added")')
    c = F.calls('/api/download'); check('Enter in the list downloads with that preset', ok and len(c) == 1 and c[0][2]['preset'] == last and c[0][2]['url'].endswith('watch?v=jNQXAC9IVRw') and c[0][2]['title'].startswith('Building'), c)
    check('requests carry the origin of the extension', c and c[0][3] == f'chrome-extension://{EID}', c)
    order = []
    p.js('document.activeElement.blur()')
    for _ in range(20): p.key('Tab'); order.append(p.js('document.activeElement.id || document.activeElement.className.split(" ")[0]'))
    if 'show' in order: order = order[order.index('show'):]
    check('Tab goes through the panel in reading order', [x for x in order if x in ('show', 'opts', 'preset', 'dl', 'openApp', 'paste')][:6] == ['show', 'opts', 'preset', 'dl', 'openApp', 'paste'], order)
    p.shot('popup-focus-dark'); p.close()
    p = popup(VIDEO, TITLE); settle(p); check('the last preset is remembered', p.js('chosen') == last); p.close()
    options(defaultPreset='mp3'); p = popup(VIDEO, TITLE); settle(p); check('a new default preset takes over', p.js('chosen') == 'mp3'); p.close()
    options(defaultPreset='gone', menuPresets=['720']); p = popup(VIDEO, TITLE); settle(p); check('a deleted default falls back', p.js('chosen') == 'mp4' and p.js('$("presets").children.length') == 2, p.js('$("presets").innerText')); p.close()
    # paste box
    options(); F.reset(); p = popup('chrome://newtab/', ''); settle(p); p.js('$("paste").focus()')
    p.call('Input.insertText', {'text': 'hello'}); p.key('Enter'); check('text that is no link says so', p.until('$("note").innerText.includes("isn\'t a link")'))
    p.js('$("paste").value = ""'); p.call('Input.insertText', {'text': 'youtu.be/jNQXAC9IVRw?si=1'}); p.key('Enter'); p.until('$("note").innerText.includes("Added")')
    c = F.calls('/api/download'); check('a pasted link without https:// downloads', len(c) == 1 and c[0][2]['url'] == 'https://www.youtube.com/watch?v=jNQXAC9IVRw' and p.js('$("paste").value') == '', c); p.close()
    # downloaded before, and an app without that feature
    F.reset(); options(); F.known = dict(date='2026-12-03T10:00:00', preset='MP3', title='x'); p = popup(VIDEO, TITLE); settle(p)
    check('downloaded before: date and buttons', '3 Dec 2026' in p.js('$("known").innerText') and p.js('$("dl").innerText') == 'Download again', p.js('$("known").innerText')); p.js('$("knownOpen").click()'); time.sleep(0.3)
    c = F.calls('/api/action'); check('Open names the page, not a file', c and c[0][2] == dict(action='openKnown', url='https://www.youtube.com/watch?v=jNQXAC9IVRw'), c); p.close()
    F.reset(); F.old = True; F.jobs = JOBS(); options(); p = popup(VIDEO, TITLE); settle(p); check('an app without that (404): no date, the rest works', p.js('$("known").hidden && $("hold").hidden && conn === "ok"') and p.until('rows.size === 5', 4)); p.close()
    F.reset(); options(); F.known = dict(date='2026-12-03T10:00:00', title='x', exists=False); p = popup(VIDEO, TITLE); settle(p); check('a file that is gone has no Open button', p.js('$("knownOpen").hidden && !$("known").hidden')); p.close()
    check('reading names the extension too', all(c[3] and c[0] == 'POST' for c in F.log), [c[:2] for c in F.log if not c[3]][:2])
    # approval that takes a while
    F.reset(); F.trusted = False; F.answer = 1.5; options(); p = popup(VIDEO, TITLE); settle(p); p.js('$("bannerGo").click(); 0'); check('connecting says where to look', p.until('$("banner").innerText.includes("Choose Allow in SOURDOH")')); p.shot('popup-pairing-dark')
    check('and carries on once allowed', p.until('conn === "ok" && !$("page").hidden', 8)); p.close()
    # wrong port found
    F.reset(); options(port=OTHER + 1); p = popup(VIDEO, TITLE); settle(p); p.js('usualPort = ' + str(FAKE) + '; conn = "port"; render()'); p.shot('popup-port-dark'); p.js('$("bannerGo").click(); 0')
    check('one click moves to the port the app is on', p.until('conn === "ok"') and worker().js('sourdohSettings().then(s => s.port)') == FAKE); p.close()

    # the worker: cookies
    F.reset(); W = options(); W.js(RECORD)
    W.js('''(async () => { const c = (d, n, o) => chrome.cookies.set(Object.assign({ url: "https://" + d + "/", name: n, value: "v", expirationDate: 2000000000, secure: true }, o));
      await c("www.youtube.com", "LOGIN_INFO", { domain: ".youtube.com", httpOnly: true }); await c("www.youtube.com", "HOST"); await c("www.instagram.com", "sessionid", { domain: ".instagram.com" });
      try { await c("www.youtube.com", "PART", { sameSite: "no_restriction", partitionKey: { topLevelSite: "https://youtube.com" } }); await c("www.youtube.com", "PART_ELSEWHERE", { sameSite: "no_restriction", partitionKey: { topLevelSite: "https://instagram.com" } }); } catch (e) { self.partErr = String(e); } })()''')
    got = W.js('siteCookies("https://youtu.be/abc", null).then(l => (l || []).map(c => c.n).sort())')
    check("only this site's cookies go along", got == ['HOST', 'LOGIN_INFO', 'PART'], [got, W.js('self.partErr')])
    check('a private window never sends the normal login', W.js('siteCookies("https://youtu.be/abc", { tabId: 5, incognito: true }).then(l => l === undefined)'))
    check('nor does the switched-off option', W.js('chrome.storage.sync.set({ sendLogin: false }).then(() => siteCookies("https://youtu.be/abc", null)).then(l => l === undefined)'))
    options(); p = popup(VIDEO, TITLE); settle(p); check('signed in is shown when the real login cookie is there', p.until('!$("login").hidden', 3)); p.shot('popup-signedin-dark'); p.close()
    W = worker(); W.js('chrome.cookies.remove({ url: "https://www.youtube.com/", name: "LOGIN_INFO" })'); p = popup(VIDEO, TITLE); settle(p); time.sleep(0.3); check('and not for visitor cookies', p.js('$("login").hidden')); p.close()

    # the worker: menu and shortcut
    W = worker(); W.js(RECORD); F.reset()
    items = '''new Promise(async r => { const made = [], real = chrome.contextMenus.create; chrome.contextMenus.create = (o, cb) => { made.push(o); return real.call(chrome.contextMenus, o, () => { if (chrome.runtime.lastError) made.push({ err: chrome.runtime.lastError.message }); cb && cb(); }); };
      await Promise.all([buildMenus(), buildMenus(), buildMenus()]); await new Promise(x => setTimeout(x, 200)); chrome.contextMenus.create = real; r(made); })'''
    made = W.js(items); check('menu rebuilt three times at once: no duplicates', not [m for m in made if 'err' in m] and len(made) == 3 * 2 * 14, [len(made), [m for m in made if 'err' in m][:2]])
    F.presets = F.PRESETS + [dict(id='u1', name='Cut & trim', hint='', builtin=False)]; W.js('sourdohFetchPresets()'); time.sleep(0.4); made = W.js(items)
    check('a new preset of the app reaches the menu', any(m.get('id') == 'page|dl|u1' and m['title'] == 'Cut && trim' for m in made), len(made))
    u = lambda **i: W.js(f'clickedUrl({json.dumps(i)}, {json.dumps(i.pop("kind", "page"))})')
    check('menu on an embedded player takes the player', u(pageUrl='https://blog.example/a', frameUrl='https://www.youtube.com/embed/jNQXAC9IVRw') == 'https://www.youtube.com/embed/jNQXAC9IVRw')
    check('menu on a player with a blob takes the page', u(pageUrl='https://x.com/a/status/1', srcUrl='blob:https://x.com/1') == 'https://x.com/a/status/1')
    check('menu on a plain video file takes the file', u(pageUrl='https://site.example/a', srcUrl='https://site.example/a.mp4') == 'https://site.example/a.mp4')
    check('menu on selected text takes the link in it', u(pageUrl='https://x.com/a', selectionText='see (https://youtu.be/abc).') == 'https://youtu.be/abc')
    W.js('runGuided({ action: "download", url: "https://www.youtube.com/", from: null, say: true }, true)'); check('a feed is not downloaded', not F.calls('/api/download') and 'no video' in W.js('said.join()'), W.js('said'))
    W.js('runGuided({ action: "download", url: "https://www.youtube.com/@name", from: null, say: true }, true)'); check('a channel opens in the app to choose from', len(F.calls('/api/open')) == 1 and not F.calls('/api/download'))
    W.js(f'runGuided({{ action: "download", url: "{VIDEO}", title: "T", from: null, say: true }}, true)'); check('the shortcut downloads and says so', len(F.calls('/api/download')) == 1 and 'Added to SOURDOH' in W.js('said[said.length - 1]'), W.js('said'))

    # stopped in between
    F.reset(); stop_worker(); alive = [t for t in targets() if t['type'] == 'service_worker' and EID in t['url']]
    p = popup(VIDEO, TITLE); settle(p); p.js('$("dl").click(); 0'); ok = p.until('$("note").innerText.includes("Added")', 8); check('works after the service worker was stopped', not alive and ok and len(F.calls('/api/download')) == 1, [len(alive), p.js('$("note").innerText')]); p.close()

    # another program on the port gets no cookies
    G.reset(); G.app = 'OTHER'; W = options(port=OTHER + 2); W.js(RECORD); r = W.js(f'run({{ action: "download", url: "{VIDEO}", from: null, say: false }})'); check('nothing is sent to another program on the port', not r['ok'] and not G.calls('/api/download'), r)

    # starting a closed app: the tab waits for it, then hands over
    F.reset(); W = options(port=OTHER + 3); W.js(RECORD); r = W.js(f'run({{ action: "download", url: "{VIDEO}", title: "Cabin", preset: "mp3", from: null, say: true }})', 20)
    t = next((t for t in targets() if 'launch.html' in t['url']), None); check('a closed app: a small tab starts it', r.get('launched') and t, r); check('and its address holds no link', t and 'youtube' not in t['url'], t and t['url'])
    if t:
        p = Page(t['targetId']); p.until('$("what").textContent === "Cabin"'); late = App(); s = serve(late, OTHER + 3)
        ok = p.until('$("title").textContent === "Done"', 12) or not [x for x in targets() if x['targetId'] == t['targetId']]; c = late.calls('/api/download')
        check('the download follows once it answers, with its preset', ok and len(c) == 1 and c[0][2]['preset'] == 'mp3' and c[0][2]['title'] == 'Cabin', c)
        time.sleep(2); check('and the tab closes', not [x for x in targets() if x['targetId'] == t['targetId']]); check('nothing is left in memory', worker().js('chrome.storage.session.get(null).then(o => !Object.keys(o).some(k => k.startsWith("launch:")))')); s.shutdown(); s.server_close()

    # options page
    F.reset(); options(); p = open_page(ext('options.html'), 900, 1500); p.until('$("connText").textContent === "Connected"')
    p.js('$("cleanUrls").click(); $("presetList").children[2].click(); 0'); time.sleep(0.4); s = worker().js('sourdohSettings()'); check('options are saved', s['cleanUrls'] is False and s['menuPresets'] == ['h264'], s)
    p.js('$("port").value = 80; $("port").onchange()'); check('an impossible port is refused', p.js('$("port").value') == str(FAKE) and 'port' in p.js('$("saved").textContent'))
    p.js('$("reset").click()'); one = worker().js('sourdohSettings()'); p.js('$("reset").click()'); time.sleep(0.4); two = worker().js('sourdohSettings()'); check('reset asks once more, then resets', one['menuPresets'] == ['h264'] and two['menuPresets'] == [] and two['cleanUrls'] is True, [one, two]); p.close()


def test_app():
    if not A.exe: return print('      (no --exe: the real app is skipped)')
    ytdlp = os.path.join(os.path.dirname(ROOT), 'bin', 'yt-dlp.exe')
    data = os.path.join(OUT, 'data'); os.makedirs(data, exist_ok=True)
    json.dump({'Bridge': {'Enabled': True, 'Port': REAL, 'AskNew': False, 'Protocol': False}, 'General': {'Notify': 'never', 'NotifyFailures': False, 'AutoUpdateYtdlp': False, 'TrayHintShown': True}, 'Global': {'Enabled': False}, 'Updates': {'Mode': 'off'}, 'UI': {'Mode': 'dark', 'DarkTheme': 'plum', 'Accent': 'rose'}, 'Tools': {'YtDlp': ytdlp if os.path.exists(ytdlp) else ''}, 'Download': {'Folder': os.path.join(OUT, 'downloads')}}, open(os.path.join(data, 'settings.json'), 'w'))
    film = os.path.join(OUT, 'downloads', 'Me at the zoo.mp4'); os.makedirs(os.path.dirname(film), exist_ok=True); open(film, 'wb').write(b'x')
    json.dump([dict(Title='Me at the zoo', Url='https://www.youtube.com/watch?v=jNQXAC9IVRw', File=film, Channel='jawed', ThumbUrl='', Preset='Best quality MP4', Size=1, Duration=19, Date='2026-12-03T10:00:00.0000000')], open(os.path.join(data, 'history.json'), 'w'))
    exe = [os.path.abspath(A.exe), '--tray']; cmd = [sys.executable, A.hid, '-t', '55'] + exe if A.hid else exe
    P = subprocess.Popen(cmd, env=dict(os.environ, SOURDOH_DATA=data))
    try:
        W = options(port=REAL); W.js(RECORD); up = False
        for _ in range(60):
            if W.js('sourdohStatus().then(s => s.state)') == 'ok': up = True; break
            time.sleep(0.3)
        check('real app: answers the extension', up)
        if not up: return
        p = popup(VIDEO, TITLE); settle(p); check('real app: ready, its own presets', p.js('conn') == 'ok' and p.js('chrome.storage.local.get("presets").then(l => l.presets.length)') >= 10)
        p.js('$("dl").click(); 0'); check('real app: takes a download', p.until('$("note").innerText.includes("Added")', 8), p.js('$("note").innerText')); check('real app: and lists it', p.until('rows.size === 1', 6), p.js('$("jobs").innerText'))
        p.js('go("download", "https://www.youtube.com/watch?v=aaaaaaaaaaa", "Second one"); 0'); p.until('rows.size === 2', 6); print('      order: ' + str(p.js('Array.from(document.querySelectorAll(".job .t")).map(e => e.textContent)')))
        p.js('document.querySelector(".job button[data-action=retry]") && document.querySelector(".job button[data-action=retry]").click(); 0'); time.sleep(0.6); check('real app: buttons work', p.js('$("note").className !== "note err"'), p.js('$("note").innerText')); p.shot('real-app-dark')
        t = p.js('chrome.storage.local.get("appTheme").then(l => l.appTheme)')
        ok, d = wears(p, t); check('real app: the panel wears its theme', ok and t['id'].startswith('plum|'), [t['id'], d])
        r = p.js('sourdohApi("/api/known", { url: "https://www.youtube.com/watch?v=jNQXAC9IVRw" })'); print('      /api/known: ' + json.dumps(r)); check('real app: /api/known answers', r.get('ok'), r); p.close()
        p = popup(VIDEO, TITLE); settle(p); check('real app: downloaded before', p.until('!$("known").hidden', 3) and '3 Dec 2026' in p.js('$("known").innerText'), p.js('$("known").innerText')); p.shot('real-app-known-dark'); p.close()
    finally:
        P.kill() if A.hid else subprocess.run([exe[0], '--exit'], env=dict(os.environ, SOURDOH_DATA=data), timeout=15); P.wait(10)


def test_readme():
    """not a test: the panel as the README shows it (tools/readme-pictures), sharp enough for a big picture"""
    options()
    F.reset(); F.summary = 'Downloading 1 of 2'
    F.jobs = [job('a', 'Sprite Fright', 'running', 78, statusText='Downloading', speed='12.1 MB/s', eta='0:07'), job('b', 'Sintel', 'done', 100)]
    p = open_page(ext('popup.html') + '?' + urllib.parse.urlencode({'url': 'https://www.youtube.com/watch?v=aqz-KE-bpKQ', 'title': 'Big Buck Bunny - YouTube', 'status': ''}), scale=3)
    settle(p); time.sleep(0.5); p.shot('panel'); p.close(); check('the panel is drawn', os.path.getsize(os.path.join(SHOTS, 'panel.png')) > 20000)


# ------------------------------------------------------------------ run
def tie(proc):
    """a job object: whatever happens to this script, the browser and all its processes end with it"""
    import ctypes as C
    k = C.WinDLL('kernel32'); k.CreateJobObjectW.restype = C.c_void_p
    k.SetInformationJobObject.argtypes = [C.c_void_p, C.c_int, C.c_void_p, C.c_uint]; k.AssignProcessToJobObject.argtypes = [C.c_void_p, C.c_void_p]; k.TerminateJobObject.argtypes = [C.c_void_p, C.c_uint]
    job = k.CreateJobObjectW(None, None); info = (C.c_uint32 * 36)(); info[4] = 0x2000   # kill on close (JOBOBJECT_EXTENDED_LIMIT_INFORMATION)
    k.SetInformationJobObject(job, 9, info, C.sizeof(info)); k.AssignProcessToJobObject(job, int(proc._handle))
    C.WinDLL('ntdll').NtResumeProcess(C.c_void_p(int(proc._handle)))   # it was started suspended, so no child escapes
    return lambda: k.TerminateJobObject(job, 0)


def sweep():
    """Edge sometimes hands over to a new process outside the job: end every one that uses a profile of this test (and no other)"""
    q = "Get-CimInstance Win32_Process -Filter \"Name='msedge.exe'\" | Where-Object { $_.CommandLine -and $_.CommandLine.Contains('" + os.path.join(OUT, 'profile') + "') }"
    ps = lambda c: subprocess.run(['powershell', '-NoProfile', '-Command', c], capture_output=True, text=True, stdin=subprocess.DEVNULL).stdout.strip()
    return ps('foreach ($i in 1..60) { $p = @(' + q + '); if (!$p.Count) { break }; $p | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }; Start-Sleep -Milliseconds 500 }; $p.Count; $p | ForEach-Object { try { Stop-Process -Id $_.ProcessId -Force -ErrorAction Stop } catch { $_.Exception.Message }; "$($_.ProcessId) $($_.ParentProcessId) $($_.CreationDate) $($_.CommandLine.Substring(60,120))" }')


def start_edge():
    """a fresh profile each time; now and then Edge starts and never opens its port, so try again"""
    for n in range(4):
        prof = os.path.join(OUT, 'profile%d' % n); portfile = os.path.join(prof, 'DevToolsActivePort'); os.makedirs(prof, exist_ok=True)
        end = tie(subprocess.Popen([A.edge, '--headless=new', '--remote-debugging-port=0', '--user-data-dir=' + prof, '--load-extension=' + EXT, '--disable-extensions-except=' + EXT,
                                    '--disable-features=msImplicitSignin', '--disable-sync', '--no-first-run', '--no-default-browser-check', 'about:blank'],
                                   stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=4))
        for _ in range(120):
            if os.path.exists(portfile) and os.path.getsize(portfile): time.sleep(0.2); return end, open(portfile).read().split()[:2]
            time.sleep(0.1)
        print('      Edge did not open its port, starting it again'); end(); sweep()
    sys.exit('Edge does not start')


sweep(); shutil.rmtree(OUT, ignore_errors=True); os.makedirs(OUT, exist_ok=True)
F, G = App(), App()
serve(F, FAKE); serve(None, OTHER); serve(G, OTHER + 2)
end_edge, (port, path) = start_edge()
try:
    B = Cdp(f'ws://127.0.0.1:{port}{path}')
    EID = ''.join(chr(97 + int(c, 16)) for c in hashlib.sha256(EXT.encode('utf-16-le')).hexdigest()[:32])   # an unpacked extension's id comes from its path
    print('extension ' + EID)
    if os.environ.get('SOURDOH_EXT_DEBUG'):
        for t in targets(): print(t['type'], t['url'])
        print(worker().js('chrome.runtime.getManifest().name + " " + Object.keys(self).filter(k => /ourdoh|build/i.test(k)).slice(0, 40).join()'))
    for name in A.only.split(','):
        print('\n== ' + name); t0 = time.time()
        try: globals()['test_' + name]()
        except Exception as e: check(name + ' ran to the end', False, repr(e)); import traceback; traceback.print_exc()
        print('      %.1f s' % (time.time() - t0))
finally:
    print()
    try: B.call('Browser.close', timeout=5)
    except Exception: pass
    time.sleep(0.3); end_edge(); left = sweep()
check('no browser process is left behind', left == '0', left)
print(f'\n{passed} passed, {failed} failed'); sys.exit(1 if failed else 0)
