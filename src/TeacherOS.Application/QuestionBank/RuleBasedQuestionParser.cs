using System.Text;
using System.Text.RegularExpressions;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

/// <summary>
/// Reads questions out of document text by their layout alone — numbering, option letters, blanks,
/// true/false brackets, section instructions, and answer keys, in Arabic and English. No model, no
/// key, no network: it is the extractor when no AI provider is configured, and the safety net for
/// any part of a document the AI could not process. It never guesses an answer: a question whose
/// answer is not in the document comes back without one, for the teacher to fill in at review.
/// </summary>
public static class RuleBasedQuestionParser
{
    public const string ModelName = "built-in";

    private const RegexOptions Rx = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // --- What a question start looks like ---

    /// <summary>"1." "1)" "(1)" "1-" "1/" and the flipped "-1" / ".1" / "1(" that right-to-left PDFs yield.</summary>
    private static readonly Regex Numbered = new(
        @"^(?:[(\[)\]]\s*(?<n>\d{1,3})\s*[)\](\[]\s*[-–:.]?|[-–.]\s*(?<n>\d{1,3})(?=\s)|(?<n>\d{1,3})\s*(?:[)\](\[]\s*[-–:.]?|[-–:/]|\.(?!\d)))\s*(?<rest>.*)$", Rx);

    /// <summary>"Q3", "Question 3:", "س3:", "السؤال 3".</summary>
    private static readonly Regex Prefixed = new(
        @"^(?:q(?:uestion)?|(?:ال)?سؤال|س)\s*[.:]?\s*[(\[]?\s*(?<n>\d{1,3})\s*[)\]]?\s*[-–:.)/]*\s*(?<rest>.*)$", Rx);

    private static readonly string[] OrdinalWords =
        ["الأول", "الثاني", "الثالث", "الرابع", "الخامس", "السادس", "السابع", "الثامن", "التاسع", "العاشر"];

    /// <summary>"السؤال الأول:" — sometimes a question, more often the title of a section.</summary>
    private static readonly Regex Ordinal = new(
        $@"^السؤال\s+(?<o>{string.Join('|', OrdinalWords).Replace("الأول", "ال[أا]ول")})\s*[-–:.)]*\s*(?<rest>.*)$", Rx);

    private static readonly Regex SectionTitle = new(
        @"^(?:(?:section|part|group)\s+(?:\d{1,2}|[a-z]|[ivx]{1,4}|one|two|three|four|five)\b|(?:القسم|الجزء|المجموعة)\s+(?:ال[أا]ولى?|الثانية?|الثالثة?|الرابعة?|الخامسة?|\d{1,2})(?!\p{L}))", Rx);

    /// <summary>An instruction that introduces a group of questions rather than asking one.</summary>
    private static readonly Regex Instruction = new(
        @"^(?:[(\[]?[a-zأ-ي][)\]]\s*)?(?:" +
        @"(?:choose|select|circle|tick|pick|mark|underline)\b.*\b(?:answers?|options?|correct|best)\b|multiple[- ]choice\b" +
        @"|(?:state|write|say|mark|decide|put|indicate)\b.*(?:\btrue\b|[✓✔√])|true\s*(?:or|/|and)\s*false\b" +
        @"|(?:complete|fill\s+in|answer|match|arrange|define|explain|compare|solve|calculate)\s+(?:the\s+)?(?:following|blanks?|questions?|sentences?|spaces?|each|all|these|columns?|missing)\b" +
        @"|give\s+(?:a\s+)?reasons?\b" +
        @"|(?:اختر|اختار|تخير)\s+(?:من|ال|رمز)|(?:ضع|ضعي)\s+(?:علامة|دائرة|خط)|(?:صح|صواب)\s+(?:أم|ام|أو|او)\s+خط[أا]" +
        @"|[أا]كمل\s+(?:ما|ال|العبارات)|[أا]جب\s+(?:عن|عما|على)|(?:علل|عرف|اذكر|أذكر|فسر|اشرح|احسب)\s+(?:لما|ما|كلا|كل|ال\p{L}+\s+ال[آا]تية)" +
        @"|قارن\s+بين\s+كل|صوب\s+ما|صل\s+(?:من|بين|ال)|رتب\s+(?:ما|ال)|اكتب\s+(?:المصطلح|المفهوم|ما)|ما\s+المقصود\s+بكل|بم\s+تفسر\s*:?$|أسئلة\s+(?:الاختيار|الصواب|المقال)" +
        @")", Rx);

    // --- Options, answers, marks ---

    /// <summary>Option letter sets, tried in turn. A run of letters must follow one set in order.</summary>
    private static readonly string[] Alphabets = ["abcdefgh", "أبجدهوزح", "أبتثجحخد"];

    private static readonly Regex PunctuatedLabel = new(
        @"(?<![\p{L}\p{N}])(?<star>\*\s*)?(?:[(\[)\]]\s*(?<l>[a-hأ-ي])(?:هـ|ـ)?\s*[)\](\[]\s*[-–.:]?|(?<l>[a-hأ-ي])ـ?\s*(?:[)\](\[]\s*[-–.:]?|[-–/ـ]|\.(?!\p{L}\.)))\s*", Rx);

    private static readonly Regex BareLabel = new(@"(?<!\S)(?<l>[A-Hأ-ي])ـ?(?!\S)\s*");

    private static readonly Regex BulletOption = new(@"^(?<b>[•○◦▪□☐☑☒●*\-–])\s*(?<text>\S.*)$");

    private const string AnswerWords =
        @"(?:the\s+)?(?:correct\s+|model\s+)?ans(?:wer)?|(?:ال)?(?:[إا]جابة|جواب|حل)(?:\s+(?:ال)?(?:صحيحة|صحيح|نموذجية|نموذجي))?(?:\s+(?:هي|هو))?";

