"""Wire desktop reference cards using their original bounds."""
import argparse,hashlib,json
from pathlib import Path
from playwright.sync_api import sync_playwright
root=Path(__file__).resolve().parents[2]
p=argparse.ArgumentParser();p.add_argument('--source',required=True);args=p.parse_args()
source=Path(args.source).resolve()
path=root/'packages/maqtoop_ui/assets/screens.json'
m=json.loads(path.read_text('utf8'))
assert hashlib.sha256(source.read_bytes()).hexdigest()==m['sourceSha256']
routes={
 'A02':['A33','A20','A18'],
 'A32':['A50','A50','A50','A36'],
 'A31':['A16','A24','A46'],
 'M16':['M31','M31','M31'],
 'M33':['M33','M21'],
}
count=0
with sync_playwright() as p:
 b=p.chromium.launch(channel='chromium',headless=True)
 page=b.new_page(viewport={'width':1400,'height':1000})
 page.goto(source.as_uri());page.evaluate('document.fonts.ready')
 for s in m['screens']:
  if s['id'] not in routes or s['platform']!='windows':continue
  s['layers']=[n for n in s['layers'] if not n.get('desktopCard')]
  cards=page.locator('#frame-'+s['id']+' .desktop').evaluate("""root=>{
   const origin=root.getBoundingClientRect();
   return [...root.querySelectorAll('.li')].filter(e=>e.querySelector('strong')).map(e=>{
    const box=e.getBoundingClientRect();
    return {label:e.querySelector('strong').textContent.trim(),
     box:[box.x-origin.x,box.y-origin.y,box.width,box.height]};
   });
  }""")
  for index,(card,target) in enumerate(zip(cards,routes[s['id']])):
   if target==s['id']:continue
   s['layers'].append(dict(type='action',id=7000+index,label=card['label'],box=card['box'],
    clip=[0,0,s['width'],s['height']],target=target,behavior='route',kind='button',
    desktopCard=True,nativeTableIndex=-1))
   count+=1
 b.close()
path.write_text(json.dumps(m,ensure_ascii=False,separators=(',',':')),'utf8')
print('Wired desktop reference cards',count)
