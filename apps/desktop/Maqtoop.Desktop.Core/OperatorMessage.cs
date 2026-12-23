namespace Maqtoop.Desktop.Core;

/// <summary>Never display transport bodies, local paths or internal exception text to operators.</summary>
public static class OperatorMessage
{
    public static string For(Exception error) => error switch
    {
        ApiException { Code: "CATALOG_VERSION_CONFLICT" or "REVISION_CHANGED" or "STALE_DOCUMENT" or "STALE_DRAFT" }
            => "عُدّل السجل من جلسة أخرى. احتفظ بتغييراتك وراجع النسخة الأحدث قبل المتابعة.",
        ApiException { Code: "CATALOG_STATE_CONFLICT" } => "تغيّرت حالة المنتج. حدّث القائمة وراجع الإجراء المتاح.",
        ApiException { Code: "CATALOG_POLICY_NOT_CONFIGURED" } => "يلزم إكمال إعدادات الفرع قبل متابعة العملية.",
        ApiException { Code: "STOCK_CHANGED" or "OUT_OF_STOCK" } => "تغيّر الرصيد المتاح. حدّث المخزون وراجع الكمية.",
        ApiException { Code: "DUPLICATE_DOCUMENT" or "DUPLICATE_RECORD" or "DUPLICATE_INVOICE" or "IDEMPOTENCY_KEY_REUSED" }
            => "قد تكون العملية مسجلة. راجع السجل قبل تكرارها.",
        ApiException { Code: "SERIAL_EXISTS" } => "الرقم التسلسلي مسجل مسبقًا. راجع بيانات القطعة.",
        ApiException { Code: "FEATURE_LOCKED" } => "هذا الإجراء غير متاح حاليًا. راجع المسؤول.",
        ApiException { Code: "INVALID_IMAGE" } => "تعذرت قراءة الصورة. اختر صورة PNG أو JPEG صالحة.",
        ApiException { Code: "TIMEOUT" or "CONNECTION_FAILED" } or OperationCanceledException or System.Net.Http.HttpRequestException
            => "تعذّر تأكيد النتيجة. تحقق من مركز الاتصال وراجع السجل قبل إعادة المحاولة.",
        ApiException { Status: 400 or 422 } => "راجع الحقول المطلوبة والقيم المدخلة ثم حاول مجددًا.",
        ApiException { Status: 401 } => "انتهت الجلسة. سجّل الدخول مجددًا.",
        ApiException { Status: 403 } => "لا تملك صلاحية هذا الإجراء. راجع مسؤول الحساب.",
        ApiException { Status: 404 } => "لم يعد السجل متاحًا. حدّث القائمة وأعد اختياره.",
        ApiException { Status: 409 } => "تغيّرت البيانات. راجع السجل قبل تكرار العملية.",
        ApiException { Status: 413 } => "حجم الملف يتجاوز الحد المسموح. اختر ملفًا أصغر.",
        ApiException { Status: 429 } => "انتظر قليلًا قبل إعادة المحاولة.",
        System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException =>
            "تعذّر الوصول إلى الملف أو قراءة محتواه. تحقق من الصيغة والصلاحيات والمساحة المتاحة.",
        _ => "تعذّر إكمال الإجراء. راجع حالة السجل ثم أعد المحاولة أو تواصل مع المسؤول."
    };
}
