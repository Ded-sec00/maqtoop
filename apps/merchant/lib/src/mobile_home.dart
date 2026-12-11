part of 'app.dart';

const _merchantTabs = ['M03', 'M04', 'M09', 'M22', 'M30'];
const _merchantTitles = {
  'M01': 'دخول التاجر',
  'M02': 'اختيار الفرع بعد الدخول',
  'M03': 'نظرة عامة',
  'M04': 'طلبات التاجر',
  'M05': 'تجهيز الحصة',
  'M06': 'نقطة البيع',
  'M07': 'سند بيع نقدي ومزامنة',
  'M08': 'تسليم الطلب من التاجر',
  'M09': 'منتجات التاجر',
  'M10': 'إنشاء منتج وبياناته',
  'M11': 'مساعد الوصف',
  'M12': 'مساعد الصور',
  'M13': 'إرسال المنتج للمراجعة',
  'M14': 'حالة المراجعة',
  'M15': 'سعر الصنف وسعر الصرف',
  'M22': 'الأرصدة',
  'M23': 'طلب سحب المستحق',
  'M25': 'حالة السحب أو المصارفة',
  'M27': 'العروض والخصومات',
  'M28': 'موظفو التاجر وصلاحياتهم',
  'M30': 'الإعدادات ومركز الإشعارات',
  'M34': 'صندوق إشعارات التاجر',
  'M35': 'حالة مساعد المحتوى',
  'M36': 'مسودة المنتج',
  'M40': 'حالة حساب التاجر',
  'M41': 'مراجعة حد السحب',
  'M42': 'تأكيد إرسال طلب سحب',
};

// These screens reflect the current API contracts and never simulate a successful operation.
const _merchantUnavailable = {
  'M04': (
    'عرض الطلبات متوقف إلى أن يتحقق الخادم من تفويض الفرع لكل طلب.',
    ['M05', 'M08'],
  ),
  'M05': (
    'يتطلب تجهيز الحصة طلبًا مخوّلًا وإجراء تأكيد جاهزية من الخادم.',
    ['M08'],
  ),
  'M06': (
    'يتطلب البيع النقدي اعتماد المخزون وقواعد حجزه. البيع من المسودات متوقف.',
    ['M07'],
  ),
  'M07': (
    'يظهر السند عند اعتماد حفظ البيع والمزامنة. لا توجد فاتورة مرتبطة.',
    ['M06'],
  ),
  'M08': ('يظهر رمز الاستلام لطلب هذا الفرع عند تخصيصه عبر الخادم.', ['M05']),
  'M11': (
    'توليد الوصف ينتظر تفعيل خدمة المحتوى. يمكنك كتابة الوصف في المسودة.',
    ['M35'],
  ),
  'M12': (
    'توليد الصور ينتظر تفعيل خدمة المحتوى. يمكنك إرفاق الصورة الأصلية.',
    ['M35'],
  ),
  'M22': (
    'يظهر الرصيد بعد تفعيل كشف حساب التاجر وربطه بدفتر المستحقات.',
    ['M23', 'M25'],
  ),
  'M23': (
    'يتطلب طلب السحب رصيدًا معتمدًا ومستفيدًا موثقًا وحساب رسوم من الخادم.',
    ['M41'],
  ),
  'M25': (
    'تظهر حالة السحب أو المصارفة عند ربط سجل العمليات المالية.',
    <String>[],
  ),
  'M27': (
    'يتطلب إرسال عرض موافقة الكتالوج وتحديد مصدر تمويل الخصم.',
    <String>[],
  ),
  'M28': (
    'تدير مقطوب صلاحيات الحساب والفرع حاليًا. أدوات إدارة الموظفين للتاجر بانتظار عقدها.',
    <String>[],
  ),
  'M34': ('تظهر التنبيهات عند ربط صندوق الإشعارات بحساب التاجر.', <String>[]),
  'M35': (
    'خدمة توليد المحتوى غير مفعّلة. يبقى النص والصور المدخلة في المحرر.',
    <String>[],
  ),
  'M41': (
    'يفحص الخادم مجموع المبلغ والرسوم مقابل المتاح عند ربط السحب. لا يوجد طلب جارٍ.',
    ['M42'],
  ),
  'M42': (
    'يظهر مرجع السحب بعد تأكيد الخادم تسجيل الطلب. لا يوجد مرجع لطلب حالي.',
    ['M25'],
  ),
};

class _MerchantBrand extends StatelessWidget {
  const _MerchantBrand();
  @override
  Widget build(BuildContext context) => Align(
    alignment: AlignmentDirectional.centerStart,
    child: Image.asset(
      'assets/merchant-logo.png',
      height: 35,
      semanticLabel: 'مقطوب',
    ),
  );
}

