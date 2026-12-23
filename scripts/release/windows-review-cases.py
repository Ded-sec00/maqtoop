"""Build a local comparison sheet. Never infer acceptance from a capture."""
import csv, html, json, re, sys
from pathlib import Path
from urllib.parse import unquote, urlparse

coverage, previous, run = map(Path, sys.argv[1:4])
report = json.loads((run/'verification.json').read_text(encoding='utf-8-sig'))
if not report['ok']:
    raise ValueError('Run did not pass')
refs = {}
for uri in re.findall(r'file:///[^"]+',previous.read_text(encoding='utf-8-sig')):
    path = Path(unquote(urlparse(uri).path.lstrip('/')))
    if len(sys.argv)>4 and not path.is_file():
        path = Path(sys.argv[4]).resolve()/path.name
    if path.suffix.lower() in {'.png','.jpg','.jpeg','.webp'} and path.is_file():
        refs[path.name]=path
with coverage.open(encoding='utf-8-sig') as file:
    cases=list(csv.DictReader(file))
expected={f'A{i:02}-{j:02}' for i in [*range(2,39),*range(45,87)] for j in range(1,5)}
assert len(cases)==316 and {x['الحالة'] for x in cases}==expected
errors=Path(sys.argv[5]) if len(sys.argv)>5 else None
if errors and not all((errors/f'desk-error-{k[:3]}-wpf.png').is_file() for k in expected):
    raise ValueError('Incomplete set of interruption captures')
rows=[]
for case in cases:
    key=case['الحالة']
    screen=key[:3]
    path=refs.get(case['مرجع التصميم المرشح'])
    shot=run/f'screen-{screen}-96.png'
    if not shot.is_file():
        raise ValueError(screen)
    specific=run/f'case-{key}-96.png'
    if specific.is_file():
        shot=specific
    evidence=shot.name
    limit='لقطة خاصة بالحالة تتطلب مراجعة' if specific.is_file() else 'لقطة الشاشة العامة فقط' if key.endswith('01') else 'يلزم تشغيل الحالة الفرعية وتصويرها'
    if key.endswith('-04') and errors:
        evidence=(errors/f'desk-error-{screen}-wpf.png').resolve().as_uri()
        limit='انقطاع قراءة عام في اختبار سطح المكتب، لم يثبت تعطل مصدر هذا القسم وحده'
    rows.append([key,case['الواجهة'],case['المطلوب'],path.as_uri() if path else '',evidence,limit,
                 'لم تعتمد','','',''])
if not any(row[3] for row in rows):
    raise ValueError('No references found. Supply the relocated image directory.')
with (run/'cases316.csv').open('x',encoding='utf-8-sig',newline='') as file:
    out=csv.writer(file)
    out.writerow(['الحالة','الواجهة','المطلوب','المرجع','لقطة التطبيق','حد الدليل','الحكم','الفروق','دليل إعادة الاختبار','المراجع'])
    out.writerows(rows)
page="""<!doctype html><html lang="ar" dir="rtl"><meta charset="utf-8">
<title>مراجعة مقطوب | الإدارة</title><style>body{font:17px Tahoma;background:#f5f6fa;color:#182030;margin:24px}nav{position:sticky;top:0;background:white;padding:12px;border-bottom:3px solid #b6112c}select,button{font:inherit;padding:8px;margin:4px}main{display:flex;gap:12px}section{flex:1;background:white;padding:12px}img{width:100%}strong{color:#a71534}</style>
<nav><button id="prev">السابق</button><select id="choice"></select><button id="next">التالي</button><span id="pos"></span></nav>
<h2></h2><strong></strong><main><section>مرجع التصميم<p id="ref"></p></section><section>لقطة التطبيق، اضغط للتكبير<p id="actual"></p></section></main>
<script>const rows=DATA,sel=document.querySelector('select');
rows.forEach((r,i)=>sel.add(new Option(r[0]+' · '+r[1]+(r[3]?'':' · بلا مرجع'),i)));
function display(i){if(i<0||i>=rows.length)return;sel.selectedIndex=i;const r=rows[i];
document.querySelector('h2').textContent=r[2];document.querySelector('strong').textContent=r[5]+' · لم تعتمد المطابقة';
document.getElementById('pos').textContent=(i+1)+' / '+rows.length;
for(const [id,url] of [['ref',r[3]],['actual',r[4]]]){const box=document.getElementById(id);box.replaceChildren();
if(!url){box.textContent='لا توجد صورة مرجعية لهذه الحالة';continue}
const a=document.createElement('a'),img=new Image();a.target='_blank';a.rel='noopener';a.href=img.src=url;a.append(img);box.append(a)}}
sel.onchange=()=>display(sel.selectedIndex);document.getElementById('prev').onclick=()=>display(sel.selectedIndex-1);
document.getElementById('next').onclick=()=>display(sel.selectedIndex+1);display(0)</script></html>"""
(run/'compare316.html').write_text(page.replace('DATA',json.dumps(rows,ensure_ascii=False).replace('<',r'\u003c')),encoding='utf-8')
print(len(rows),sum(bool(r[3]) for r in rows))
