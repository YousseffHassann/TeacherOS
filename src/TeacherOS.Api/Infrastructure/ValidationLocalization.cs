using System.Globalization;
using FluentValidation;

namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Makes FluentValidation output follow the request culture (via UseRequestLocalization):
/// built-in messages come from FluentValidation's own Arabic language pack; this resolver
/// additionally translates property display names so Arabic messages read fully Arabic.
/// Unknown names fall back to FluentValidation's default (split PascalCase) rendering.
/// </summary>
public static class ValidationLocalization
{
    private static readonly Dictionary<string, string> ArabicDisplayNames = new(StringComparer.Ordinal)
    {
        ["Amount"] = "المبلغ",
        ["AvailableFromUtc"] = "بداية الإتاحة",
        ["AvailableToUtc"] = "نهاية الإتاحة",
        ["Body"] = "نص الرسالة",
        ["Capacity"] = "السعة",
        ["CorrectAnswer"] = "الإجابة الصحيحة",
        ["CourseId"] = "الكورس",
        ["CurrencyCode"] = "العملة",
        ["Description"] = "الوصف",
        ["DurationMinutes"] = "المدة بالدقائق",
        ["DueAtUtc"] = "موعد التسليم",
        ["Email"] = "البريد الإلكتروني",
        ["ExternalCode"] = "الكود",
        ["FirstName"] = "الاسم الأول",
        ["FirstNameAr"] = "الاسم الأول (بالعربية)",
        ["LastNameAr"] = "اسم العائلة (بالعربية)",
        ["FullName"] = "الاسم الكامل",
        ["GradeLevel"] = "الصف الدراسي",
        ["GroupId"] = "المجموعة",
        ["Instructions"] = "التعليمات",
        ["LastName"] = "اسم العائلة",
        ["MaxScore"] = "الدرجة العظمى",
        ["Name"] = "الاسم",
        ["NewEmail"] = "البريد الإلكتروني الجديد",
        ["Notes"] = "الملاحظات",
        ["Options"] = "الخيارات",
        ["Password"] = "كلمة المرور",
        ["PaymentMethod"] = "طريقة الدفع",
        ["PhoneNumber"] = "رقم الهاتف",
        ["Points"] = "الدرجات",
        ["QuestionCount"] = "عدد الأسئلة",
        ["Questions"] = "الأسئلة",
        ["QuestionText"] = "نص السؤال",
        ["QuestionTypes"] = "أنواع الأسئلة",
        ["ReferenceNumber"] = "الرقم المرجعي",
        ["RefreshToken"] = "رمز التحديث",
        ["ScheduleSummary"] = "الجدول",
        ["StudentId"] = "الطالب",
        ["StudentIds"] = "الطلاب",
        ["Subject"] = "المادة",
        ["SubjectId"] = "المادة",
        ["Summary"] = "الملخص",
        ["TenantName"] = "اسم السنتر (بالإنجليزية)",
        ["TenantNameAr"] = "اسم السنتر (بالعربية)",
        ["Title"] = "العنوان",
        ["Topic"] = "الموضوع",
    };

    public static void Configure()
    {
        var defaultResolver = ValidatorOptions.Global.DisplayNameResolver;
        ValidatorOptions.Global.DisplayNameResolver = (type, member, expression) =>
        {
            if (member is not null
                && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ar", StringComparison.OrdinalIgnoreCase)
                && ArabicDisplayNames.TryGetValue(member.Name, out var arabic))
            {
                return arabic;
            }

            return defaultResolver?.Invoke(type, member, expression);
        };
    }
}
