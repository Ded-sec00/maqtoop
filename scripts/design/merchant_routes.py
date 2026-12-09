"""Windows merchant routes that stay within the desktop reference."""
ROUTES = {
    'M16': {'بيع نقدي': 'M17'},
    'M17': {'كشف الفواتير': 'M24'},
    'M18': {'إضافة دفعة': 'M19', 'تحويل داخلي': 'M38'},
    'M20': {'منتج جديد': 'M37', 'استيراد Excel': 'M21', 'ربط نظامي': 'M33'},
    'M24': {'المشتريات': 'M26'},
    'M31': {'عرض الفاتورة': 'M24', 'مزامنة': 'M32'},
    'M39': {'كشف الحركة': 'M24'},
}
DESKTOP = {'M16','M17','M18','M19','M20','M21','M24','M26','M29','M31','M32','M33','M37','M38','M39'}

def wire_merchant(screen):
    for node in screen['layers']:
        if node['type'] != 'action' or node.get('kind') == 'field':
            continue
        label, page = node['label'], screen['id']
        target = ROUTES.get(page, {}).get(label, node.get('target'))
        if (page, label) in {('M24','نوع السند'),('M24','سندات القبض والصرف'),
                              ('M29','إضافة فرع'),('M31','سجل التسليم'),('M39','تأكيد طلب السحب')}:
            target = None
        if target in DESKTOP:
            node.update(target=target, behavior='route')
        else:
            node.pop('target', None)
            if node.get('behavior') == 'route':
                node['behavior'] = 'inspect'