class _AccountApproval extends StatelessWidget {
  const _AccountApproval();
  @override
  Widget build(BuildContext context) => Scaffold(
    key: const Key('merchant-M40'),
    appBar: AppBar(title: const Text('حالة حساب التاجر')),
    body: const SafeArea(
      child: SingleChildScrollView(
        padding: EdgeInsets.all(20),
        child: _Notice(
          'إذا كان طلب اعتمادك قيد المراجعة، تواصل مع إدارة مقطوب لمعرفة حالته. يعرض تسجيل الدخول نتيجة التحقق العامة لحماية بيانات الحساب.',
        ),
      ),
    ),
  );
}

Widget _mobileHome(_MerchantHomeState state, BuildContext context) {
  final c = state.c;
  final route = state._phoneRoutes.last;
  final page = c.selectedBranch == null || c.suspended
      ? 'M02'
      : state._history
      ? 'M14'
      : state._editor != null && route == 'M09'
      ? 'M10'
      : state._detailRequested && route == 'M09'
      ? 'M14'
      : route;
  final showTabs =
      !c.suspended &&
      c.selectedBranch != null &&
      !state._history &&
      state._editor == null &&
      !state._detailRequested &&
      _merchantTabs.contains(page);
  final canGoBack =
      !c.suspended &&
      c.selectedBranch != null &&
      (state._editor != null ||
          state._detailRequested ||
          state._history ||
          page != 'M03');
  final selected = _merchantTabs.indexOf(page);

  return PopScope(
    canPop: !canGoBack,
    onPopInvokedWithResult: (didPop, _) {
      if (!didPop && canGoBack) unawaited(state._backPhone());
    },
    child: Scaffold(
      key: Key('merchant-$page'),
      appBar: AppBar(
        automaticallyImplyLeading: false,
        backgroundColor: Colors.white,
        centerTitle: true,
        toolbarHeight: 46,
        surfaceTintColor: Colors.transparent,
        leadingWidth: page == 'M03' ? 68 : null,
        leading: page == 'M03'
            ? const Padding(
                padding: EdgeInsetsDirectional.only(start: 10),
                child: _MerchantBrand(),
              )
            : canGoBack && !showTabs
            ? BackButton(onPressed: state._backPhone)
            : null,
        title: Text(
          _merchantTitles[page]!,
          style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700),
          maxLines: 2,
          overflow: TextOverflow.ellipsis,
        ),
        actions: [
          if (showTabs)
            IconButton(
              tooltip: 'تغيير الفرع',
              onPressed: () => state._routePhone('M02'),
              icon: const Icon(Icons.storefront_outlined),
            ),
          if (page == 'M02' || page == 'M30')
            IconButton(
              key: const Key('logout'),
              tooltip: 'تسجيل الخروج',
              onPressed: c.logout,
              icon: const Icon(Icons.logout),
            ),
        ],
      ),
      body: SafeArea(
        bottom: !showTabs,
        child: Padding(
          padding: const EdgeInsets.fromLTRB(11, 11, 11, 0),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (c.error case final String error) _Notice(error, error: true),
              Expanded(
                child: c.suspended
                    ? Center(
                        child: FilledButton(
                          onPressed: c.resume,
                          child: const Text('إعادة التحقق من الصلاحية'),
                        ),
                      )
                    : _merchantPhoneBody(state, page),
              ),
            ],
          ),
        ),
      ),
      bottomNavigationBar: showTabs
          ? NavigationBarTheme(
              data: NavigationBarThemeData(
                backgroundColor: Colors.white,
                indicatorColor: brandRed.withValues(alpha: .08),
                labelTextStyle: WidgetStateProperty.resolveWith(
                  (states) => TextStyle(
                    fontSize: 10,
                    fontWeight: FontWeight.w700,
                    color: states.contains(WidgetState.selected)
                        ? brandRed
                        : const Color(0xff505765),
                  ),
                ),
              ),
              child: NavigationBar(
                height: 50,
                selectedIndex: selected,
                labelBehavior: MediaQuery.textScalerOf(context).scale(10) > 14
                    ? NavigationDestinationLabelBehavior.onlyShowSelected
                    : NavigationDestinationLabelBehavior.alwaysShow,
                onDestinationSelected: (index) =>
                    state._routePhone(_merchantTabs[index], replace: true),
                destinations: const [
                  NavigationDestination(
                    key: Key('tab-M03'),
                    icon: _MerchantIcon('b755ec3cdca5c30d68c4'),
                    label: 'الرئيسية',
                  ),
                  NavigationDestination(
                    key: Key('tab-M04'),
                    icon: _MerchantIcon('ae58a5f7b2767a6a8794'),
                    label: 'الطلبات',
                  ),
                  NavigationDestination(
                    key: Key('tab-M09'),
                    icon: _MerchantIcon('1210565da52dfdce8374'),
                    label: 'المنتجات',
                  ),
                  NavigationDestination(
                    key: Key('tab-M22'),
                    icon: _MerchantIcon('27d5a4376ef00d594fdd'),
                    label: 'أرصدتي',
                  ),
                  NavigationDestination(
                    key: Key('tab-M30'),
                    icon: _MerchantIcon('bfc2250336bd138c684d'),
                    label: 'المزيد',
                  ),
                ],
              ),
            )
          : null,
    ),
  );
}

