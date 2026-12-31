using CoachHub.Application.Common.Localization;

namespace CoachHub.Application.Exports;

/// <summary>
/// CSV column names in the requester's language (P21). Values stay machine-readable: ISO dates, numbers with a dot,
/// enums and measure names as the API names them, so files from either language compare and import alike.
/// </summary>
public static class CsvHeaders
{
    public static IReadOnlyList<string> Localize(IReadOnlyList<string> english) =>
        UiCulture.Current == UiCulture.Arabic ? english.Select(Localize).ToArray() : english;

    public static string Localize(string english) =>
        UiCulture.Current == UiCulture.Arabic && Arabic.TryGetValue(english, out var arabic) ? arabic : english;

    private static readonly Dictionary<string, string> Arabic = new(StringComparer.Ordinal)
    {
        ["Active"] = "نشط",
        ["Activity level"] = "مستوى النشاط",
        ["Answer"] = "الإجابة",
        ["Average daily steps"] = "متوسط الخطوات اليومية",
        ["Bedtime"] = "وقت النوم",
        ["Block"] = "الجزء",
        ["Calories"] = "السعرات",
        ["Carbohydrates (g)"] = "الكربوهيدرات (جم)",
        ["Classification"] = "التصنيف",
        ["Classified by coach"] = "صنّفه المدرب",
        ["Client"] = "العميل",
        ["Client ID"] = "معرّف العميل",
        ["Clients"] = "العملاء",
        ["Coach"] = "المدرب",
        ["Created"] = "تاريخ الإنشاء",
        ["Date"] = "التاريخ",
        ["Date of birth"] = "تاريخ الميلاد",
        ["Dietary notes"] = "ملاحظات غذائية",
        ["Dietary restrictions"] = "القيود الغذائية",
        ["Disliked foods"] = "الأطعمة غير المفضلة",
        ["Due"] = "الموعد",
        ["Duration (s)"] = "المدة (ث)",
        ["Email"] = "البريد الإلكتروني",
        ["Exercise"] = "التمرين",
        ["Fat (g)"] = "الدهون (جم)",
        ["Fiber (g)"] = "الألياف (جم)",
        ["Field"] = "الحقل",
        ["Food"] = "الطعام",
        ["Food preferences"] = "التفضيلات الغذائية",
        ["Form"] = "النموذج",
        ["Goal"] = "الهدف",
        ["Height (cm)"] = "الطول (سم)",
        ["Higher is better"] = "الأعلى أفضل",
        ["Join date"] = "تاريخ الانضمام",
        ["Kind"] = "النوع",
        ["Late"] = "متأخرة",
        ["Logged (UTC)"] = "وقت التسجيل (UTC)",
        ["Plan"] = "الباقة",
        ["Plan status"] = "حالة الباقة",
        ["Plan ends"] = "انتهاء الباقة",
        ["Last sign-in (UTC)"] = "آخر دخول (UTC)",
        ["Meal"] = "الوجبة",
        ["Measure"] = "القياس",
        ["Name"] = "الاسم",
        ["Notes"] = "ملاحظات",
        ["Phone"] = "الهاتف",
        ["Preferred foods"] = "الأطعمة المفضلة",
        ["Preferred meal count"] = "عدد الوجبات المفضل",
        ["Protein (g)"] = "البروتين (جم)",
        ["Quantity"] = "الكمية",
        ["Question"] = "السؤال",
        ["Recorded (UTC)"] = "وقت التسجيل (UTC)",
        ["Recorded by"] = "سجّله",
        ["Reps"] = "التكرارات",
        ["Set"] = "المجموعة",
        ["Set status"] = "حالة المجموعة",
        ["Set type"] = "نوع المجموعة",
        ["Sex"] = "الجنس",
        ["Skipped"] = "تم تخطيه",
        ["Source"] = "المصدر",
        ["Starting body fat (%)"] = "نسبة الدهون في البداية (%)",
        ["Starting weight (kg)"] = "الوزن في البداية (كجم)",
        ["Status"] = "الحالة",
        ["Submitted (UTC)"] = "وقت الإرسال (UTC)",
        ["Storage (MB)"] = "المساحة المستخدمة (ميغابايت)",
        ["Subscription"] = "الاشتراك",
        ["Test"] = "الاختبار",
        ["Training days per week"] = "أيام التدريب في الأسبوع",
        ["Training location"] = "مكان التدريب",
        ["Training preferences"] = "تفضيلات التدريب",
        ["Unit"] = "الوحدة",
        ["Value"] = "القيمة",
        ["Wake time"] = "وقت الاستيقاظ",
        ["Weight (kg)"] = "الوزن (كجم)",
        ["Workout"] = "جلسة التمرين",
        ["Workout status"] = "حالة جلسة التمرين",
    };
}
