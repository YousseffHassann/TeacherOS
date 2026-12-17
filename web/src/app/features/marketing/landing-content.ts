import { Lang } from '../../core/i18n';

/** Sales WhatsApp for the Book-a-demo buttons (international format, digits only). */
export const DEMO_WHATSAPP = {
  number: '201278956883',
  message: {
    ar: 'أهلًا، أنا مدرس/صاحب سنتر وعايز أحجز عرضًا لمثابر.',
    en: 'Hi, I would like to book a Muthabr demo.',
  } as Record<Lang, string>,
};

/**
 * Marketing copy for the public landing page, kept out of the global i18n dictionary on
 * purpose: it is long-form prose that changes with campaigns, not UI chrome. Every claim
 * here describes a shipped feature — keep it that way when editing.
 */
export interface LandingCopy {
  other: string;
  themeToggle: string;
  nav: { signIn: string; create: string; demo: string };
  hero: {
    eyebrow: string; h1: string; sub: string; cta1: string; cta2: string; note: string;
    live: string; codeLabel: string; qindex: string; qmeta: string; q: string; opts: string[];
    phoneTop: [string, string]; phoneLabel: string;
  };
  day: { eyebrow: string; h2: string; p: string; steps: [string, string, string][] };
  pa: { eyebrow: string; h2: string; rows: [string, string][] };
  cat: { eyebrow: string; h2: string; p: string; groups: [string, string[]][] };
  portals: { eyebrow: string; h2: string; list: [string, string, string[]][] };
  why: { eyebrow: string; h2: string; items: [string, string][] };
  faq: { eyebrow: string; h2: string; items: [string, string][] };
  close: { h2: string; p: string; cta: string; demo: string };
  footer: [string, string];
}