class _MerchantIcon extends StatelessWidget {
  const _MerchantIcon(this.asset);
  final String asset;
  @override
  Widget build(BuildContext context) => Image.asset(
    'assets/media/$asset.png',
    package: 'maqtoop_ui',
    width: 20,
    height: 20,
    excludeFromSemantics: true,
  );
}

Widget _merchantPhoneBody(_MerchantHomeState state, String page) {
  if (page == 'M02') return state._branches();
  if (page == 'M09') return state._list();
  final c = state.c;
  final editor = state._editor;
  if (page == 'M10' && editor != null) {
    return DraftEditorPanel(
      key: ValueKey(editor),
      editor: editor,
      onClose: state._backPhone,
      pickImage: state.widget.imagePicker,
      openMerchantPage: state._routePhone,
    );
  }
  if (page == 'M14' && state._detailRequested) {
    final draft = c.detail;
    if (state._history && draft != null) {
      return _MerchantRevisionHistory(
        key: ValueKey(draft.id),
        controller: c,
        draft: draft,
      );
    }
    return state._details();
  }

  Widget link(String id, {String? label}) => ListTile(
    key: Key('open-$id'),
    title: Text(label ?? _merchantTitles[id]!),
    trailing: const Icon(Icons.chevron_left),
    onTap: () => state._routePhone(id),
  );

  final panels = <Widget>[];
  if (page == 'M03') {
    panels.addAll([
      Material(
        color: const Color(0xff21232c),
        borderRadius: BorderRadius.circular(13),
        child: InkWell(
          key: const Key('open-M22'),
          borderRadius: BorderRadius.circular(13),
          onTap: () => state._routePhone('M22'),
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text(
                  'صافي المتاح',
                  style: TextStyle(color: Colors.white70),
                ),
                const SizedBox(height: 4),
                const Text(
                  'بانتظار الربط',
                  style: TextStyle(
                    color: Colors.white,
                    fontSize: 22,
                    fontWeight: FontWeight.w700,
                  ),
                ),
                Text(
                  c.selectedBranch!.label,
                  style: const TextStyle(color: Colors.white70),
                ),
              ],
            ),
          ),
        ),
      ),
      const SizedBox(height: 8),
      Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Expanded(
            child: _PhoneCard(child: link('M04', label: 'طلبات مدفوعة')),
          ),
          const SizedBox(width: 8),
          Expanded(
            child: _PhoneCard(child: link('M06', label: 'مبيعات نقدية')),
          ),
        ],
      ),
      Padding(
        padding: const EdgeInsets.symmetric(vertical: 10),
        child: Wrap(
          spacing: 10,
          runSpacing: 6,
          children: [
            FilledButton(
              onPressed: () => state._routePhone('M06'),
              child: const Text('بيع نقدي'),
            ),
            OutlinedButton.icon(
              key: const Key('newDraftFromHome'),
              icon: const Icon(Icons.add),
              label: const Text('منتج جديد'),
              onPressed: () => state._startEditor(),
            ),
          ],
        ),
      ),
      const _DashboardEmpty(
        'طلبات تحتاج تجهيز',
        'تتاح الطلبات بعد تفعيل التحقق من صلاحيات الفروع.',
      ),
      const _DashboardEmpty(
        'تنبيه المخزون',
        'تظهر التنبيهات بعد ربط مخزون الفرع.',
      ),
    ]);
  } else if (page == 'M30') {
    panels.addAll([
      ListTile(
        title: Text(c.session!.loginName, textDirection: TextDirection.ltr),
        subtitle: const Text('حساب تاجر'),
      ),
      link('M34', label: 'التنبيهات'),
      link('M02', label: 'الفروع المخوّلة'),
      link('M27'),
      link('M28'),
    ]);
  } else if (page == 'M14' && editor?.saved?.state == 'pending_review') {
    panels.addAll([
      _Info('المنتج', editor!.saved!.title),
      const Align(
        alignment: AlignmentDirectional.centerStart,
        child: _StateBadge('pending_review'),
      ),
      const SizedBox(height: 12),
      OutlinedButton(
        onPressed: state._backPhone,
        child: const Text('متابعة المسودة'),
      ),
      TextButton(
        onPressed: () {
          state._routePhone('M09', replace: true);
          state._closeEditor();
        },
        child: const Text('العودة للمنتجات'),
      ),
    ]);
  } else if (page == 'M15') {
    final supply = c.detail?.content['supplyAmount'];
    panels.addAll([
      if (supply != null) _Info('سعر التوريد المقترح', '$supply ر.ي'),
      const _Notice(
        'سعر البيع للعميل والصرف والعمولة تنتظر اعتماد الكتالوج والسعر من مقطوب.',
      ),
    ]);
  } else if (page == 'M13' && editor?.saved != null) {
    final saved = editor!.saved!;
    panels.addAll([
      _PhoneCard(
        child: Padding(
          padding: const EdgeInsets.all(11),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  saved.title,
                  style: const TextStyle(fontWeight: FontWeight.w700),
                ),
              ),
              _StateBadge(saved.state),
            ],
          ),
        ),
      ),
      const Padding(
        padding: EdgeInsets.symmetric(vertical: 7),
        child: Text(
          'ما سيتم إرساله',
          style: TextStyle(fontWeight: FontWeight.w700),
        ),
      ),
      _PhoneCard(
        child: Column(
          children: [
            _Info(
              'سعر التوريد المقترح',
              '${saved.content['supplyAmount']} ر.ي',
            ),
            _Info('الكمية المقترحة', '${saved.content['initialQuantity']}'),
            _Info('الصور المرفقة', '${saved.mediaIds.length}'),
          ],
        ),
      ),
      const _Notice('يُرسل إلى المراجعة الداخلية. النشر والبيع غير مفعّلين.'),
      if (editor.error case final String error) _Notice(error, error: true),
      FilledButton(
        key: const Key('confirm-mobile-submit'),
        onPressed: editor.canSubmit
            ? () => state._submitPhoneDraft(editor)
            : null,
        child: const Text('تأكيد الإرسال للمراجعة الداخلية'),
      ),
      if (editor.hasPending)
        OutlinedButton(
          onPressed: editor.busy
              ? null
              : () => state._submitPhoneDraft(editor, retry: true),
          child: const Text('إعادة المحاولة بنفس العملية'),
        ),
      if (editor.busy) const LinearProgressIndicator(),
    ]);
  } else if (page == 'M36' && editor?.saved != null) {
    panels.addAll([
      _Info('المنتج', editor!.saved!.title),
      const _Notice('حُفظت المسودة ويمكن الرجوع إليها أو إرسالها للمراجعة.'),
      if (editor.canSubmit)
        FilledButton(
          onPressed: () => state._routePhone('M13'),
          child: const Text('متابعة للمراجعة'),
        ),
    ]);
  } else if (_merchantUnavailable[page] case (final message, final links)) {
    panels.addAll([
      _Notice(message),
      if (_merchantGatedActions[page] case final label?)
        Padding(
          padding: const EdgeInsets.only(top: 12),
          child: FilledButton(onPressed: null, child: Text(label)),
        ),
      for (final id in links) _PhoneCard(child: link(id)),
    ]);
  }
  return ListView(
    key: ValueKey(page),
    padding: const EdgeInsets.only(bottom: 16),
    children: panels,
  );
}