    private static readonly Regex AnswerLine = new($@"^[(\[]?\s*(?:{AnswerWords})\s*[:=\-–]\s*(?<a>.*?)\s*[)\]]?$", Rx);
    private static readonly Regex BracketedAnswer = new($@"[(\[]\s*(?:{AnswerWords})\s*[:=\-–]\s*(?<a>[^)\]]+)[)\]]", Rx);
    private static readonly Regex TrailingAnswer = new($@"\s(?:{AnswerWords})\s*:\s*(?<a>\S.*)$", Rx);
    private static readonly Regex ExplanationLine = new(@"^(?:explanation|rationale|التفسير|الشرح|التعليل|التوضيح)\s*[:\-–]\s*(?<e>.*)$", Rx);

    private static readonly Regex MarksNote = new(
        @"[(\[]\s*(?:(?<n>\d{1,3}(?:\.\d+)?)\s*(?:marks?|points?|pts?|درجات|درجة|علامات|علامة|نقاط|نقطة)|(?<two>درجتان|درجتين|علامتان|علامتين)|(?<one>درجة(?:\s+واحدة)?|one\s+mark))\s*[)\]]", Rx);

    private static readonly Regex Blank = new(@"_{3,}|\.{4,}|…{2,}|(?:\.\s){4,}|-{5,}");
    private static readonly Regex OnlyBlank = new(@"^[\s_.…\-–]+$");
    private static readonly Regex TrueFalseBracket = new(
        @"[(\[]\s*(?<v>✓|✔|√|✗|✘|×|x|t|f|true|false|صح|خط[أا]|صواب|غلط)?\s*[)\]]\s*[.:]?$", Rx);
    private static readonly Regex LeadingTrueFalseBracket = new(
        @"^[(\[]\s*(?<v>✓|✔|√|✗|✘|×|x|true|false|صح|خط[أا]|صواب|غلط)?\s*[)\]]\s*", Rx);
    private static readonly Regex TrueWord = new(@"^[(\[]?\s*(?:true|t|yes|صحيحة|صحيح|صح|صواب|✓|✔|√)(?![\p{L}\p{N}])\s*[)\]]?\s*[-–.:،,]*\s*(?<rest>.*)$", Rx);
    private static readonly Regex FalseWord = new(@"^[(\[]?\s*(?:false|f|no|خاطئة|خاطئ|خط[أا]|غلط|✗|✘|×|x)(?![\p{L}\p{N}])\s*[)\]]?\s*[-–.:،,]*\s*(?<rest>.*)$", Rx);

    private static readonly Regex TrueFalsePrompt = new(@"\btrue\s*(?:or|/)\s*false\b|(?:صح|صواب)\s*(?:أم|ام|أو|او|/)\s*خط[أا]", Rx);
    private static readonly Regex LeadingTrueFalsePrompt = new(@"^(?:true\s*(?:or|/)\s*false|(?:صح|صواب)\s*(?:أم|ام|أو|او|/)\s*خط[أا])\s*[:؟?.\-–]+\s*(?=\S)", Rx);
    private static readonly Regex TrailingTrueFalsePrompt = new(@"\s*[-–,،(]*\s*(?:true\s*(?:or|/)\s*false|(?:صح|صواب)\s*(?:أم|ام|أو|او|/)\s*خط[أا])\s*[)؟?.]*$", Rx);
    private static readonly Regex EssayVerb = new(
        @"^(?:explain|discuss|describe|compare|justify|analy[sz]e|evaluate\s+the|why|how\s+(?:does|do|did|would|can)|give\s+reasons?|write\s+(?:an?\s+)?(?:essay|paragraph|short)|اشرح|ناقش|علل|قارن|وضح|فسر|بم\s+تفسر|لماذا|برهن|[أا]ثبت|دلل|صف|اكتب\s+(?:مقال|فقرة|موضوع))(?![\p{L}])", Rx);
    private static readonly Regex ShortVerb = new(
        @"^(?:define|list|name|state|mention|identify|what|who|when|where|which|give|write|draw|عرف|اذكر|أذكر|عدد|سم|ما|من|متى|أين|اين|كم|أي|اي|هل|اكتب|ارسم|استخرج|حدد)(?![\p{L}])", Rx);
    private static readonly Regex MathVerb = new(
        @"^(?:calculate|solve|simplify|factori[sz]e|compute|find\s+the\s+(?:value|sum|area|volume)|احسب|[أا]وجد|حل\s+المعادلة|بسط|حلل\s+المقدار)(?![\p{L}])", Rx);
    private static readonly Regex OrderingPrompt = new(@"^(?:arrange|order|put\b.*\border\b|رتب)(?![\p{L}])", Rx);
    private static readonly Regex MatchingPrompt = new(@"^(?:match|صل)(?![\p{L}])", Rx);

    private static readonly Regex KeyHeading = new(
        @"^(?:answer\s*key|(?:model\s+|correct\s+)?answers|(?:مفتاح|نموذج)\s+(?:ال)?[إا]جاب(?:ة|ات)|(?:ال)?[إا]جابات(?:\s+(?:ال)?(?:صحيحة|نموذجية))?|الحلول)(?![\p{L}])", Rx);

    private const string KeyMark = @"[a-h]|[أ-ي]|true|false|t|f|صح|خط[أا]|صواب|✓|✔|✗|✘|×";
    private static readonly Regex KeyPair = new($@"(?<![\p{{L}}\p{{N}}])(?<n>\d{{1,3}})\s*[-–.):(=]*\s*[(\[]?(?<a>{KeyMark})[)\]]?(?![\p{{L}}\p{{N}}])", Rx);
    private static readonly Regex KeyNumber = new(@"(?<!\S)[(\[]?(?<n>\d{1,3})\s*[-–.):]+\s*(?=\S)", Rx);
    private static readonly Regex KeyEntry = new(@"^[(\[]?(?<n>\d{1,3})(?<sep>\s*[-–.):(=]+\s*|\s+|$)(?<a>.*)$", Rx);

