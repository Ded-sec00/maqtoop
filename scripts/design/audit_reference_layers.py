"""Audit original layer fidelity and annotate desktop table ownership."""
import argparse,hashlib,json,collections,base64
from pathlib import Path
from playwright.sync_api import sync_playwright
from export_native_reference import EXTRACT,REPLACEMENTS
root=Path(__file__).resolve().parents[2]
parser=argparse.ArgumentParser()
parser.add_argument('--source',required=True)
parser.add_argument('--output',required=True)
args=parser.parse_args()
source=Path(args.source).resolve()
path=root/'packages/maqtoop_ui/assets/screens.json'
manifest=json.loads(path.read_text('utf8'))
assert hashlib.sha256(source.read_bytes()).hexdigest()==manifest['sourceSha256']
extract=EXTRACT.replace("const common={box:box(r),clip:clip(el)};", """const table=el.closest('table.dtable');
 const nativeTableIndex=table?[...root.querySelectorAll('table.dtable')].indexOf(table):-1;
 const common={box:box(r),clip:clip(el),nativeTableIndex};""")
extract=extract.replace("layers.push({type:'text',box:box(b)", "layers.push({nativeTableIndex,type:'text',box:box(b)")
report=[]
with sync_playwright() as p:
 b=p.chromium.launch(channel='chromium',headless=True)
 page=b.new_page(viewport={'width':1400,'height':1000})
 page.goto(source.as_uri());page.evaluate('document.fonts.ready')
 for s in manifest['screens']:
  if s.get('planExtension'):continue
  native=[n for n in s['layers'] if n['type']!='action']
  origin=page.locator('#frame-'+s['id']+(' .phone' if s['platform']=='mobile' else ' .desktop')).evaluate(extract)
  originals=[n for n in origin['layers'] if n['type']!='action']
  assert len(native)==len(originals),(s['id'],len(native),len(originals))
  differences=[]
  for n,o in zip(native,originals):
   if n['box']!=o['box']:differences.append({'kind':'geometry','box':n['box'],'source':o['box']})
   for key in ['color','size','weight','direction','align','lineHeight','border','borderWidth','radius','opacity']:
    if key in o and n.get(key)!=o[key]:differences.append({'kind':key,'value':n.get(key),'source':o[key]})
   if o['type']=='image' and o.get('src','').startswith('data:'):
    original=base64.b64decode(o['src'].split(',',1)[1])
    current=(root/'packages/maqtoop_ui/assets'/n['asset']).read_bytes()
    if hashlib.sha256(original).digest()!=hashlib.sha256(current).digest():
     differences.append({'kind':'imageAsset','asset':n['asset']})
   if o['type']=='text':
    text=o['text']
    for old,new in REPLACEMENTS.items():text=text.replace(old,new)
    if s['id']=='A37' and text=='ساعة':text='—'
    if n['text']!=text:differences.append({'kind':'text','value':n['text'],'source':text})
   if s['platform']=='windows':n['nativeTableIndex']=o['nativeTableIndex']
  if s['platform']=='windows':
   actions={n['id']:n for n in origin['layers'] if n['type']=='action'}
   for n in s['layers']:
    if n['type']=='action' and not n.get('desktopCard'):n['nativeTableIndex']=actions[n['id']]['nativeTableIndex']
  report.append({'screen':s['id'],'visualLayers':len(native),'differences':differences})
 b.close()
path.write_text(json.dumps(manifest,ensure_ascii=False,separators=(',',':')),'utf8')
out=Path(args.output);out.parent.mkdir(parents=True,exist_ok=True)
out.write_text(json.dumps({'sourceSha256':manifest['sourceSha256'],'screens':report},ensure_ascii=False,indent=2),'utf8')
print('Audited',len(report),'source screens;',sum(len(s['differences']) for s in report),'visual metadata differences')
