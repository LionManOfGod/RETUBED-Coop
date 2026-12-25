# Puts received recordings on the voice booth page, where everybody can play them. Run: python publish.py <zip or folder>...
# To take one off again, delete its file in docs/voices/heard and run this without anything.
import glob, hashlib, io, json, os, re, sys, wave, zipfile
here = os.path.dirname(os.path.abspath(__file__)); heard = os.path.join(here, '..', '..', 'docs', 'voices', 'heard')
data = json.load(open(os.path.join(here, 'lines.json'), encoding='utf-8'))
cast = {s + (f'-{i + 1}' if v['count'] > 1 else '') for s, v in data['squads'].items() for i in range(v['count'])}
events = {e['key'] for e in data['events']}
os.makedirs(heard, exist_ok=True)
index = os.path.join(heard, 'list.json')
shown = json.load(open(index, encoding='utf-8')) if os.path.exists(index) else []
shown = [t for t in shown if os.path.exists(os.path.join(heard, t['file']))]
have = {t['file'] for t in shown}
zips = [z for a in sys.argv[1:] for z in (sorted(glob.glob(os.path.join(a, '*.zip'))) if os.path.isdir(a) else [a])]
clean = lambda s, n: re.sub(r'[\x00-\x1f\x7f]+', ' ', s).strip()[:n]
for path in zips:
    new = 0
    with zipfile.ZipFile(path) as z:
        for f in z.infolist():
            m = re.fullmatch(r'([a-z0-9-]+)/([a-z-]+?)(-\d+)?\.wav', f.filename)
            if not m or m[1] not in cast or m[2] not in events or f.file_size > 4_000_000: continue
            sound = z.read(f)
            try:
                with wave.open(io.BytesIO(sound)) as w: length = w.getnframes() / w.getframerate()
            except Exception: continue
            text = lambda name: z.read(f'{m[1]}/{name}').decode('utf-8', 'replace') if f'{m[1]}/{name}' in z.namelist() else ''
            words = dict(l.split(': ', 1) for l in text('lines.txt').splitlines() if ': ' in l)
            # The same recording sent twice has the same name.
            file = f'{m[1]}/{m[2]}-{hashlib.sha256(sound).hexdigest()[:10]}.wav'
            if file in have: continue
            os.makedirs(os.path.join(heard, m[1]), exist_ok=True)
            open(os.path.join(heard, file), 'wb').write(sound)
            have.add(file); new += 1
            shown.append({'who': m[1], 'event': m[2], 'file': file, 'text': clean(words.get(m[2] + (m[3] or ''), ''), 160), 'by': clean(text('credits.txt'), 40), 'seconds': round(length, 1)})
    print(os.path.basename(path), 'added', new)
json.dump(shown, open(index, 'w', encoding='utf-8', newline='\n'), ensure_ascii=False, indent=1)
print('on the page', len(shown), {w: sum(t['who'] == w for t in shown) for w in sorted({t['who'] for t in shown})})
