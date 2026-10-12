using System.Globalization;

namespace TeacherOS.Application.Common;

/// <summary>
/// Culture-aware text selection for hand-written validation messages.
/// FluentValidation's built-in messages localize automatically via its LanguageManager;
/// this helper covers our custom <c>WithMessage</c> strings. Must be used lazily
/// (<c>.WithMessage(_ =&gt; ValidationMessages.L(...))</c>) so the request culture applies.
/// </summary>
public static class ValidationMessages
{
    public static bool IsArabic =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ar", StringComparison.OrdinalIgnoreCase);

    public static string L(string english, string arabic) => IsArabic ? arabic : english;

    /// <summary>Arabic names for resources referenced in <see cref="NotFoundException"/> details.</summary>
    private static readonly Dictionary<string, string> ArabicResourceNames = new(StringComparer.Ordinal)
    {
        ["Answer"] = "الإجابة",
        ["AnswerPhoto"] = "صورة الإجابة",
        ["Assignment"] = "الواجب",
        ["AssistantAccount"] = "حساب المساعد",
        ["Attempt"] = "المحاولة",
        ["AttendanceSession"] = "جلسة الحضور",
        ["Course"] = "الكورس",
        ["Enrolled student"] = "الطالب المسجّل",
        ["Enrollment"] = "التسجيل",
        ["Exam"] = "الامتحان",
        ["Group"] = "المجموعة",
        ["Lesson"] = "الدرس",
        ["LessonResource"] = "مرفق الدرس",
        ["LiveSession"] = "الحصة المباشرة",
        ["Notification"] = "الإشعار",
        ["Parent"] = "ولي الأمر",
        ["Parent link"] = "ارتباط ولي الأمر",
        ["PaymentPlan"] = "خطة الدفع",
        ["Student"] = "الطالب",
        ["StudentSubscription"] = "اشتراك الطالب",
        ["Subject"] = "المادة",
        ["Submission"] = "التسليم",
    };

    public static string ResourceName(string resource) =>
        IsArabic && ArabicResourceNames.TryGetValue(resource, out var arabic) ? arabic : resource;
}