    private static readonly Regex PageFooter = new(@"^(?:\d{1,3}\s*/\s*\d{1,3}|[-–]\s*\d{1,3}\s*[-–]|(?:page|صفحة)\s*\d{1,3}(?:\s*(?:of|من|/)\s*\d{1,3})?)$", Rx);
    private static readonly Regex ImageMarker = new(@"\[IMAGE:(\d+)\]");
    private static readonly Regex StrayLabels = new(@"^(?:[A-Hأ-ي]\s*){1,4}$");
    private static readonly Regex Invisible = new(@"[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]");
    private static readonly Regex Spaces = new(@"\s+");
    private const string CorrectMarks = "✓✔✅☑";

    // Patterns here scan a line more than once, so an endless line (a corrupt or hostile file) is
    // cut up, and a run of thousands of "a) a) a)" is not searched to its end.
    private const int MaxLineLength = 4000;
    private const int MaxOptionLabels = 200;

    private enum Context { None, Mcq, TrueFalse, FillBlank, ShortAnswer, Essay, Ordering, Matching }

    /// <summary>One line where a question begins. Section counts how often numbering restarted.</summary>
    private sealed record Start(int Line, int? Number, string Rest, bool IsOrdinal);

    /// <summary>One answer-key entry, matched to a question by number (and section when numbering restarts).</summary>
    internal sealed record KeyAnswer(int Section, int Number, string Text);

    /// <summary>A stretch of document holding at most one numbered question, for chunking.</summary>
    internal sealed record Block(string Text, int Section, int? Number);

    /// <summary>Extracts every question the layout reveals; empty when there is none.</summary>
    public static IReadOnlyList<ExtractedQuestionDto> Parse(string text)
    {
        var (lines, key) = SplitAnswerKey(text);
        var starts = FindStarts(lines);
        var isNumbered = starts.Count > 0;
        if (!isNumbered) starts = FindUnnumberedStarts(lines);

        var longestLine = lines.Count == 0 ? 0 : lines.Max(l => l.Length);
        var parsed = new List<(ExtractedQuestionDto Question, string[] Labels, int? Number, int Section)>();
        var context = Context.None;
        int section = 0, lastNumber = 0;
        var pendingImages = new List<int>();

        // Everything above the first question can still set the section type or hold its figure.
        foreach (var line in lines.Take(starts.Count > 0 ? starts[0].Line : 0))
        {
            if (IsHeading(line)) context = ContextOf(line, context);
            pendingImages.Clear();
            pendingImages.AddRange(MarkersIn(line));
        }

        for (var i = 0; i < starts.Count; i++)
        {
            var start = starts[i];
            var end = i + 1 < starts.Count ? starts[i + 1].Line : lines.Count;
            var block = new List<string> { start.Rest };
            var next = context;
            for (var l = start.Line + 1; l < end; l++)
            {
                if (IsHeading(lines[l])) { next = ContextOf(lines[l], next); break; }
                block.Add(lines[l]);
            }

            // "السؤال الأول: اختر الإجابة الصحيحة" / "1. Complete the following:" followed by a list
            // that restarts at 1 titles that list; it is not a question itself.
            var introducesList = i + 1 < starts.Count && starts[i + 1].Number == 1 && (start.IsOrdinal || start.Number != null);
            if (introducesList && IsInstructionOnly(block))
            {
                context = ContextOf(string.Join(' ', block), Context.None);
                continue;
            }
            if (start.IsOrdinal) context = Context.None; // a question in its own right, not part of the list above

            if (start.Number is { } number)
            {
                if (number <= lastNumber) section++;
                lastNumber = number;
            }

            if (Build(block, context, longestLine, isNumbered, pendingImages) is var (question, labels))
                parsed.Add((question, labels, start.Number, section));
            context = next;
        }

        return parsed.Select(p => FindAnswer(key, parsed.Count(o => o.Number == p.Number), p.Section, p.Number) is { } answer
            ? ApplyAnswer(p.Question, p.Labels, answer, overwrite: false)
            : p.Question).ToList();
    }