export const LANDING: Record<Lang, LandingCopy> = {
  ar: {
    other: 'English',
    themeToggle: 'التبديل بين الوضع الفاتح والداكن',
    nav: { signIn: 'تسجيل الدخول', create: 'أنشئ سنترك', demo: 'احجز عرضًا على واتساب' },
    hero: {
      eyebrow: 'للمدرسين الخصوصيين والسناتر',
      h1: 'درّس براحتك… وسيب الورق علينا.',
      sub: 'حضور ومصاريف وواجبات وامتحانات وفيديوهات دروس محمية وتواصل مع أولياء الأمور ومساعد ذكاء اصطناعي ومسابقات مباشرة داخل الفصل — نظام واحد بالعربي والإنجليزي.',
      cta1: 'أنشئ سنترك — أول شهر مجانًا', cta2: 'شوف كل المميزات',
      note: 'إنشاء الحساب مجاني ويبدأ التجربة بعد الموافقة · اشتراك شهري واحد للسنتر كله مهما زاد عدد الطلاب.',
      live: 'مباشر الآن · الساحة', codeLabel: 'كود الدخول',
      qindex: 'سؤال 2 من 10', qmeta: '18 في القاعة · 12 أجابوا',
      q: 'أي من هذه الكميات كمية متجهة؟',
      opts: ['السرعة المتجهة', 'الكتلة', 'درجة الحرارة', 'الطاقة'],
      phoneTop: ['يوسف', '1,240'], phoneLabel: 'اضغط إجابتك',
    },
    day: {
      eyebrow: 'يوم واحد في السنتر',
      h2: 'من الباب لحد البيت — كل خطوة متسجلة لوحدها',
      p: 'مش وحدات منفصلة: نفس الطالب ونفس البيانات بتمشي معاك من لحظة دخوله لحد إشعار ولي الأمر بالليل.',
      steps: [
        ['07:58', 'عند الباب', 'الطالب يمسح بطاقة QR الشهرية — حاضر. وولي أمر الغائب وصله إشعار من غير أي خطوة زيادة.'],
        ['08:10', 'في الدرس', 'فيديو الدرس السابق اتشاف والكويز نجح فيه، فدرس النهارده مفتوح — والباقي لسه مقفول.'],
        ['08:45', 'المسابقة', 'عشرة أسئلة على الشاشة والإجابة من الموبايل، والترتيب بيتغير قدام الفصل.'],
        ['09:05', 'الواجب', 'الواجب اتنشر للمجموعة، واللي ما سلّمش هو بس اللي بيتذكّر.'],
        ['21:00', 'في البيت', 'ولي الأمر شايف الحضور والدرجات والمصاريف — وإن ابنه طلع على منصة التتويج.'],
      ],
    },
    pa: {
      eyebrow: 'المشكلة والحل',
      h2: 'كل صداع في إدارة الدروس، وله رد جاهز',
      rows: [
        ['كشف حضور ورقي وطلاب بيدخلوا من غير تسجيل', '<b>بطاقة QR شهرية</b> لكل طالب — مسح عند الباب وحاضر فورًا؛ الكود القديم مرفوض تلقائيًا والمسرَّب يتلغي بضغطة.'],
        ['«أحمد دفع شهر مارس ولا لأ؟» — الدفتر مش عارف', '<b>حسابات حية</b> — المستحق مقابل المدفوع بيتحسب لوحده لكل خطة، وقائمة المتأخرين جاهزة دايمًا.'],
        ['تحصيل كاش ومطاردة الأهالي', '<b>دفع أونلاين</b> — الأسرة تدفع كامل المتبقي من البوابة، والإيصال يوصل للطالب وولي الأمر.'],
        ['ولي الأمر يعرف بالغياب آخر الترم', '<b>تنبيه غياب تلقائي</b> في نفس اللحظة اللي بيتسجل فيها الغياب.'],
        ['فيديو الدرس على تليجرام بالليل', '<b>مشغّل محمي</b> — لا تحميل ولا لينك يتبعت، الصلاحية بتنتهي بعد ساعات، وإيميل المشاهد نفسه علامة مائية على الفيديو.'],
        ['طلاب بيقفزوا للدروس من غير مشاهدة', '<b>أقفال الدروس</b> — الدرس التالي ما يفتحش غير بعد مشاهدة الفيديو والنجاح في الكويز.'],
        ['ليالي تصحيح — حتى المقالي', '<b>تصحيح تلقائي</b> للأسئلة الموضوعية، و<b>تقييم ذكي للمقالي</b> أمام إجابتك النموذجية، ومستني تأكيدك.'],
        ['كتابة نفس الأسئلة كل ترم', '<b>بنك أسئلة بالذكاء الاصطناعي</b> — صوّر ورقة امتحان قديمة، والأسئلة تتستخرج وتتصنّف ويتشاف المكرر منها.'],
        ['مطاردة الواجبات على واتساب', 'تسليم من البوابة مع تعليم المتأخر تلقائيًا، وتذكير بضغطة يوصل <b>للي ما سلّمش بس</b>.'],
        ['إدخال مئة طالب بالإيد', '<b>استيراد من Excel</b> بمراجعة قبل الحفظ، و<b>رابط تسجيل ذاتي</b> الطالب يملاه بنفسه.'],
        ['فصل ساكت ما بيشاركش', '<b>ساحة مثابر</b> للمسابقات المباشرة و<b>عجلة الحظ</b> لاختيار طالب عشوائي.'],
        ['طالب بيتقيّم ومحدش بيكافئه', '<b>دوري نقاط الخبرة</b> — مستويات وشارات وترتيب داخل المجموعة من أداء حقيقي في الحصة.'],
      ],
    },
    cat: {
      eyebrow: 'كل المميزات',
      h2: 'المنظومة كاملة — 15 مجالًا شغالة النهارده',
      p: 'مش خارطة طريق: كل بند تحت ده موجود ومستخدم في المنتج الحالي.',
      groups: [
        ['الحضور والباب', ['<b>بطاقات QR شهرية</b> تتجدد وحدها، وتتلغي بضغطة لو تسربت', 'بطاقات مطبوعة باسم وشعار السنتر — 8 في صفحة A4', 'مسح بالكاميرا أو قارئ USB عند الباب', 'شبكة تحضير: حاضر/غائب/متأخر/بعذر مع ملاحظات', 'تنبيه غياب تلقائي لولي الأمر عند التسجيل فقط', 'ملخص حضور لكل طالب بنسبة مئوية']],
        ['الطلاب وأولياء الأمور', ['أسماء بالعربي والإنجليزي، وصف دراسي، وهاتف وملاحظات', 'طلاب «أونلاين فقط» بقواعد وصول مختلفة', '<b>استيراد من Excel</b>: تحليل ← مراجعتك وتعديلك ← حفظ', 'تحويل تلقائي للأسماء بين العربي واللاتيني', '<b>رابط تسجيل ذاتي</b> بموافقة أو قبول فوري', 'ربط أولياء الأمور بصلة القرابة وجهة الاتصال الأساسية', 'إنشاء حسابات البوابة وإرسال البيانات على واتساب']],
        ['المواد والكورسات والمجموعات', ['مواد ← كورسات ← مجموعات بسعة وجدول', 'تسجيل جماعي لا يكرر ولا يتخطى السعة', 'الانسحاب يحفظ التاريخ ويسمح بالعودة', 'دروس على مستوى الكورس أو مجموعة بعينها']],
        ['الدروس وحماية المحتوى', ['فيديو وPDF ووورد وباوربوينت (يتحوّلوا للعرض المحمي) وصور وروابط', '<b>مشغّل محمي</b>: بلا تحميل، بلا لينك دائم، وصلاحية بالساعات', '<b>علامة مائية متحركة</b> بإيميل المشاهد نفسه', 'حد أقصى لعدد مرات المشاهدة لكل طالب', 'تتبع حقيقي للمشاهدة واستكمال من نفس النقطة', '<b>أقفال</b>: شاهد الفيديو وانجح في الكويز قبل الدرس التالي', 'قفل بالمصاريف: المواد الأحدث من فترة السداد مقفولة', 'تعليقات وتفاعلات تحت كل درس، ويمكن إغلاق النقاش']],
        ['الواجبات والامتحانات', ['واجبات بمواعيد تسليم وتعليم تلقائي للمتأخر', 'تعديل الإجابة مسموح حتى التصحيح', 'كشف تصحيح فيه <b>كل الطلاب</b> بما فيهم اللي ما سلّموش', 'بنّاء امتحانات: اختيار متعدد، صح/خطأ، إجابة قصيرة، مقالي، وصور للأسئلة', 'نافذة إتاحة ومدة ونسبة نجاح ومحاولة واحدة', 'الأسئلة تتجمّد بعد أول محاولة', 'عدّاد تنازلي وتسليم تلقائي عند انتهاء الوقت', 'تصحيح فوري للموضوعي وإعادة حساب تلقائية للمجموع', '<b>تصحيح المقالي بالذكاء الاصطناعي</b> أمام إجابتك النموذجية — اقتراح لحد ما تعتمده', 'تحليل لكل سؤال يوضح اللي الفصل ما فهمهوش']],
        ['بنك الأسئلة الذكي', ['ارفع وورد أو PDF أو <b>صورة امتحان ورقي</b>', 'قراءة ضوئية واستخراج للأسئلة والخيارات والإجابات', 'تصنيف تلقائي: مستوى، تصنيف بلوم، زمن متوقع، موضوع، وسوم', '<b>كشف المكرر</b> بالمعنى مش بالنص', 'قائمة مراجعة — مفيش سؤال يدخل البنك قبل موافقتك', 'بحث عادي وبحث بالمعنى', 'إعادة الاستخدام في الامتحانات وفي مسابقات الساحة']],
        ['ساحة مثابر — مسابقات ودوري', ['كود دخول من 6 أرقام وقائمة أسماء بتظهر لحظيًا', 'الطلاب يجاوبوا من الموبايل بأربع مربعات بلون وشكل', 'الأسئلة من امتحان أو من البنك أو <b>بتوليد ذكي</b> أو بخط إيدك', 'نقاط بالسرعة مع مكافأة السلسلة، والمتأخر مرفوض من السيرفر', 'كشف تلقائي عند انتهاء الوقت أو إجابة الجميع', 'توزيع الإجابات وشرحك ولوحة صدارة حية', 'منصة تتويج بالنهاية', '<b>نقاط خبرة</b>: مستويات و7 شارات وترتيب داخل المجموعة وسجل ألعاب', 'إشعار لولي الأمر بترتيب ابنه', 'تحليل بعد اللعبة: دقة الفصل وأصعب سؤال وأسرع إجابة']],
        ['المساعد الذكي', ['<b>مولّد امتحانات</b> ينزل مباشرة في بنّاء الامتحان', '<b>مولّد واجبات</b> كقائمة مهام جاهزة للنشر', '<b>ملخص درس</b> بنقاط رئيسية وأسئلة مراجعة', 'رسائل أولياء أمور ورؤى عن الطالب من <b>سجله الحقيقي</b>', 'مساعد محادثة ينشئ المجموعات والدروس والطلاب ويسجّلهم ويبعت الإعلانات ويسجّل المدفوعات', '<b>اسأل الذكاء الاصطناعي</b> للطالب — إجابات من <b>موادك أنت</b> مع ذكر المصدر', 'كل ناتج مسودة تعدّلها — مفيش نشر أو إرسال تلقائي', 'لغة الناتج تتبع لغة الواجهة']],
        ['الفلوس', ['خطط شهرية أو ربع سنوية أو مرة واحدة أو بالحصة', 'حالة حية: مدفوع / جزئي / متأخر تتحسب وقت ما تبص', 'تسجيل الكاش وسجل كامل للمعاملات', '<b>دفع أونلاين</b> بالمبلغ اللي السيرفر بيحدده — مش الدافع', 'إيصال تلقائي للطالب وولي الأمر بعد نجاح الدفع', 'تذكير بضغطة لكل الأسر المتأخرة', 'إيرادات يومية وشهرية: كاش مقابل أونلاين']],
        ['التواصل', ['صندوق إشعارات وجرس في الثلاث واجهات', 'إعلانات لمجموعة أو للسنتر كله', 'رسائل تلقائية: غياب، درجات، إيصالات، نتائج الساحة، تسجيل طالب جديد', 'أربع قنوات: داخل التطبيق، إيميل، <b>تليجرام</b>، و<b>واتساب</b> برقمك أنت', 'إرسال متباعد يحمي رقمك، مع تسجيل من طلب إيقاف الرسائل', '<b>محادثات مباشرة</b>: صندوق موحّد للفريق مع كل طالب وولي أمر']],
        ['بوابة الطالب', ['لوحة فيها الواجبات والامتحانات والمعدل والحضور ونقاط الخبرة', 'الدروس بالمشغّل المحمي وتسليم الواجبات', 'امتحانات بعدّاد حي، ودرجات مجمّعة', 'اسأل الذكاء الاصطناعي في مواد الكورس', 'الساحة وبطاقة الدوري والشارات', 'رسائل مع السنتر، وإشعارات، ومصاريف ودفع أونلاين', 'بطاقة QR الشهرية بتاعته']],
        ['بوابة ولي الأمر', ['كارت لكل ابن: حضور وواجبات ناقصة ومعدل وآخر الدرجات', 'المستحقات والمتأخرات والدفع أونلاين وسجل المدفوعات', '<b>بطاقة الساحة</b>: المستوى والشارات وآخر ترتيب', 'محادثة مباشرة مع السنتر وإشعارات', 'كل أب يشوف أبناءه هو بس']],
        ['أدوات داخل الفصل', ['<b>عجلة الحظ</b> لاختيار طالب عشوائي', 'وضع العرض على الشاشة، وبدون تكرار، وحاضري اليوم فقط', 'صوت ونطق للاسم، والاختيارات محفوظة لكل مجموعة', 'الساحة للمنافسة الجماعية']],
        ['التقارير والمؤشرات', ['تقرير لكل مجموعة: نسبة الحضور وإنجاز الواجبات ومتوسط الامتحانات', 'لوحة المدرس: متأخرات وواجبات ناقصة وإيرادات — أرقام حية', 'ملخص لكل طالب يجمع الحضور والدرجات والمصاريف']],
        ['الأمان والاشتراك', ['عزل كامل لبيانات كل سنتر على مستوى قاعدة البيانات', 'خمسة أدوار، وكل دور محصور في مساحته', 'دخول بتوكن قصير المدة مع تدوير، وحد لمحاولات الدخول', 'استعادة كلمة المرور بالإيميل وتسجيل محاولات الدخول الفاشلة', 'اشتراك شهري للسنتر مع شهر تجريبي وفترة سماح وتنبيه قبل الانتهاء', 'واجهة كاملة بالعربي والإنجليزي مع RTL، ووضع فاتح وداكن']],
      ],
    },
    portals: {
      eyebrow: 'ثلاث واجهات',
      h2: 'كل واحد بيشوف اللي يخصه — وبس',
      list: [
        ['المدرس والسنتر', 'لوحة التحكم', ['الطلاب وأولياء الأمور والمجموعات', 'الدروس والمحتوى المحمي', 'الحضور والمسح عند الباب', 'الواجبات والامتحانات وبنك الأسئلة', 'الساحة وعجلة الحظ', 'المصاريف والإيرادات والتقارير', 'الإعلانات والمحادثات', 'المساعد الذكي وقاعدة المعرفة']],
        ['الطالب', 'بوابة الطالب', ['دروسه بالمشغّل المحمي', 'واجباته وامتحاناته ودرجاته', 'الساحة ونقاط الخبرة والشارات', 'اسأل الذكاء الاصطناعي في مواده', 'بطاقة QR والمصاريف والدفع', 'رسائل مع السنتر']],
        ['ولي الأمر', 'بوابة الأسرة', ['حضور كل ابن ومعدله', 'الواجبات الناقصة وآخر الدرجات', 'بطاقة الساحة وترتيب ابنه', 'المصاريف والدفع أونلاين', 'تنبيهات فورية ورسائل مع المدرس']],
      ],
    },
    why: {
      eyebrow: 'ليه مثابر',
      h2: 'الفروق اللي بتتحس من أول أسبوع',
      items: [
        ['حماية محتوى مفيش زيها محليًا', 'صلاحية مشاهدة لكل مشاهد بمفرده تنتهي بالساعات، وعلامة مائية شخصية. المنافس بيديك لينك تحميل ويتمنى الخير.'],
        ['المسابقة جوه النظام', 'مش حساب منفصل بكشف طلاب تاني: الأسئلة من امتحاناتك وبنكك، والنتيجة بتترصد في سجل الطالب.'],
        ['تحفيز بيفضل بعد الحصة', 'دوري نقاط خبرة بمستويات وشارات، محسوب من أداء حقيقي، الطالب بيتابعه بين الحصص.'],
        ['ولي الأمر ميزة مش إضافة', 'بوابة حقيقية وتنبيه غياب فوري — والنظام الوحيد اللي بيبعت الأخبار الحلوة كمان.'],
        ['ذكاء اصطناعي على أرض الواقع', 'الرسائل والرؤى من سجل الطالب الفعلي، وإجابات الطلاب من موادك أنت مع ذكر المصدر.'],
        ['بنك أسئلة بيبني نفسه', 'من الورق اللي عندك — حتى الصور الممسوحة — مع كشف المكرر.'],
        ['مساعد بينفّذ مش بيشرح', 'ينشئ المجموعة ويسجّل الطلاب ويجهّز الامتحان بدل ما يقول لك اضغط فين.'],
        ['عربي حقيقي', 'RTL كامل لحد رسائل التحقق من البيانات، مش قائمة نص مترجمة.'],
        ['تسعير ما يعاقبكش على النمو', 'اشتراك شهري واحد للسنتر مع شهر تجريبي — مفيش رسوم لكل طالب تاكل هامشك.'],
      ],
    },
    faq: {
      eyebrow: 'أسئلة بتتسأل قبل الاشتراك',
      h2: 'الاعتراضات المشروعة، بإجابات صريحة',
      items: [
        ['طب مش الطالب ممكن يصوّر الشاشة؟', 'التسجيل مفيش منتج ويب يمنعه — ولا حتى المنصات الكبيرة. بس في مثابر كل إطار عليه إيميل الطالب نفسه، فأي تسريب معروف مصدره، ومفيش ملف يتحمّل ولا لينك يتبعت، وده طريق أغلب التسريب فعليًا.'],
        ['أولياء الأمور والطلاب مش فاهمين تكنولوجيا', 'كل بوابة شاشة واحدة بالعربي، مصممة للموبايل. والدخول للمسابقة كود من 6 أرقام. اللي بيستخدم واتساب هيستخدم ده.'],
        ['لو النت وقع في السنتر؟', 'الحضور يتسجل بعدين من شبكة التحضير، ومفيش حاجة بتضيع.'],
        ['بياناتي هتتخلط ببيانات سناتر تانية؟', 'لأ. العزل مفروض في طبقة البيانات نفسها؛ بيانات سنترك مش موجودة أصلًا لأي حد بره.'],
        ['أنا عندي جروب واتساب وكفاية', 'خليه. مثابر بيبعت <b>عن طريق</b> واتساب كمان — بس كمان عارف مين فتح الدرس ومين سلّم ومين دفع ومين غاب.'],
        ['لازم أستخدم الذكاء الاصطناعي؟', 'لأ. كل ناتج ذكي مسودة تعدّلها، وكل خاصية شغالة من غيره: اكتب أسئلتك، وابعت رسايلك، وصحّح مقاليك بنفسك.'],
        ['التحويل هياخد مني أسبوع', 'استورد كشفك من Excel بخطوة مراجعة، أو ابعت رابط التسجيل الذاتي وخلي الطلاب يدخلوا بياناتهم.'],
        ['البداية مكلفة؟', 'إنشاء الحساب مجاني، وبعد الموافقة يبدأ شهر تجريبي مجاني، ثم اشتراك شهري واحد للسنتر مهما زاد عدد الطلاب.'],
      ],
    },
    close: { h2: 'خلي أول حصة الأسبوع الجاي على مثابر', p: 'أنشئ سنترك في دقيقتين. بعد الموافقة يبدأ شهرك التجريبي — من مسح البطاقة لحد منصة التتويج.', cta: 'أنشئ سنترك الآن', demo: 'أو احجز عرضًا على واتساب' },
    footer: ['مثابر — نظام تشغيل المدرس الخصوصي والسنتر', 'عندك حساب؟ سجّل الدخول من الأعلى'],
  },

  en: {
    other: 'العربية',
    themeToggle: 'Toggle light / dark theme',
    nav: { signIn: 'Sign in', create: 'Create your center', demo: 'Book a demo on WhatsApp' },
    hero: {
      eyebrow: 'For private teachers & education centers',
      h1: 'Run your classes. Not your paperwork.',
      sub: 'Attendance, fees, homework, exams, protected lesson videos, parent communication, an AI assistant and live classroom games — one bilingual system.',
      cta1: 'Create your center — first month free', cta2: 'See every feature',
      note: 'Creating the account is free and the trial starts on approval · one monthly fee for the whole center, however many students you add.',
      live: 'Live now · Arena', codeLabel: 'Join code',
      qindex: 'Question 2 of 10', qmeta: '18 in the room · 12 answered',
      q: 'Which of these is a vector quantity?',
      opts: ['Velocity', 'Mass', 'Temperature', 'Energy'],
      phoneTop: ['Youssef', '1,240'], phoneLabel: 'Tap your answer',
    },
    day: {
      eyebrow: 'One day at the center',
      h2: 'From the door to the dinner table, recorded as it happens',
      p: 'Not separate modules: the same student and the same data travel with you from the moment they walk in to the message their parents read that night.',
      steps: [
        ['07:58', 'At the door', 'The student scans the monthly QR pass — present. The absent one\'s parent has already been notified, with no extra step from you.'],
        ['08:10', 'In the lesson', 'Yesterday\'s video is watched and its quiz passed, so today\'s lesson is open — and the rest stay locked.'],
        ['08:45', 'The game', 'Ten questions on the projector, answered on phones, and the leaderboard moves in front of the whole class.'],
        ['09:05', 'The homework', 'Published to the group; the only students reminded are the ones who haven\'t submitted.'],
        ['21:00', 'At home', 'Parents see attendance, grades and fees — and that their child made the podium today.'],
      ],
    },
    pa: {
      eyebrow: 'Problem / answer',
      h2: 'Every headache of running lessons, already answered',
      rows: [
        ['Paper attendance, students slipping in unregistered', '<b>Monthly QR pass</b> per student — scan at the door, present instantly; last month\'s code is refused and a leaked one dies in a click.'],
        ['"Did Ahmed pay for March?" — the notebook doesn\'t know', '<b>Live payment engine</b> — expected versus paid computed per plan, with an overdue list that is never stale.'],
        ['Collecting cash and chasing families', '<b>Online payment</b> — the family pays the full outstanding balance from the portal, and a receipt reaches the student and the parents.'],
        ['Parents find out about absences at the end of term', '<b>Automatic absence alerts</b> the moment a student is marked absent.'],
        ['Lesson videos on Telegram by midnight', '<b>Protected player</b> — no download, no shareable URL, passes expire in hours, and the viewer\'s own email is watermarked over the video.'],
        ['Students skipping ahead without watching', '<b>Lesson gates</b> — the next lesson unlocks only after the videos are watched and the quiz is passed.'],
        ['Nights spent marking — essays included', '<b>Auto-graded</b> objective questions plus <b>AI essay marking</b> against your own model answer, waiting for your confirmation.'],
        ['Typing the same questions every term', '<b>AI question bank</b> — photograph an old paper and the questions are extracted, classified and de-duplicated.'],
        ['Chasing homework on WhatsApp', 'Portal submissions with automatic late flags, and one-click reminders that reach <b>only the non-submitters</b>.'],
        ['Entering a hundred students by hand', '<b>Excel import</b> with a review step, and a <b>self-signup link</b> students fill in themselves.'],
        ['A quiet class that answers nothing', '<b>Muthabr Arena</b> for live games and the <b>Wheel of Fate</b> random picker.'],
        ['Students who only feel graded, never rewarded', '<b>XP league</b> — levels, badges and a group ranking built from real classroom performance.'],
      ],
    },
    cat: {
      eyebrow: 'Every feature',
      h2: 'The whole system — 15 areas, all shipped',
      p: 'Not a roadmap: every line below is in the product today.',
      groups: [
        ['Attendance & the door', ['<b>Monthly QR passes</b> that renew themselves and can be revoked in a click', 'Printable cards with your center name and logo, 8 per A4 page', 'Camera or USB scanner check-in at the door', 'Roster grid: present / absent / late / excused, with notes', 'Automatic absence alerts, sent only on the transition', 'Per-student attendance rate and history']],
        ['Students & parents', ['Arabic and English names, grade level, phone, notes', '<b>Online-only students</b> with their own access rules', '<b>Excel import</b>: parse → your review and edits → commit', 'AI transliteration fills the missing Arabic or Latin name', '<b>Self-signup links</b> with an approval queue or instant join', 'Parent links with relationship type and primary contact', 'Portal accounts created in a click, credentials sent over WhatsApp']],
        ['Subjects, courses & groups', ['Subjects → courses → groups with capacity and schedule', 'Bulk enrollment that never duplicates or overfills', 'Dropping a student preserves history and allows a return', 'Lessons targeted course-wide or at one group']],
        ['Lessons & content protection', ['Video, PDF, Word and PowerPoint (converted for the protected viewer), images and links', '<b>Protected player</b>: no download, no permanent URL, passes expire in hours', '<b>Moving watermark</b> carrying the viewer\'s own email', 'A cap on viewing sittings per student per video', 'Real watch coverage and resume where they stopped', '<b>Gates</b>: watch the video and pass the quiz before the next lesson', 'Payment gate: material newer than the paid-through date stays locked', 'Comments and reactions under each lesson, closable by staff']],
        ['Homework & exams', ['Assignments with due dates and automatic late flags', 'Students may revise until you grade', 'Grading roster with <b>every student</b>, including non-submitters', 'Exam builder: MCQ, true/false, short answer, essay, with images', 'Availability window, duration, pass mark, one attempt', 'Questions freeze once the first student attempts', 'Live countdown with auto-submit at the deadline', 'Instant objective grading and automatic total recompute', '<b>AI essay grading</b> against your model answer — a suggestion until you confirm', 'Per-question analytics showing what the class missed']],
        ['AI question bank', ['Upload Word, PDF, text, or a <b>photo of a paper exam</b>', 'OCR and extraction of questions, choices and answers', 'Auto-classification: difficulty, Bloom level, time, topic, tags', '<b>Duplicate detection</b> by meaning, not by string match', 'Review queue — nothing enters the bank without your approval', 'Keyword and semantic search', 'Reuse in exams and in Arena games']],
        ['Muthabr Arena — games & league', ['Six-digit join code and a roster that fills in live', 'Students answer on their phones with four colour/shape tiles', 'Questions from an exam, the bank, an <b>AI prompt</b>, or typed by hand', 'Speed scoring with a streak bonus; late answers refused by the server', 'Auto-reveal at time-up or when everyone has answered', 'Answer distribution, your explanation, live leaderboard', 'Confetti podium at the end', '<b>XP league</b>: levels, 7 badges, group ranking, game history', 'A notification home with the child\'s placing', 'Post-game analytics: class accuracy, hardest question, fastest answer']],
        ['The AI assistant', ['<b>Exam generator</b> landing straight in the exam builder', '<b>Homework generator</b> as a task list ready to publish', '<b>Lesson summaries</b> with key points and revision questions', 'Parent messages and student insights from the <b>real record</b>', 'A conversational assistant that creates groups, lessons and students, enrolls them, sends announcements and records payments', '<b>Ask-AI for students</b> — answers from <b>your materials</b>, with sources', 'Everything is a draft: nothing auto-publishes, nothing auto-sends', 'Output language follows the interface']],
        ['Money', ['Monthly, quarterly, one-time or per-session plans', 'Live paid / partial / unpaid, computed every time you look', 'Cash recording with a full transaction history', '<b>Online checkout</b> for an amount the server sets, never the payer', 'Automatic receipt to the student and the parents', 'One-click reminders to every overdue family', 'Daily and monthly revenue: cash versus online']],
        ['Communication', ['Notification inbox and bell in all three areas', 'Announcements to one group or the whole center', 'Automatic: absences, grades, receipts, Arena results, new signups', 'Four channels: in-app, email, <b>Telegram</b>, and <b>WhatsApp</b> on your own number', 'Deliberate pacing to protect that number, with opt-out tracking', '<b>Direct messaging</b>: a shared staff inbox with every student and parent']],
        ['The student portal', ['Dashboard: homework, exams, average, attendance and XP', 'Lessons in the protected player, homework submission', 'Exams with a live countdown, and combined grades', 'Ask AI over the course materials', 'Arena, league card and badges', 'Messages, notifications, fees and online payment', 'Their own monthly QR pass']],
        ['The family portal', ['A card per child: attendance, missing homework, average, latest grades', 'Dues, overdue count, online payment and payment history', '<b>Arena league card</b>: level, badges and last placing', 'Direct messaging with the center, and notifications', 'Each parent sees only their own children']],
        ['Classroom tools', ['<b>Wheel of Fate</b> random student picker', 'Projector mode, no-repeats mode, today\'s-attendees filter', 'Sound and spoken names, remembered per group', 'Arena for whole-class competition']],
        ['Reports & insight', ['Per-group reports: attendance rate, homework completion, exam average', 'Teacher dashboard with live overdue, missing-homework and revenue figures', 'Per-student summary of attendance, grades and payment status']],
        ['Security & subscription', ['Each center sealed off in the data layer itself', 'Five roles, each confined to its own area', 'Short-lived tokens with rotation, and brute-force rate limiting', 'Password reset by email and audit logging of failed logins', 'Monthly per-center subscription with a free trial, grace period and expiry banner', 'Full Arabic and English with RTL, in light and dark']],
      ],
    },
    portals: {
      eyebrow: 'Three front doors',
      h2: 'Everyone sees what is theirs — and nothing else',
      list: [
        ['Teacher & center', 'The console', ['Students, parents and groups', 'Lessons and protected content', 'Attendance and door check-in', 'Homework, exams and the question bank', 'Arena and the Wheel of Fate', 'Fees, revenue and reports', 'Announcements and messaging', 'AI assistant and knowledge base']],
        ['Student', 'Student portal', ['Their lessons in the protected player', 'Homework, exams and grades', 'Arena, XP and badges', 'Ask AI over their course materials', 'QR pass, fees and payment', 'Messages with the center']],
        ['Parent', 'Family portal', ['Each child\'s attendance and average', 'Missing homework and latest grades', 'Their Arena league card and placing', 'Fees and online payment', 'Instant alerts and messaging with the teacher']],
      ],
    },
    why: {
      eyebrow: 'Why Muthabr',
      h2: 'The differences you feel in the first week',
      items: [
        ['Content protection nobody local offers', 'Per-viewer streaming passes that expire in hours, plus a personal watermark. Competitors give a download link and hope.'],
        ['The game mode is inside the system', 'Not a separate account with a separate roster: questions come from your exams and your bank, and results land in the student\'s record.'],
        ['Motivation that outlasts the lesson', 'An XP league with levels and badges, computed from real classroom performance, that students check between classes.'],
        ['Parents as a feature, not an afterthought', 'A real family portal and instant absence alerts — and the only system that also sends the good news home.'],
        ['AI grounded in your reality', 'Messages and insights from the student\'s actual record; student answers drawn strictly from your uploaded materials, with sources.'],
        ['A question bank that builds itself', 'From the papers you already have, scans included, with duplicate detection.'],
        ['An assistant that does the work', 'It creates the group, enrolls the students and drafts the exam, instead of explaining where to click.'],
        ['Genuinely Arabic', 'Full RTL down to the validation messages, not a half-translated menu.'],
        ['Pricing that doesn\'t punish growth', 'One monthly fee per center with a free trial — no per-student charges eating your margin.'],
      ],
    },
    faq: {
      eyebrow: 'Asked before every subscription',
      h2: 'Fair objections, answered plainly',
      items: [
        ['Can\'t students just screen-record?', 'No web product can block recording — that includes the big platforms. But in Muthabr every frame carries the student\'s own email, so a leak is traceable, and there is no file to download and no link to forward, which is how most piracy actually happens.'],
        ['My parents and students aren\'t technical.', 'Each portal is one screen, in Arabic, designed for phones. Joining a game is a six-digit code. If they can use WhatsApp, they can use this.'],
        ['What if the internet is down at the center?', 'Attendance can be entered on the roster grid afterwards, and nothing is lost.'],
        ['Is my data mixed with other centers\'?', 'No. Isolation is enforced in the data layer itself; your center\'s data is invisible to anyone outside it.'],
        ['I already have a WhatsApp group.', 'Keep it. Muthabr sends <b>through</b> WhatsApp too — it just also knows who opened the lesson, who submitted, who paid and who was absent.'],
        ['Do I have to use the AI?', 'No. Every AI output is a draft you edit, and every feature works without it: type your own questions, write your own messages, mark your own essays.'],
        ['Switching will cost me a week.', 'Import your roster from Excel with a review step, or share a self-signup link and let students enter themselves.'],
        ['Is it expensive to start?', 'Creating the account is free; once approved, a free trial month starts, then one monthly fee for the whole center however many students you add.'],
      ],
    },
    close: { h2: 'Make next week\'s first class run on Muthabr', p: 'Create your center in two minutes. Once approved, your trial month starts — from the scan at the door to the podium.', cta: 'Create your center now', demo: 'or book a demo on WhatsApp' },
    footer: ['Muthabr — the operating system for private teachers and centers', 'Already have an account? Sign in at the top'],
  },
};
