"""Restore phone card interactions from owner geometry without changing artwork."""
import argparse, hashlib, json
from pathlib import Path
from playwright.sync_api import sync_playwright

root=Path(__file__).resolve().parents[2]
parser=argparse.ArgumentParser()
parser.add_argument('--source',required=True)
args=parser.parse_args()
source=Path(args.source).resolve()
path=root/'packages/maqtoop_ui/assets/screens.json'
manifest=json.loads(path.read_text('utf8'))
assert hashlib.sha256(source.read_bytes()).hexdigest()==manifest['sourceSha256']
routes={
'C04':['C05','C05','C05','C55'],
'C28':['C29','C30','C32','C24'],
'C36':['C29','C23','C14','C26'],
'C41':['C39','C28','C26','C02','C42','C42','C45'],
'M02':['M03','M03','M03'],
'M03':['M05','M08','M08','M09'],
'M04':['M05','M08','M08'],
'M09':['M10','M10','M14'],
'M30':['M02','M34','M02','M30','M28','M30'],
'M34':['M05','M09','M22','M23'],
'R04':['R30','R06','R10','R26'],
'R29':['R06','R10','R28'],
'R30':['R30','R03','R27'],
}
extract="""root=>{
 const o=root.getBoundingClientRect();
 const box=e=>{const b=e.getBoundingClientRect();return [b.x-o.x,b.y-o.y,b.width,b.height]};
 return {
 cards:[...root.querySelectorAll('.li')].map(e=>({box:box(e),label:e.querySelector('.grow strong')?.textContent.trim()||e.textContent.trim()})),
 products:[...root.querySelectorAll('.prod')].map(e=>({
 box:box(e),name:e.querySelector('.prodbody strong')?.textContent.trim()||'',
 price:e.querySelector('.price')?.textContent.trim()||'',
 image:e.querySelector('.prodphoto img')?box(e.querySelector('.prodphoto img')):null
 }))
 };
}"""
with sync_playwright() as p:
 browser=p.chromium.launch(channel='chromium',headless=True)
 page=browser.new_page(viewport={'width':1400,'height':1000})
 page.goto(source.as_uri())
 page.evaluate('document.fonts.ready')
 count=0
 for s in manifest['screens']:
  if s['platform']!='mobile' or s.get('planExtension'):continue
  s['layers']=[n for n in s['layers'] if not n.get('sourceCard')]
  available={page['id'] for page in manifest['screens'] if page['role']==s['role'] and page['platform']=='mobile'}
  for node in s['layers']:
   if node.get('target') and node['target'] not in available:
    node.pop('target',None)
  extracted=page.locator('#frame-'+s['id']+' .phone').evaluate(extract)
  for i,card in enumerate(extracted['cards']):
   target=routes.get(s['id'],[])
   if i>=len(target) or target[i]==s['id']:continue
   s['layers'].append(dict(type='action',box=card['box'],clip=[0,0,s['width'],s['height']],id=5000+i,
    label=card['label'],target=target[i],kind='button',behavior='route',disabled=False,sourceCard=True))
   count+=1
  for product in extracted['products']:
   x,y,w,h=product['box']
   nodes=[n for n in s['layers'] if n['type']=='text' and x<=n['box'][0]<x+w and y<=n['box'][1]<y+h]
   if not product['name']:
    names=[n['text'] for n in nodes if n['weight']>=600 and 'ر.ي' not in n['text'] and n['text']!='عرض']
    product['name']=names[-1] if names else ''
   if not product['price']:
    product['price']=next((n['text'] for n in nodes if 'ر.ي' in n['text']),'')
   images=[n for n in s['layers'] if n['type']=='image' and x<=n['box'][0]<x+w and y<=n['box'][1]<y+h and n['box'][2]>60]
   if images:product['asset']=images[0]['asset']
   for node in s['layers']:
    if node['type']!='action':continue
    nx,ny,nw,nh=node['box']
    if x<=nx<x+w and y<=ny<y+h:
     node['product']={k:product[k] for k in ('name','price','asset') if k in product}
     if nw>100:
      node.update(target='C10',behavior='route')
  # Keep card hit targets behind their smaller nested favourite/cart controls.
  visuals=[n for n in s['layers'] if n['type']!='action']
  actions=[n for n in s['layers'] if n['type']=='action']
  actions.sort(key=lambda n:-(n['box'][2]*n['box'][3]))
  s['layers']=visuals+actions
 browser.close()
path.write_text(json.dumps(manifest,ensure_ascii=False,separators=(',',':')),'utf8')
print('Restored original phone card targets',count)