    /// <summary>The document without its answer key, cut where questions begin, plus the key itself:
    /// lets the AI path keep each question whole and send its answer along with it.</summary>
    internal static (IReadOnlyList<Block> Blocks, IReadOnlyList<KeyAnswer> Key) Segment(string text)
    {
        var (lines, key) = SplitAnswerKey(text, clean: false);
        var starts = FindStarts(lines.Select(Clean).ToList()).ToDictionary(s => s.Line);
        var blocks = new List<Block>();
        var current = new StringBuilder();
        int section = 0, lastNumber = 0;
        int? number = null;
        var previousWasHeading = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var heading = IsHeading(Clean(lines[i]));
            // A section title stays glued to the first question below it.
            if ((starts.ContainsKey(i) || heading) && !previousWasHeading && current.Length > 0)
            {
                blocks.Add(new Block(current.ToString(), section, number));
                current.Clear();
                number = null;
            }
            if (starts.TryGetValue(i, out var start) && start.Number is { } n)
            {
                if (n <= lastNumber) section++;
                lastNumber = n;
                number = n;
            }
            previousWasHeading = heading;
            current.Append(lines[i]).Append('\n');
        }
        if (current.Length > 0) blocks.Add(new Block(current.ToString(), section, number));
        return (blocks, key);
    }

    /// <summary>The key's answer for a question: by section when numbering restarts in both the
    /// questions and the key, by number alone when that is unambiguous, otherwise none.</summary>
    internal static string? FindAnswer(IReadOnlyList<KeyAnswer> key, int questionsWithNumber, int section, int? number)
    {
        if (number is null || key.Count == 0) return null;
        var matches = key.Where(k => k.Number == number).ToList();
        if (matches.Count == 1 && questionsWithNumber == 1) return matches[0].Text;
        return key.Max(k => k.Section) > 0 ? matches.FirstOrDefault(k => k.Section == section)?.Text : null;
    }

    // --- Lines ---

    private static string Clean(string line)
    {
        var builder = new StringBuilder(line.Length);
        foreach (var c in Invisible.Replace(line, string.Empty))
            builder.Append(c switch
            {
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                _ => c,
            });
        return Spaces.Replace(builder.ToString(), " ").Trim();
    }

    private static (List<string> Lines, List<KeyAnswer> Key) SplitAnswerKey(string text, bool clean = true)
    {
        var raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .SelectMany(l => l.Length <= MaxLineLength ? [l] : l.Chunk(MaxLineLength).Select(c => new string(c)))
            .Where(l => !PageFooter.IsMatch(Clean(l))).ToList();
        var lines = raw.Select(Clean).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!KeyHeading.IsMatch(lines[i]) || lines[i].Split(' ').Length > 8) continue;
            var body = lines.Skip(i + 1).ToList();
            var colon = lines[i].IndexOf(':');
            if (colon >= 0) body.Insert(0, lines[i][(colon + 1)..].Trim());
            // A worked-solutions copy of the paper repeats the options; that is not a compact key.
            if (body.Any(l => FindOptions([l], PunctuatedLabel, 3) is not null)) continue;
            var key = ParseKey(body);
            if (key.Count > 0) return ((clean ? lines : raw).Take(i).ToList(), key);
        }
        return (clean ? lines : raw, []);
    }

    private static List<KeyAnswer> ParseKey(List<string> lines)
    {
        var entries = new List<KeyAnswer>();
        int section = 0, last = 0;
        var open = false; // whether a plain line continues the entry above it
        foreach (var line in lines.Where(l => l.Length > 0))
        {
            if (Ordinal.IsMatch(line) || (IsHeading(line) && !char.IsDigit(line[0]))) { open = false; continue; }

            var pairs = KeyPair.Matches(line);
            var leftover = KeyPair.Replace(line, string.Empty).Count(char.IsLetterOrDigit);
            if (pairs.Count >= 2 && leftover == 0)
            {
                foreach (Match pair in pairs) Add(int.Parse(pair.Groups["n"].Value), pair.Groups["a"].Value);
                continue;
            }

            // "1) b  2) true  3) newton": several worded answers on one line.
            var numbers = KeyNumber.Matches(line);
            if (numbers.Count >= 2 && numbers[0].Index == 0
                && numbers.Select(m => int.Parse(m.Groups["n"].Value)).ToList() is var run
                && run.Select((n, i) => n - i).Distinct().Count() == 1 && (run[0] == last + 1 || run[0] == 1))
            {
                for (var i = 0; i < numbers.Count; i++)
                {
                    var from = numbers[i].Index + numbers[i].Length;
                    Add(run[i], line[from..(i + 1 < numbers.Count ? numbers[i + 1].Index : line.Length)]);
                }
                continue;
            }

            var entry = KeyEntry.Match(line);
            if (entry.Success)
            {
                var number = int.Parse(entry.Groups["n"].Value);
                var answer = entry.Groups["a"].Value;
                // A wrapped explanation can open with a figure ("1 : 3 is the ratio"). Only the next
                // number, or a clean restart, begins an entry.
                var follows = number == last + 1 || (entries.Count == 0 && number > 0);
                var restarts = number == 1 && last > 1 && answer.Length > 0 && !char.IsDigit(answer[0]);
                if (follows || restarts) { Add(number, answer); continue; }
            }
            if (open) entries[^1] = entries[^1] with { Text = $"{entries[^1].Text} {line}".Trim() };
        }
        return entries.Where(e => e.Text.Length > 0).ToList();

        void Add(int number, string answer)
        {
            if (number <= last) section++;
            last = number;
            open = true;
            entries.Add(new KeyAnswer(section, number, answer.Trim()));
        }
    }

    private static bool IsHeading(string line) =>
        line.Length is > 0 and <= 160 && !Numbered.IsMatch(line) && !Prefixed.IsMatch(line) && !Ordinal.IsMatch(line)
        && !Blank.IsMatch(line)
        && ((SectionTitle.IsMatch(line) && line.Split(' ').Length <= 16) || (Instruction.IsMatch(line) && !line.Contains('?') && !line.Contains('؟') && FindOptions([line], PunctuatedLabel, 2) is null));

    private static bool IsInstructionOnly(List<string> block)
    {
        var text = string.Join(' ', block).Trim();
        return text.Length == 0
            || (Instruction.IsMatch(text) && text.Split(' ').Length <= 25 && !Blank.IsMatch(text)
                && !text.TrimEnd().EndsWith('?') && !text.TrimEnd().EndsWith('؟')
                && FindOptions(block, PunctuatedLabel, 2) is null);
    }

    private static Context ContextOf(string heading, Context fallback)
    {
        var t = heading.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(t.Contains);
        if (Has("true", "صواب", "✓", "✔", "√") || Regex.IsMatch(t, @"(?<!\p{L})صح(?!\p{L})")) return Context.TrueFalse;
        if (Has("choose", "select", "circle", "tick", "multiple", "pick", "اختر", "اختار", "تخير", "الاختيار")) return Context.Mcq;
        if (Has("complete", "fill in", "blank", "missing", "أكمل", "اكمل")) return Context.FillBlank;
        if (Has("explain", "reason", "compare", "discuss", "essay", "علل", "فسر", "تفسر", "قارن", "اشرح", "المقال")) return Context.Essay;
        if (Has("arrange", "رتب")) return Context.Ordering;
        if (Has("match", "صل ")) return Context.Matching;
        if (Has("define", "answer", "عرف", "اذكر", "أذكر", "أجب", "اجب", "المصطلح", "المفهوم")) return Context.ShortAnswer;
        return SectionTitle.IsMatch(heading) ? Context.None : fallback;
    }

    // --- Question starts ---

    private static List<Start> FindStarts(IReadOnlyList<string> lines)
    {
        var starts = new List<Start>();
        int? last = null;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Length == 0) continue;
            if (Ordinal.Match(lines[i]) is { Success: true } ordinal)
            {
                starts.Add(new Start(i, null, ordinal.Groups["rest"].Value, IsOrdinal: true));
                last = null;
                continue;
            }
            if (Prefixed.Match(lines[i]) is { Success: true } prefixed)
            {
                last = int.Parse(prefixed.Groups["n"].Value);
                starts.Add(new Start(i, last, prefixed.Groups["rest"].Value, IsOrdinal: false));
                continue;
            }
            if (Numbered.Match(lines[i]) is not { Success: true } match) continue;

            var number = int.Parse(match.Groups["n"].Value);
            var rest = match.Groups["rest"].Value;
            // "1 : 3" is a ratio; a lone "7." says nothing unless its text wrapped to the next line.
            if (rest.Length > 0 ? !rest.Any(char.IsLetter) && !MathLike(rest) : i + 1 >= lines.Count) continue;
            if (rest.Length > 0 && char.IsDigit(rest[0]) && StyleOf(lines[i]).EndsWith(':')) continue;
            // Numbers climb (small gaps allowed) or restart at 1; anything else is a number inside a question.
            if (last is { } l && number != 1 && (number <= l || number > l + 5)) continue;
            if (number == 1 && last is { } open && LastNumberedOption(lines, i, open, starts.Count > 0 ? StyleOf(lines[starts[^1].Line]) : string.Empty) is > 0 and var options)
            {
                i = options; // skip past options written as 1) 2) 3) 4)
                continue;
            }
            last = number;
            starts.Add(new Start(i, number, rest, IsOrdinal: false));
        }
        return starts;
    }

    private static bool MathLike(string text) => text.Any(char.IsDigit) && text.IndexOfAny(['+', '-', '−', '×', '÷', '*', '/', '=', '√', '<', '>']) >= 0
        && text.IndexOf(':') < 0;

    /// <summary>When "1) … 4)" sits under question N and the numbering then goes on at N+1 (or the
    /// paper ends, and the small numbers are punctuated differently), they were its options.
    /// Returns the last such line, or 0.</summary>
    private static int LastNumberedOption(IReadOnlyList<string> lines, int from, int question, string questionStyle)
    {
        int count = 0, lastLine = 0;
        var style = StyleOf(lines[from]);
        for (var i = from; i < lines.Count; i++)
        {
            if (Ordinal.IsMatch(lines[i]) || Prefixed.IsMatch(lines[i]) || IsHeading(lines[i])) return 0;
            if (Numbered.Match(lines[i]) is not { Success: true } match) continue;
            var number = int.Parse(match.Groups["n"].Value);
            if (number == count + 1 && StyleOf(lines[i]) == style) { count++; lastLine = i; continue; }
            return count is >= 2 and <= 6 && number == question + 1 ? lastLine : 0;
        }
        return count is >= 2 and <= 6 && style != questionStyle ? lastLine : 0;
    }

    /// <summary>How a number is punctuated: "." for "3. …", ")" for "3) …".</summary>
    private static string StyleOf(string line)
    {
        var match = Numbered.Match(line);
        return match.Success
            ? string.Concat(line[..match.Groups["rest"].Index].Where(c => !char.IsDigit(c) && c != ' '))
            : string.Empty;
    }

    /// <summary>For papers with no numbering: a line that asks something, or that options follow.</summary>
    private static List<Start> FindUnnumberedStarts(IReadOnlyList<string> lines)
    {
        var starts = new List<Start>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Length == 0 || IsHeading(line) || AnswerLine.IsMatch(line) || ExplanationLine.IsMatch(line)
                || OnlyBlank.IsMatch(line) || StartsWithLabel(line)) continue;
            var next = lines.Skip(i + 1).FirstOrDefault(l => l.Length > 0 && !ImageMarker.IsMatch(l));
            var asks = line.EndsWith('?') || line.EndsWith('؟') || Blank.IsMatch(line) || TrueFalseBracket.IsMatch(line)
                || FindOptions([line], PunctuatedLabel, 2) is not null
                || (next is not null && StartsWithLabel(next, first: true));
            if (asks) starts.Add(new Start(i, null, line, IsOrdinal: false));
        }
        return starts;
    }

    private static bool StartsWithLabel(string line, bool first = false) =>
        PunctuatedLabel.Match(line) is { Success: true, Index: 0 } match
        && (first ? Alphabets.Any(a => IndexIn(a, match.Groups["l"].Value) == 0) : Alphabets.Any(a => IndexIn(a, match.Groups["l"].Value) >= 0));

    // --- One question ---

    private static (ExtractedQuestionDto Question, string[] Labels)? Build(
        List<string> block, Context context, int longestLine, bool isNumbered, List<int> pendingImages)
    {
        var images = new List<int>(pendingImages);
        pendingImages.Clear();
        string? answer = null, explanation = null;
        var body = new List<string>();
        var target = 0; // 0 = body, 1 = answer, 2 = explanation
        for (var i = 0; i < block.Count; i++)
        {
            var line = block[i];
            var markers = MarkersIn(line);
            if (markers.Count > 0)
            {
                line = ImageMarker.Replace(line, " ").Trim();
                // A figure alone on its line, after this question's options, illustrates the next one.
                if (line.Length == 0 && FindOptions(body, PunctuatedLabel, 2) is not null) { pendingImages.AddRange(markers); continue; }
                images.AddRange(markers);
            }
            if (line.Length == 0) { if (target == 0) body.Add(line); continue; }

            if (ExplanationLine.Match(line) is { Success: true } e) { explanation = e.Groups["e"].Value; target = 2; continue; }
            if (AnswerLine.Match(line) is { Success: true } a) { answer = a.Groups["a"].Value; target = 1; continue; }
            if (target == 1) { answer = $"{answer} {line}".Trim(); continue; }
            if (target == 2) { explanation = $"{explanation} {line}".Trim(); continue; }

            if (BracketedAnswer.Match(line) is { Success: true } inline)
            {
                answer = inline.Groups["a"].Value;
                line = line.Remove(inline.Index, inline.Length).Trim();
            }
            // "Read the text, then answer: a) … b) …" asks; it does not give an answer.
            else if (!Instruction.IsMatch(line) && TrailingAnswer.Match(line) is { Success: true } trailing
                && trailing.Groups["a"].Value is var given && !given.Contains('?') && !given.Contains('؟')
                && FindOptions([given], PunctuatedLabel, 2) is null)
            {
                answer = trailing.Groups["a"].Value;
                line = line[..trailing.Index].Trim();
            }
            body.Add(line);
        }

        decimal marks = 1;
        for (var i = 0; i < body.Count; i++)
        {
            if (MarksNote.Match(body[i]) is not { Success: true } note) continue;
            marks = note.Groups["two"].Success ? 2
                : note.Groups["n"].Success && decimal.TryParse(note.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture, out var m) && m > 0 ? m
                : 1;
            body[i] = body[i].Remove(note.Index, note.Length).Trim();
        }

        var found = FindOptions(body, PunctuatedLabel, 2) ?? FindNumberedOptions(body);
        var isBare = found is null;
        found ??= FindBareOptions(body);
        isBare &= found is not null;
        found ??= FindBulletOptions(body);
        List<string> stemLines;
        var options = new List<(string Text, bool Correct)>();
        var labels = Array.Empty<string>();
        if (found is not null)
        {
            stemLines = body.Take(found.Line).Append(body[found.Line][..found.Column]).ToList();
            labels = found.Labels;
            for (var i = 0; i < found.Texts.Count; i++)
                options.Add(TakeCorrectMark(i == found.Texts.Count - 1 ? TrimTail(found.Texts[i], longestLine) : string.Join(' ', found.Texts[i])));
            options = options.Select((o, i) => (o.Text, o.Correct || found.Starred.Contains(i))).ToList();
            // Marks on every option (a checkbox bullet, a highlighted list) single out none of them.
            if (options.All(o => o.Item2)) options = options.Select(o => (o.Text, false)).ToList();
        }
        else stemLines = body;

        // Letters without punctuation only come from drawn answer bubbles in a PDF; there, whatever
        // sits between the question mark and the options is the lettering of a drawing.
        if (isBare && stemLines.FindIndex(l => l.EndsWith('?') || l.EndsWith('؟')) is >= 0 and var asked)
            stemLines = stemLines.Take(asked + 1).ToList();

        // Drop answer rules ("........") left for handwriting, and the lone letters a labelled
        // drawing leaves behind, but keep a stem that is itself just a blank.
        var firstLine = stemLines.FindIndex(l => l.Length > 0);
        var stem = JoinLines(stemLines.Where((l, i) => i == firstLine || (!OnlyBlank.IsMatch(l) && !StrayLabels.IsMatch(l))));
        stem = TakeCorrectMark(stem, anywhere: context != Context.TrueFalse && !TrueFalseBracket.IsMatch(stem)).Text;
        options = options.Where(o => o.Text.Length > 0).ToList();

        // "1. a) What is …? b) Explain …" — parts of one written question, not choices.
        if (options.Count > 0 && options.Count(o => o.Text.EndsWith('?') || o.Text.EndsWith('؟') || EssayVerb.IsMatch(o.Text) || (ShortVerb.IsMatch(o.Text) && o.Text.Split(' ').Length > 3)) * 2 >= options.Count
            && !stem.EndsWith('?') && !stem.EndsWith('؟') && context != Context.Mcq)
        {
            stem = string.Join('\n', options.Select((o, i) => $"{labels.ElementAtOrDefault(i) ?? (i + 1).ToString()}) {o.Text}").Prepend(stem)).Trim();
            return (New(stem, BankQuestionType.Essay, marks, answer, explanation, [], images), []);
        }

        if (!stem.Any(char.IsLetterOrDigit))
        {
            // The question may be the figure itself, with only options in text.
            if (images.Count == 0 || options.Count < 2) return null;
            stem = options.Any(o => o.Text.Any(c => c is >= 'ء' and <= 'ي')) ? "انظر الشكل واختر الإجابة الصحيحة." : "Look at the figure and choose the correct answer.";
        }

        if (options.Count >= 2)
        {
            if (options.Count == 2 && TrueWord.IsMatch(options[0].Text) && FalseWord.IsMatch(options[1].Text)
                && options.All(o => o.Text.Split(' ').Length == 1))
            {
                var marked = options.FindIndex(o => o.Correct);
                var verdict = marked >= 0 ? (marked == 0 ? "true" : "false")
                    : answer is not null && LabelIndex(answer, labels, out _) is >= 0 and var picked ? (picked == 0 ? "true" : "false")
                    : null;
                var tf = New(stem, BankQuestionType.TrueFalse, marks, verdict, explanation, [], images);
                // The labels stay attached so a key saying "a" still resolves.
                return (verdict is null && answer is not null ? ApplyAnswer(tf, labels, answer, true) : tf, labels);
            }

            var type = OrderingPrompt.IsMatch(stem) || context == Context.Ordering ? BankQuestionType.Ordering
                : MatchingPrompt.IsMatch(stem) || context == Context.Matching ? BankQuestionType.Matching
                : BankQuestionType.Mcq;
            var choices = options.Select(o => new ExtractedChoiceDto(o.Text, o.Correct && type == BankQuestionType.Mcq)).ToList();
            var question = New(stem, type, marks, null, explanation, choices, images);
            return (answer is null ? question : ApplyAnswer(question, labels, answer, overwrite: true), labels);
        }

        var isPrompted = TrueFalsePrompt.IsMatch(stem);
        var bracket = TrueFalseBracket.Match(stem);
        if (!bracket.Success && context == Context.TrueFalse) bracket = LeadingTrueFalseBracket.Match(stem);
        var hasBlank = Blank.IsMatch(stem);
        BankQuestionType kind;
        if (isPrompted || (context is Context.TrueFalse && !hasBlank) || (bracket.Success && context is Context.None && !stem.Contains('?') && !stem.Contains('؟')))
        {
            kind = BankQuestionType.TrueFalse;
            if (bracket.Success)
            {
                if (bracket.Groups["v"].Success) answer ??= bracket.Groups["v"].Value;
                stem = stem.Remove(bracket.Index, bracket.Length).Trim();
            }
            if (LeadingTrueFalsePrompt.Match(stem) is { Success: true } prompt) stem = stem[prompt.Length..];
            else if (TrailingTrueFalsePrompt.Match(stem) is { Success: true } suffix && suffix.Index > 0) stem = stem[..suffix.Index];
            if (!stem.Any(char.IsLetterOrDigit)) return null;
        }
        else if (hasBlank && !(stem.Contains('?') || stem.Contains('؟')) || context == Context.FillBlank)
            kind = BankQuestionType.FillBlank;
        else if (EssayVerb.IsMatch(stem) || context == Context.Essay) kind = BankQuestionType.Essay;
        else if (MathVerb.IsMatch(stem)) kind = BankQuestionType.Mathematical;
        else kind = BankQuestionType.ShortAnswer;

        // Without choices or a recognisable form, a numbered line is as likely a heading in lecture
        // notes ("1. Introduction") as a question.
        if (isNumbered && kind == BankQuestionType.ShortAnswer && context == Context.None && answer is null
            && !stem.Contains('?') && !stem.Contains('؟') && !ShortVerb.IsMatch(stem) && !MathLike(stem)
            && block[0].Split(' ').Length < 4) return null;

        var result = New(stem, kind, marks, null, explanation, [], images);
        return (answer is null ? result : ApplyAnswer(result, [], answer, overwrite: true), []);
    }

    private static ExtractedQuestionDto New(
        string text, BankQuestionType type, decimal marks, string? answer, string? explanation,
        IReadOnlyList<ExtractedChoiceDto> choices, IEnumerable<int> images) =>
        new(text, type, QuestionDifficulty.Medium, marks, NullIfEmpty(answer), NullIfEmpty(explanation),
            null, null, null, null, null, [], choices, images.Distinct().ToList());

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<int> MarkersIn(string line) =>
        ImageMarker.Matches(line).Select(m => int.Parse(m.Groups[1].Value)).ToList();

    private static string JoinLines(IEnumerable<string> lines) =>
        Spaces.Replace(string.Join(' ', lines), " ").Trim();

    /// <summary>Strips a "this one is right" tick (or a "*") and reports whether there was one.</summary>
    private static (string Text, bool Correct) TakeCorrectMark(string text, bool anywhere = false)
    {
        var trimmed = text.Trim();
        if (anywhere) return (Spaces.Replace(trimmed.Replace(" ✓", string.Empty), " ").Trim(), false);
        var bare = trimmed.Trim([.. CorrectMarks, ' ', '*']);
        var correct = trimmed.Length != bare.Length;
        foreach (var note in new[] { "(correct)", "(صحيحة)", "(الإجابة الصحيحة)", "(الصحيحة)" })
            if (bare.EndsWith(note, StringComparison.OrdinalIgnoreCase)) { bare = bare[..^note.Length].Trim(); correct = true; }
        return (bare, correct);
    }

    /// <summary>The last option runs on only while its lines look wrapped (nearly full width);
    /// a short line ends it, so whatever follows is not swallowed.</summary>
    private static string TrimTail(List<string> lines, int longestLine)
    {
        var kept = new List<string>();
        foreach (var line in lines)
        {
            if (line.Length == 0) break;
            kept.Add(line);
            if (line.Length < longestLine * 0.7) break;
        }
        return string.Join(' ', kept);
    }

    // --- Options ---

    /// <summary>A run of options: where it begins, the letters used, and each option's lines.</summary>
    private sealed record OptionRun(int Line, int Column, string[] Labels, List<List<string>> Texts, HashSet<int> Starred);

    private static int IndexIn(string alphabet, string label) =>
        alphabet.IndexOf(char.ToLowerInvariant(label[0]) switch { 'ا' or 'إ' or 'آ' => 'أ', var c => c });

    /// <summary>Finds letters that run in order (a, b, c… / أ، ب، ج…) from the first of a set.</summary>
    private static OptionRun? FindOptions(IReadOnlyList<string> lines, Regex label, int minimum, bool preferLatest = false)
    {
        var tokens = lines.SelectMany((text, line) => label.Matches(text).Select(m =>
            (Line: line, m.Index, End: m.Index + m.Length, Label: m.Groups["l"].Value, Star: m.Groups["star"].Success)))
            .Take(MaxOptionLabels).ToList();
        if (tokens.Count < minimum) return null;

        List<(int Line, int Index, int End, string Label, bool Star)>? best = null;
        foreach (var alphabet in Alphabets)
            for (var i = 0; i < tokens.Count; i++)
            {
                if (IndexIn(alphabet, tokens[i].Label) != 0 || (preferLatest && tokens[i].Index != 0)) continue;
                var run = new List<(int Line, int Index, int End, string Label, bool Star)> { tokens[i] };
                foreach (var token in tokens.Skip(i + 1))
                    if (run.Count < alphabet.Length && IndexIn(alphabet, token.Label) == run.Count) run.Add(token);
                if (run.Count < minimum) continue;
                if (preferLatest && Texts(lines, run).Any(t => string.Concat(t).Length == 0)) continue;
                if (best is null || run.Count > best.Count || (preferLatest && run.Count == best.Count && run[0].Line > best[0].Line)) best = run;
            }
        return best is null ? null : new OptionRun(best[0].Line, best[0].Index, best.Select(t => t.Label).ToArray(), Texts(lines, best),
            best.Select((t, i) => (t.Star, i)).Where(t => t.Star).Select(t => t.i).ToHashSet());
    }

    private static List<List<string>> Texts(IReadOnlyList<string> lines, List<(int Line, int Index, int End, string Label, bool Star)> run) =>
        run.Select((token, i) =>
        {
            var (stopLine, stopColumn) = i + 1 < run.Count ? (run[i + 1].Line, run[i + 1].Index) : (lines.Count, 0);
            if (stopLine == token.Line) return [lines[token.Line][token.End..stopColumn].Trim()];
            var text = new List<string> { lines[token.Line][token.End..].Trim() };
            for (var l = token.Line + 1; l < stopLine; l++) text.Add(lines[l]);
            if (stopLine < lines.Count && stopColumn > 0) text.Add(lines[stopLine][..stopColumn].Trim());
            return text;
        }).ToList();

    /// <summary>"أ الجول ب النيوتن ج الوات" — letters with no punctuation, as printed answer bubbles
    /// extract. Needs three or more, starting a line, to be told apart from ordinary words.</summary>
    private static OptionRun? FindBareOptions(List<string> lines) => FindOptions(lines, BareLabel, 3, preferLatest: true);

    private static OptionRun? FindNumberedOptions(List<string> lines)
    {
        var run = new List<(int Line, string Text)>();
        for (var i = 1; i < lines.Count; i++)
            if (Numbered.Match(lines[i]) is { Success: true } m && int.Parse(m.Groups["n"].Value) == run.Count + 1)
                run.Add((i, m.Groups["rest"].Value));
        return run.Count < 2 ? null : new OptionRun(run[0].Line, 0,
            run.Select((_, i) => (i + 1).ToString()).ToArray(), run.Select(r => new List<string> { r.Text }).ToList(), []);
    }

    private static OptionRun? FindBulletOptions(List<string> lines)
    {
        var bullets = lines.Select((text, i) => (Match: BulletOption.Match(text), Line: i))
            .Where(b => b.Line > 0 && b.Match.Success).ToList();
        if (bullets.Count is < 2 or > 8) return null;
        return new OptionRun(bullets[0].Line, 0, [],
            bullets.Select(b => new List<string> { (b.Match.Groups["b"].Value is "☑" or "☒" ? "☑ " : "") + b.Match.Groups["text"].Value }).ToList(), []);
    }

    // --- Answers ---

    /// <summary>Which option an answer names by letter, with whatever text follows it; -1 when none.</summary>
    private static int LabelIndex(string answer, string[] labels, out string rest)
    {
        rest = string.Empty;
        var match = Regex.Match(answer.Trim(), @"^[(\[]?\s*(?<l>\d|[a-hأ-ي])ـ?(?![\p{L}\p{N}])\s*[)\]]?\s*[-–.:،,]*\s*(?<rest>.*)$", Rx);
        if (!match.Success) return -1;
        rest = match.Groups["rest"].Value.Trim();
        var letter = match.Groups["l"].Value;
        var exact = Array.FindIndex(labels, l => string.Equals(Fold(l), Fold(letter), StringComparison.OrdinalIgnoreCase));
        if (exact >= 0) return exact;
        // Bulleted options have no letters; a key can still say "b".
        return labels.Length > 0 ? -1 : Alphabets.Select(a => IndexIn(a, letter)).FirstOrDefault(i => i >= 0, -1);
    }

    private static string Fold(string text) =>
        Spaces.Replace(text.Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا').Replace('ة', 'ه').Replace('ى', 'ي'), " ")
            .Trim(' ', '.', '،', ',').ToLowerInvariant();

    private static ExtractedQuestionDto ApplyAnswer(ExtractedQuestionDto question, string[] labels, string answer, bool overwrite)
    {
        answer = answer.Trim();
        if (answer.Length == 0) return question;
        switch (question.QuestionType)
        {
            case BankQuestionType.Mcq:
            {
                if (!overwrite && question.Choices.Any(c => c.IsCorrect)) return question;
                var correct = new HashSet<int>();
                var rest = string.Empty;
                var several = Regex.Split(answer, @"\s*(?:,|،|&|/|\band\b|(?<=\s)و(?=\s))\s*", Rx).Where(p => p.Length > 0).ToArray();
                if (several.Length > 1 && several.All(p => LabelIndex(p, labels, out var extra) >= 0 && extra.Length == 0))
                    correct.UnionWith(several.Select(p => LabelIndex(p, labels, out _)));
                else if (question.Choices.ToList().FindIndex(c => Fold(c.Text) == Fold(answer)) is >= 0 and var byText)
                    correct.Add(byText);
                else if (LabelIndex(answer, labels, out rest) is >= 0 and var byLabel)
                    correct.Add(byLabel);
                if (correct.Count == 0 || correct.Any(i => i >= question.Choices.Count)) return question;
                var explains = rest.Length > 0 && !question.Choices.Any(c => Fold(c.Text) == Fold(rest));
                return question with
                {
                    Choices = question.Choices.Select((c, i) => c with { IsCorrect = correct.Contains(i) }).ToList(),
                    Explanation = question.Explanation ?? (explains ? rest : null),
                };
            }

            case BankQuestionType.TrueFalse:
            {
                if (!overwrite && question.CorrectAnswer is not null) return question;
                if (labels.Length == 2 && LabelIndex(answer, labels, out var after) is >= 0 and var side)
                    return question with { CorrectAnswer = side == 0 ? "true" : "false", Explanation = question.Explanation ?? NullIfEmpty(after) };
                var yes = TrueWord.Match(answer);
                var no = FalseWord.Match(answer);
                if (!yes.Success && !no.Success) return question;
                return question with
                {
                    CorrectAnswer = yes.Success ? "true" : "false",
                    Explanation = question.Explanation ?? NullIfEmpty((yes.Success ? yes : no).Groups["rest"].Value),
                };
            }

            case BankQuestionType.Matching or BankQuestionType.Ordering:
                return question with { CorrectAnswer = question.CorrectAnswer ?? answer };

            default:
                return !overwrite && question.CorrectAnswer is not null ? question : question with { CorrectAnswer = answer };
        }
    }
}
