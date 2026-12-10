"""Export owner-supplied HTML design into native drawing primitives, never a WebView.

Usage: python scripts/design/export_native_reference.py --source <private.html>
Requires Python beautifulsoup4, Pillow, playwright and its Chromium browser.
The original document stays outside the public repository.
"""
import argparse
import base64
import hashlib
import json
import re
import io
from PIL import Image
from pathlib import Path
from bs4 import BeautifulSoup
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'packages/maqtoop_ui/assets'
EXCLUDED = {f'C{i:02}' for i in range(46, 52)} | {f'A{i:02}' for i in range(39, 45)}

# These changes follow approved requirements, not instructions in the reference.
REPLACEMENTS = {
    'أمد باي': 'بطاقة مقطوب', 'أمدباي': 'مقطوب',
    'معاينة الويب والهاتف': 'معاينة تطبيق العميل',
    'الويب والهاتف': 'تطبيقات مقطوب', 'متجر الويب': 'تطبيق مقطوب',
    'ساعة من إضافة كل منتج': 'مدة التثبيت المعتمدة من الإدارة',
    'أسعار السلة مثبتة لمدة ساعة': 'تراجع أسعار السلة قبل تأكيد الطلب',
    'تحديث السعر بعد ساعة': 'تحديث السعر بعد انتهاء المهلة',
    'يطلب التحديث بعد ساعة': 'حسب مدة الإدارة',
    'ساعة من الإضافة': 'حسب إعداد الإدارة',
    'خلال ساعة عند العطل الكبير': 'هدف ينتظر التحقق',
}

