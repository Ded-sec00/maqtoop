"""Add missing approved project areas using the reference's native design tokens.

These screens are interface proposals; no financial, backup or AI operation runs.
Re-run after exporting the source reference. Idempotent.
"""
import json
from copy import deepcopy
from pathlib import Path

ASSETS=Path(__file__).resolve().parents[2]/'packages/maqtoop_ui/assets'

def main():
    path=ASSETS/'screens.json';manifest=json.loads(path.read_text('utf8'))
    manifest['screens']=[s for s in manifest['screens'] if not s.get('planExtension')]
    definitions=[
        ('C55','المطاعم والتوصيل','customer','mobile',[
            ('المطاعم المتاحة','اختر مطعمًا لمعرفة طريقة التوصيل والتغطية.'),
            ('المطعم يوفر التوصيل','يتولى المطعم توصيل الطلب بنفسه.'),
            ('توصيل مقطوب','إذا لم يوفر المطعم التوصيل، تتولاه مقطوب.'),
            ('عنوان التوصيل','أدخل عنوانك لفحص مسافة الطريق.'),
            ('طريقة الدفع','القريب يدعم الدفع عند الاستلام؛ البعيد مسبق. حد المسافة يحدده الأدمن.'),
        ]),
        ('C56','بطاقات هدايا مقطوب','customer','mobile',[
            ('كود البطاقة','أدخل كود بطاقة الهدية'),
            ('استخدام البطاقة','يمكن لحامل الكود استخدامها؛ الرصيد المتبقي يبقى على البطاقة.'),
            ('التحقق من الرصيد','يتطلب الاتصال بخدمة البطاقات'),
            ('حماية البطاقة','حافظ على سرية الكود؛ قيمة البطاقة غير قابلة للسحب نقدًا.'),
        ]),
        ('C57','أسعد مندوب التوصيل','customer','mobile',[
            ('شكرًا لمندوبك','اختر الطلب والمندوب المرتبط به.'),
            ('الطلب','اختر طلبًا'),('قيمة الهدية','أدخل قيمة الهدية'),
            ('مصدر التمويل','اختر وسيلة دفع متاحة'),
            ('معاينة الهدية','تُراجع القيمة والمندوب ومصدر التمويل قبل أي تأكيد. لا إرسال من المعاينة.'),
        ]),
        ('R34','هدايا العملاء','courier','mobile',[
            ('أسعد مندوب التوصيل','الهدايا مرتبطة بالطلب وبالتمويل المؤكد.'),
            ('الهدايا المستلمة','لا توجد بيانات متصلة في المعاينة'),
            ('تفاصيل الهدية','الطلب والمبلغ والحالة ومرجع العملية'),
        ]),
        ('A47','إدارة بطاقات الهدايا','admin','windows',[
            ('البطاقات','إصدار النظام أو إضافة إدارية، مع تتبع الرصيد والاستخدام.'),
            ('إضافة بطاقة','القيمة والعملة ومرجع الإصدار وسبب الإضافة'),
            ('تطبيقات السداد','جيب • جوالي • فلوسك • يمن والت • ون كاش؛ الربط يتطلب قبول المزود.'),
            ('ضوابط البطاقة','حامل الكود يستخدم البطاقة؛ لا سحب نقدي. لا أكواد حقيقية في المعاينة.'),
        ]),
        ('A48','دردشة خدمة العملاء الداخلية','admin','windows',[
            ('محادثات الفريق','محادثات الموظفين وفق العضويات والصلاحيات.'),
            ('البحث عن محادثة','ابحث باسم الموظف أو مرجع الطلب'),
            ('المحادثة','اختر محادثة لعرض الرسائل'),
            ('كتابة رسالة','اكتب رسالة للفريق'),
        ]),
        ('A49','مساعد الإدارة','admin','windows',[
            ('مساعد مقطوب','الخدمات المتاحة حسب صلاحيات الموظف، والمفتاح يبقى على الخادم.'),
            ('الطلب','اكتب استعلامًا أو تعديلًا مقترحًا'),
            ('معاينة التغيير','السجل والقيمة الحالية والجديدة والأثر؛ لا تنفيذ دون تأكيد مستخدم مخول.'),
            ('التأكيد','يتطلب خدمة معتمدة وفحص الصلاحيات والنسخة وتسجيل التدقيق.'),
        ]),
        ('A50','النسخ الاحتياطي والاستعادة','admin','windows',[
            ('حالة النسخ','غير متصلة بخدمة نسخ؛ لا توجد نتيجة استعادة متحققة في هذه الواجهة.'),
            ('الأصول المحمية','قاعدة البيانات • المرفقات • المفاتيح • الإعدادات'),
            ('آخر نسخة واختبار استعادة','بانتظار دليل فعلي من نظام النسخ'),
            ('طلب تجربة استعادة','بيئة معزولة، مع مرجع النسخة وتحقق سلامة البيانات.'),
            ('الأهداف','RPO وRTO والاحتفاظ تُعرض بعد اعتمادها وقياسها؛ لا قيم مفعلة افتراضيًا.'),
        ]),
    ]
    for code,title,role,platform,items in definitions:
        base=next(s for s in manifest['screens'] if s['id']==('A32' if platform=='windows' else 'R30' if role=='courier' else 'C41'))
        screen=deepcopy(base);screen.update(id=code,title=title,role=role,platform=platform,planExtension=True)
        if platform=='windows':
            screen['layers']=[n for n in screen['layers'] if n['box'][0]>937 or n['box'][1]<70]
            x,y,w=24,87,885
        else:
            screen['layers']=[n for n in screen['layers'] if n['box'][1]<25 or n['box'][1]>576]
            x,y,w=16,44,280
        def add(node_type,box,**kwargs):
            screen['layers'].append(dict(type=node_type,box=box,clip=[0,0,screen['width'],screen['height']],**kwargs))
        def text(value,box,size=12,weight=400,color='#171a20'):
            add('text',box,text=value,size=size,weight=weight,color=color,align='right',direction='rtl',lineHeight=size*1.6)
        text(title,[x,y,w,36],20 if platform=='windows' else 17,700)
        y+=48
        for index,(heading,body) in enumerate(items):
            h=70 if platform=='windows' else 78
            add('rect',[x,y,w,h],color='#ffffff',border='#e7e8ec',borderWidth=1,radius=14)
            text(heading,[x+12,y+7,w-24,22],13,700)
            text(body,[x+12,y+30,w-24,h-31],11,color='#626774')
            if any(a in heading for a in ['كود','عنوان','قيمة','مصدر','كتابة','البحث','الطلب']):
                add('action',[x+8,y+28,w-16,h-32],id=1000+index,target='',label=heading,kind='field')
            y+=h+9
        manifest['screens'].append(screen)
    path.write_text(json.dumps(manifest,ensure_ascii=False,separators=(',',':')),'utf8')
    print('Added',len(definitions),'plan-aligned screens; total',len(manifest['screens']))

if __name__=='__main__':main()
