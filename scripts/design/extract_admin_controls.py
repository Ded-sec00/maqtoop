"""Extract semantic desktop tables and summary rows for real WPF controls."""
import argparse,json
from pathlib import Path
from playwright.sync_api import sync_playwright

root=Path(__file__).resolve().parents[2]
parser=argparse.ArgumentParser();parser.add_argument('--source',required=True);parser.add_argument('--role',choices=['admin','merchant'],default='admin');args=parser.parse_args()
path=root/'packages/maqtoop_ui/assets/screens.json';manifest=json.loads(path.read_text('utf8'))
extract=r'''root=>{
 const origin=root.getBoundingClientRect();
 const box=e=>{const r=e.getBoundingClientRect();return [r.x-origin.x,r.y-origin.y,r.width,r.height]};
 return {tables:[...root.querySelectorAll('table.dtable')].map(t=>({box:box(t),columns:[...t.querySelectorAll('thead th')].map(x=>x.textContent.trim()),columnWidths:[...t.querySelectorAll('thead th')].map(x=>x.getBoundingClientRect().width),rows:[...t.querySelectorAll('tbody tr')].map(r=>({box:box(r),cells:[...r.querySelectorAll('td')].map(c=>c.textContent.trim()),actions:[...r.querySelectorAll('button')].map(b=>({label:b.getAttribute('aria-label')||b.textContent.trim(),box:box(b)}))}))})),summaryRows:[...root.querySelectorAll('.check')].map(e=>({box:box(e),label:e.querySelector('span')?.textContent.trim()||'',value:e.querySelector('strong')?.textContent.trim()||''}))};
}'''
with sync_playwright() as p:
 b=p.chromium.launch(channel='chromium',headless=True);page=b.new_page(viewport={'width':1400,'height':1000});page.goto(Path(args.source).resolve().as_uri());page.evaluate('document.fonts.ready')
 for s in manifest['screens']:
  if s['role']!=args.role or s['platform']!='windows' or s.get('planExtension'):continue
  controls=page.locator('#frame-'+s['id']+' .desktop').evaluate(extract)
  for table in controls['tables']:
   for row in table['rows']:
    for action in row['actions']:
     x,y,w,h=action['box']
     node=next((n for n in s['layers'] if n['type']=='action' and abs(n['box'][0]-x)<2 and abs(n['box'][1]-y)<2),None)
     if node:action.update(id=node['id'],target=node.get('target',''),behavior=node.get('behavior','inspect'))
  fields=page.locator('#frame-'+s['id']+' .desktop').evaluate(r'''root=>[...root.querySelectorAll('.field .value')].map(e=>{const a=e.getBoundingClientRect(),r=root.getBoundingClientRect();return {box:[a.x-r.x,a.y-r.y,a.width,a.height],label:e.closest('.field').querySelector('.label')?.textContent.trim()||'',kind:e.querySelector('use[href="#i-calendar"]')?'date':e.querySelector('use[href="#i-down"]')?'select':e.classList.contains('area')?'multiline':'text'};})''')
  for field in fields:
   node=next((n for n in s['layers'] if n['type']=='action' and n.get('kind')=='field' and abs(n['box'][0]-field['box'][0])<2 and abs(n['box'][1]-field['box'][1])<2),None)
   if node:
    field['id']=node['id']
    node['fieldLabel']=field['label']
  controls['fields']=fields
  s[args.role+'Controls']=controls
  if args.role=='merchant':
   from merchant_routes import wire_merchant
   wire_merchant(s)
 b.close()
path.write_text(json.dumps(manifest,ensure_ascii=False,separators=(',',':')),'utf8')
print('Extracted',sum(len(s.get(args.role+'Controls',{}).get('tables',[])) for s in manifest['screens']),args.role+' tables')