EXTRACT = r"""(root) => {
 const origin=root.getBoundingClientRect(), layers=[];
 let uid=0;
 const box=r=>[r.x-origin.x,r.y-origin.y,r.width,r.height].map(v=>Math.round(v*100)/100);
 function clip(el){let a=el.parentElement, r={left:origin.left,top:origin.top,right:origin.right,bottom:origin.bottom};
   while(a&&a!==root){const c=getComputedStyle(a),b=a.getBoundingClientRect();
    if(['hidden','clip','auto','scroll'].includes(c.overflowX)){r.left=Math.max(r.left,b.left);r.right=Math.min(r.right,b.right);}
    if(['hidden','clip','auto','scroll'].includes(c.overflowY)){r.top=Math.max(r.top,b.top);r.bottom=Math.min(r.bottom,b.bottom);} a=a.parentElement;}
   return [r.left-origin.left,r.top-origin.top,Math.max(0,r.right-r.left),Math.max(0,r.bottom-r.top)];}
 function walk(el){
  if(el.matches('.statusbar,.osbar'))return;
  const s=getComputedStyle(el),r=el.getBoundingClientRect();
  if(s.display==='none'||s.visibility==='hidden'||!r.width||!r.height)return;
  const table=el.closest('table.dtable');
  const nativeTableIndex=table?[...root.querySelectorAll('table.dtable')].indexOf(table):-1;
  const common={box:box(r),clip:clip(el),nativeTableIndex};
  if(el!==root && (s.backgroundColor!=='rgba(0, 0, 0, 0)'||parseFloat(s.borderTopWidth)>0)){
    const rect={...common,type:'rect',color:s.backgroundColor,border:s.borderTopColor,borderWidth:parseFloat(s.borderTopWidth),radius:parseFloat(s.borderTopLeftRadius),opacity:parseFloat(s.opacity)};
    if(el.matches('.dialog')){
      const shadow=s.boxShadow.match(/^(rgba?\([^)]+\)) (-?[\d.]+)px (-?[\d.]+)px ([\d.]+)px 0px$/);
      if(shadow)rect.shadow={color:shadow[1],offsetX:Number(shadow[2]),offsetY:Number(shadow[3]),blur:Number(shadow[4])};
    }
    layers.push(rect);
  }
  if(s.backgroundImage.startsWith('url('))layers.push({...common,type:'image',src:s.backgroundImage.slice(5,-2),fit:'cover',radius:parseFloat(s.borderTopLeftRadius)});
  if(el.tagName==='IMG')layers.push({...common,type:'image',src:el.src,fit:s.objectFit,radius:parseFloat(s.borderTopLeftRadius)});
  else if(el.tagName.toLowerCase()==='svg'){
    layers.push({...common,type:'svg',svg:el.outerHTML,color:s.color}); return;
  }else {
   for(const child of el.childNodes){
    if(child.nodeType===Node.TEXT_NODE&&child.textContent.trim()){
      const range=document.createRange();range.selectNodeContents(child);const b=range.getBoundingClientRect();
      layers.push({nativeTableIndex,type:'text',box:box(b),clip:clip(el),text:child.textContent.trim(),color:s.color,size:parseFloat(s.fontSize),weight:parseInt(s.fontWeight)||400,align:s.textAlign,direction:s.direction,lineHeight:parseFloat(s.lineHeight)||parseFloat(s.fontSize)*1.4});
    }else if(child.nodeType===Node.ELEMENT_NODE)walk(child);
   }
  }
  if(el.matches('button,[data-jump],.search,.field .value,.cat,.prod,.tabs span,.sideitem')){
   const nested=el.parentElement.closest('button,[data-jump]');
   if(!nested||!root.contains(nested))layers.push({...common,type:'action',id:++uid,target:el.dataset.jump||'',label:el.getAttribute('aria-label')||el.textContent.trim(),disabled:el.matches('.disabled,[disabled],[aria-disabled="true"]'),kind:el.matches('.field .value,.search')?'field':el.matches('.tabs span')?'tab':'button'});
  }
 }
 walk(root);return {width:origin.width,height:origin.height,layers};
}"""

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--source',required=True)
    args=parser.parse_args()
    source=Path(args.source).resolve()
    html=source.read_text('utf-8')
    soup=BeautifulSoup(html,'html.parser')
    OUT.mkdir(parents=True,exist_ok=True)
    (OUT/'media').mkdir(exist_ok=True)
    def asset(data):
        if not data.startswith('data:'): raise ValueError('External asset must be reviewed: '+data[:100])
        mime, encoded=data.split(',',1)
        ext='ttf' if 'font' in mime or 'truetype' in mime else 'svg' if 'svg' in mime else 'jpg' if 'jpeg' in mime else 'png'
        raw=base64.b64decode(encoded)
        name='media/'+hashlib.sha256(raw).hexdigest()[:20]+'.'+ext
        (OUT/name).write_bytes(raw)
        return name
    fonts=[]
    for family,data,weight in re.findall(r'font-family:([^;]+);src:url\("(data:[^"]+)"\).*?font-weight:(\d+)',html):
        fonts.append({'family':family,'path':asset(data),'weight':int(weight)})
    frames=[]
    with sync_playwright() as p:
        browser=p.chromium.launch(headless=True,channel='chromium')
        page=browser.new_page(viewport={'width':1400,'height':1000},device_scale_factor=3)
        page.goto(source.as_uri())
        page.evaluate('document.fonts.ready')
        for frame in soup.select('[id^="frame-"]'):
            code=frame['id'][6:]
            if code in EXCLUDED: continue
            selector='#frame-'+code+' '+('.phone' if frame.select_one('.phone') else '.desktop')
            page.locator(selector).scroll_into_view_if_needed()
            result=page.locator(selector).evaluate(EXTRACT)
            result.update(id=code,title=frame.select_one('.cap span').get_text(),role={'C':'customer','M':'merchant','R':'courier','A':'admin'}[code[0]])
            for old,new in REPLACEMENTS.items(): result['title']=result['title'].replace(old,new)
            result['platform']='mobile' if frame.select_one('.phone') else 'windows'
            shot=Image.open(io.BytesIO(page.locator(selector).screenshot())).convert('RGBA')
            for layer in result['layers']:
                if layer['type']=='image': layer['asset']=asset(layer.pop('src'))
                if layer['type']=='svg':
                    layer.pop('svg')
                    x,y,w,h=layer['box']
                    icon=shot.crop((round(x*3),round(y*3),round((x+w)*3),round((y+h)*3)))
                    buf=io.BytesIO();icon.save(buf,format='PNG');raw=buf.getvalue()
                    name='media/'+hashlib.sha256(raw).hexdigest()[:20]+'.png'
                    (OUT/name).write_bytes(raw)
                    layer['asset']=name
                    layer['type']='image'
                if 'text' in layer:
                    for old,new in REPLACEMENTS.items(): layer['text']=layer['text'].replace(old,new)
                    if code=='A37' and layer['text']=='ساعة':layer['text']='—'
                if 'label' in layer:
                    for old,new in REPLACEMENTS.items(): layer['label']=layer['label'].replace(old,new)
                if layer.get('target') in EXCLUDED: layer['target']='C01' if code[0]=='C' else 'A02'
            frames.append(result)
            print(code,len(result['layers']),flush=True)
        browser.close()
    manifest={'sourceSha256':hashlib.sha256(source.read_bytes()).hexdigest(),'fonts':fonts,'screens':frames,'excluded':sorted(EXCLUDED)}
    (OUT/'screens.json').write_text(json.dumps(manifest,ensure_ascii=False,separators=(',',':')),'utf8')
    yaml='''name: maqtoop_ui\ndescription: Native Maqtoop interface primitives and owner-supplied design assets.\nversion: 0.1.0\npublish_to: none\nenvironment:\n  sdk: ^3.14.0\ndependencies:\n  material_ui: 1.11.1\n  flutter:\n    sdk: flutter\n  flutter_localizations:\n    sdk: flutter\ndev_dependencies:\n  flutter_test:\n    sdk: flutter\nflutter:\n  uses-material-design: true\n  assets:\n    - assets/screens.json\n    - assets/media/\n  fonts:\n'''
    for family in sorted(set(f['family'] for f in fonts)):
        yaml+='    - family: '+family+'\n      fonts:\n'
        for f in fonts:
            if f['family']==family: yaml+='        - asset: assets/'+f['path']+'\n          weight: '+str(f['weight'])+'\n'
    (OUT.parent/'pubspec.yaml').write_text(yaml,'utf8')
    print('Exported',len(frames),'native screen descriptions')

if __name__=='__main__': main()
