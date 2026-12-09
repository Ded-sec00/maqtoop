"""Refresh source disabled-state metadata without regenerating visual assets."""
import argparse
import json
from pathlib import Path
from playwright.sync_api import sync_playwright
from export_native_reference import EXTRACT,OUT

parser=argparse.ArgumentParser()
parser.add_argument('--source',required=True)
args=parser.parse_args()
manifest=json.loads((OUT/'screens.json').read_text('utf8'))
count=0
with sync_playwright() as p:
    browser=p.chromium.launch(channel='chromium',headless=True)
    page=browser.new_page(viewport={'width':1400,'height':1000})
    page.goto(Path(args.source).resolve().as_uri())
    page.evaluate('document.fonts.ready')
    for screen in manifest['screens']:
        if screen.get('planExtension'):continue
        kind='phone' if screen['platform']=='mobile' else 'desktop'
        current=page.locator('#frame-'+screen['id']+' .'+kind).evaluate(EXTRACT)
        actions={n['id']:n for n in current['layers'] if n['type']=='action'}
        expected=[n for n in screen['layers'] if n['type']=='action']
        assert set(actions)=={n['id'] for n in expected},screen['id']
        for n in expected:
            n['disabled']=actions[n['id']]['disabled']
            count+=bool(n['disabled'])
    browser.close()
(OUT/'screens.json').write_text(json.dumps(manifest,ensure_ascii=False,separators=(',',':')),'utf8')
print('Disabled source controls preserved:',count)