class _PhoneCard extends StatelessWidget {
  const _PhoneCard({required this.child});
  final Widget child;
  @override
  Widget build(BuildContext context) => Card(
    margin: const EdgeInsets.only(bottom: 6),
    color: Colors.white,
    elevation: 0,
    shape: RoundedRectangleBorder(
      borderRadius: BorderRadius.circular(10),
      side: const BorderSide(color: Color(0xffe7e8ec)),
    ),
    child: child,
  );
}

class _DashboardEmpty extends StatelessWidget {
  const _DashboardEmpty(this.title, this.message);
  final String title, message;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 12),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text(
          title,
          style: Theme.of(context).textTheme.titleMedium
              ?.copyWith(fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 5),
        _PhoneCard(
          child: Padding(
            padding: const EdgeInsets.all(12),
            child: Text(message),
          ),
        ),
      ],
    ),
  );
}

const _merchantGatedActions = {
  'M05': 'تأكيد جاهزية الحصة',
  'M06': 'إتمام البيع النقدي',
  'M07': 'عرض السند',
  'M08': 'عرض رمز الاستلام',
  'M11': 'توليد الوصف',
  'M12': 'توليد الصورة',
  'M23': 'تأكيد طلب السحب',
  'M27': 'إرسال العرض',
  'M28': 'إضافة موظف',
  'M35': 'أعد التوليد',
};
