# Makes the list of moments (docs/Voice-lines.md, docs/voices/script.html) and the recorder page (docs/voices/index.html) from lines.json.
# They show what happens and how to play it ("how"), and no words: everybody makes up their own. The words in lines.json ("say") and
# members.json are what earlier recordings were made from. They stay here and are shown nowhere.
import json, os, re, sys, html
here = os.path.dirname(os.path.abspath(sys.argv[0])); root = os.path.join(here, '..', '..')
read = lambda *p: open(os.path.join(root, *p), encoding='utf-8').read()
data = json.load(open(os.path.join(here, 'lines.json'), encoding='utf-8'))
squads, events = data['squads'], data['events']
# The Stalker and his two friends only say what is written for them.
loners = ('stalker', 'berserker', 'sniper')
def who(e):
    return [s for s in squads if s != 'guide' and (s not in loners or s in e['say'])] if isinstance(e['who'], str) else e['who']
for e in events:
    e['who'] = who(e)
    assert set(e['who']) == set(e['say']), e['key']
    for s, lines in e['say'].items(): assert len(lines) == e['takes'], (e['key'], s)
path = os.path.join(here, 'members.json')
data['members'] = members = json.load(open(path, encoding='utf-8')) if os.path.exists(path) else {}
def says(s, i, e): return members.get(key(s, i), {}).get(e['key'], e['say'][s])
def key(s, i): return s + (f'-{i + 1}' if squads[s]['count'] > 1 else '')
for s, v in squads.items():
    for i in range(v['count']):
        own = members.get(key(s, i))
        if own is None: continue
        assert set(own) == {e['key'] for e in events if s in e['who']}, key(s, i)
        for e in events:
            if s in e['who']: assert len(own[e['key']]) == e['takes'] and all(t.strip() and len(t) <= 160 for t in own[e['key']]), (key(s, i), e['key'])
assert set(members) <= {key(s, i) for s, v in squads.items() for i in range(v['count'])}
# The plugin has to know every moment, and nothing may be missing here.
bots = {e['key'] for e in events if e['who'] != ['guide']}
assert bots == set(re.findall(r'\["([a-z-]+)"\] = new Moment', read('src', 'Plugin', 'BotVoice.cs')))
assert {e['key'] for e in events if e['who'] == ['guide']} == set(re.findall(r'GuideLine\.\w+\] = \("([a-z-]+)"', read('src', 'Plugin', 'GuideVoice.cs'))) - {'shirt-from'}

mine = lambda s: [e for e in events if s in e['who']]
direct = lambda s, e: e.get('how', {}).get(s, '')
count = lambda s: sum(e['takes'] for e in mine(s))
short = lambda s: sum(e['takes'] for e in mine(s) if e.get('first'))
def names(s, i): return squads[s]['name'] + (f' {i + 1}' if squads[s]['count'] > 1 else '')

md = ['# Voice lines', '', 'Made by `tools/voices/make.py` from `tools/voices/lines.json`. Change that file, not this one.', '',
      f'Every moment can have up to **{data["max"]} recordings** for each character. One is enough. The game picks one at random and never the same one twice in a row. A moment without a recording keeps the game\'s own voice, so nobody has to do all of them. There is no script: make up your own words, or only make a sound.', '',
      '| Character | Good number of recordings | The most important ones |', '| --- | --- | --- |']
md += [f'| {names(s, i)} | {count(s)} | {short(s)} |' for s in squads for i in range(squads[s]['count'])]
md += ['', '## What can be recorded', '', '| Moment | When it plays | Good number | Who |', '| --- | --- | --- | --- |']
md += [f'| {"**" + e["title"] + "**" if e.get("first") else e["title"]} (`{e["key"]}`) | {e["when"]} | {e["takes"]} | {", ".join(squads[s]["name"] for s in e["who"])} |' for e in events]
for s in squads:
    md += ['', f'## {squads[s]["name"]}', '', squads[s]['about'], '']
    for i, v in enumerate(squads[s]['voices']):
        if squads[s]['count'] > 1: md += [f'### {names(s, i)}', '', v, '']
        for e in mine(s): md += [f'- **{e["title"]}.** {e["when"]}' + (f' **Length: {e["length"]}**' if e.get('length') else '') + (f' *{direct(s, e)}*' if direct(s, e) else '')]
        md += ['']
open(os.path.join(root, 'docs', 'Voice-lines.md'), 'w', encoding='utf-8', newline='\n').write('\n'.join(md).rstrip() + '\n')

q = html.escape
page = ['<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Voice lines</title><style>',
 ':root{color-scheme:light dark}body{font:17px/1.5 system-ui,sans-serif;max-width:44rem;margin:0 auto;padding:1rem 1.1rem 4rem}h1{line-height:1.15}h2{margin-top:2.6rem;border-top:3px solid #d99a00;padding-top:.7rem}h3{margin:2rem 0 .1rem;font-size:1.35rem}h4{margin:1.6rem 0 .1rem}ol{margin:.4rem 0;padding-left:1.6rem}li{margin:.2rem 0}.w{opacity:.72;margin:0}table{border-collapse:collapse;width:100%}td,th{text-align:left;padding:.4rem .5rem .4rem 0;border-bottom:1px solid #8885}a{color:inherit}',
 '</style><h1>Voice lines</h1>',
 f'<p>Every moment can have up to <b>{data["max"]} recordings</b> per character, and one is enough. The game picks one at random. Without a recording the game\'s own voice stays. There is no script: make up your own words, or only make a sound. A star marks the moments to do first.</p>',
 '<table><tr><th>Character<th>Good number<th>First ones']
page += [f'<tr><td><a href="#{key(s, i)}">{names(s, i)}</a><td>{count(s)}<td>{short(s)}' for s in squads for i in range(squads[s]['count'])]
page += ['</table>']
for s in squads:
    page += [f'<h2 id="{s}">{squads[s]["name"]}</h2><p>{q(squads[s]["about"])}</p>']
    for i, v in enumerate(squads[s]['voices']):
        if squads[s]['count'] > 1: page += [f'<h3 id="{key(s, i)}">{names(s, i)}</h3><p>{q(v)}</p>']
        for e in mine(s): page += [f'<h4>{"★ " if e.get("first") else ""}{q(e["title"])}</h4><p class="w">{q(e["when"])}</p>' + (f'<p><b>Length: {q(e["length"])}</b></p>' if e.get("length") else "") + (f'<p>{q(direct(s, e))}</p>' if direct(s, e) else '')]
os.makedirs(os.path.join(root, 'docs', 'voices'), exist_ok=True)
open(os.path.join(root, 'docs', 'voices', 'script.html'), 'w', encoding='utf-8', newline='\n').write('\n'.join(page) + '\n')
source = open(os.path.join(here, 'recorder.html'), encoding='utf-8').read()
assert source.count('/*DATA*/null') == 1
open(os.path.join(root, 'docs', 'voices', 'index.html'), 'w', encoding='utf-8', newline='\n').write(source.replace('/*DATA*/null', json.dumps({'max': data['max'], 'squads': squads, 'events': [{k: v for k, v in e.items() if k != 'say'} for e in events]}, ensure_ascii=False).replace('<', '\\u003c')))
print({names(s, 0): (len(mine(s)), count(s), short(s)) for s in squads}, sum(count(s) * squads[s]['count'] for s in squads))
