import { readdir, readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';

const [folder, output] = process.argv.slice(2);
if (!folder || !output) throw new Error('Expected controls directory and a new CSV path');
const files = (await readdir(folder)).filter(x => x.endsWith('.json')).sort();
if (!files.length) throw new Error('No captured screens');
const rows = [['المشهد','الترتيب','العنصر','الاسم','مصدر الاسم','مفعّل','قراءة فقط','عدد الخيارات','تنبيه للمراجعة','الاختبار','الحالة','النتيجة الفعلية','الدليل','المراجع']];
for (const file of files) {
  const controls = JSON.parse(await readFile(join(folder,file),'utf8'));
  for (const [index,item] of controls.entries()) {
    const flags = [];
    if (!item.label) flags.push('بلا اسم');
    if (!item.enabled) flags.push('تحقق من سبب التعطيل');
    if (item.options === 0) flags.push('قائمة فارغة');
    const test = item.type === 'Button' ? 'نفّذ ثم ألغِ وكرّر وتحقق من الوجهة والأثر'
      : item.type === 'ComboBox' ? 'افحص المصدر والاختيار والحفظ والتغيير'
      : item.readOnly ? 'طابق المصدر وتحقق من منع التحرير'
      : 'اختبر القيم الصحيحة والحدود والخطأ والحفظ والاستئناف';
    rows.push([file.slice(0,-5), index+1, item.type, item.label,item.source,item.enabled,item.readOnly,
      item.options ?? '',flags.join(' / '), test,'لم يُختبر','','','']);
  }
}
function quote(value) {
  const s=String(value);
  return '"' + (/^\s*[=+@-]/.test(s) ? "'" : '') + s.replaceAll('"','""') + '"';
}
await writeFile(output,'\ufeff'+rows.map(r=>r.map(quote).join(',')).join('\r\n'),{flag:'wx'});
console.log({captures:files.length, controls:rows.length-1});
