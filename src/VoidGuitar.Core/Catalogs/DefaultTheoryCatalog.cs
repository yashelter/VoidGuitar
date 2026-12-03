using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Catalogs;

/// <summary>
/// Interactive clickable example inside a stage micro-lesson so the learner can tap and hear/inspect every concept.
/// </summary>
public sealed record TheoryLessonExample(
    string Id,
    string Label,
    string RussianLabel,
    int? MidiNote = null,
    IReadOnlyList<int>? MidiNotes = null,
    int? StringNumber = null,
    int? Fret = null,
    string? FormulaHint = null,
    int? StaffWrittenMidi = null,
    RhythmDurationKind? Duration = null,
    string? TimeSignature = null,
    string? Description = null)
{
    public IReadOnlyList<int> EffectiveMidiNotes =>
        MidiNotes is { Count: > 0 }
            ? MidiNotes
            : MidiNote.HasValue
                ? [MidiNote.Value]
                : [];
}

/// <summary>
/// Storytelling slide inside a curriculum stage so a complete beginner learns the "why" and "how" step-by-step with linked interactive examples.
/// </summary>
public sealed record TheoryStorySlide(
    int SlideNumber,
    string Title,
    IReadOnlyList<string> Paragraphs,
    string? GuitarTip,
    IReadOnlyList<string> ExampleIds);

/// <summary>
/// One step in the 3-step guided stage flow: Пойми -> Попробуй -> Закрепи.
/// </summary>
public sealed record TheoryLessonStep(
    int StepOrder,
    TheoryLessonStepKind Kind,
    string Title,
    string Subtitle,
    TheoryDifficultyTier? RecommendedTier,
    int TargetQuestionCount);

/// <summary>
/// Concise beginner-friendly micro-lesson for one of the 9 curriculum stages.
/// </summary>
public sealed record TheoryMicroLesson(
    string TopicId,
    int StageOrder,
    string Title,
    string KeyTakeaway,
    IReadOnlyList<string> Rules,
    string? Mnemonic,
    IReadOnlyList<TheoryLessonStep> Steps,
    IReadOnlyList<TheoryLessonExample> Examples,
    IReadOnlyList<TheoryStorySlide>? Slides = null)
{
    public IReadOnlyList<TheoryStorySlide> Slides { get; init; } = Slides ?? [];
}

/// <summary>
/// Built-in 9-stage music theory & fretboard curriculum from Spec 4.2 / 4.4.
/// </summary>
public static class DefaultTheoryCatalog
{
    public static IReadOnlyList<TheoryTopic> All { get; } =
    [
        new TheoryTopic
        {
            Id = "theory-stage-1",
            StageOrder = 1,
            Category = TheoryCategory.NotesAndNotation,
            Title = "Ноты, обозначения и знаки альтерации",
            Description = "Соответствие слоговых (До–Си) и буквенных (C–B) обозначений, диезы (#) и бемоли (b).",
            EstimatedMinutes = 5,
            SupportedExerciseTypes = [TheoryExerciseType.TranslateRussianSymbol],
            PrerequisiteTopicId = null
        },
        new TheoryTopic
        {
            Id = "theory-stage-2",
            StageOrder = 2,
            Category = TheoryCategory.Fretboard,
            Title = "Открытые струны гитары",
            Description = "Запоминание нот 6 открытых струн (6E–5A–4D–3G–2B–1E) на слух и на схеме.",
            EstimatedMinutes = 5,
            SupportedExerciseTypes =
            [
                TheoryExerciseType.FindNoteOnFretboard,
                TheoryExerciseType.IdentifyFretboardPosition,
                TheoryExerciseType.PlaySingleNote
            ],
            PrerequisiteTopicId = "theory-stage-1"
        },
        new TheoryTopic
        {
            Id = "theory-stage-3",
            StageOrder = 3,
            Category = TheoryCategory.Fretboard,
            Title = "Ноты на 6-й и 5-й струнах (лады 0–12)",
            Description = "Ориентация по басовым струнам для быстрого поиска тоники аккордов и баррэ.",
            EstimatedMinutes = 7,
            SupportedExerciseTypes =
            [
                TheoryExerciseType.FindNoteOnFretboard,
                TheoryExerciseType.IdentifyFretboardPosition,
                TheoryExerciseType.PlaySingleNote
            ],
            PrerequisiteTopicId = "theory-stage-2"
        },
        new TheoryTopic
        {
            Id = "theory-stage-4",
            StageOrder = 4,
            Category = TheoryCategory.Fretboard,
            Title = "Ноты на всех струнах и октавы на грифе",
            Description = "Полная карта грифа до 15-го лада, поиск эквивалентных нот и октавных форм.",
            EstimatedMinutes = 8,
            SupportedExerciseTypes =
            [
                TheoryExerciseType.FindNoteOnFretboard,
                TheoryExerciseType.IdentifyFretboardPosition,
                TheoryExerciseType.PlaySingleNote
            ],
            PrerequisiteTopicId = "theory-stage-3"
        },
        new TheoryTopic
        {
            Id = "theory-stage-5",
            StageOrder = 5,
            Category = TheoryCategory.StaffReading,
            Title = "Нотный стан и скрипичный ключ",
            Description = "Чтение нот в скрипичном ключе с учётом октавной гитарной транспозиции.",
            EstimatedMinutes = 7,
            SupportedExerciseTypes =
            [
                TheoryExerciseType.ReadNoteOnStaff,
                TheoryExerciseType.PlaySingleNote
            ],
            PrerequisiteTopicId = "theory-stage-2"
        },
        new TheoryTopic
        {
            Id = "theory-stage-6",
            StageOrder = 6,
            Category = TheoryCategory.Rhythm,
            Title = "Длительности нот и пауз",
            Description = "Целые, половинные, четвертные, восьмые, шестнадцатые ноты, паузы и ноты с точкой.",
            EstimatedMinutes = 5,
            SupportedExerciseTypes = [TheoryExerciseType.IdentifyDuration],
            PrerequisiteTopicId = "theory-stage-1"
        },
        new TheoryTopic
        {
            Id = "theory-stage-7",
            StageOrder = 7,
            Category = TheoryCategory.Rhythm,
            Title = "Такты, размеры и ритмический рисунок",
            Description = "Сборка тактов в размерах 2/4, 3/4, 4/4, 6/8 и точное отстукивание ритма под метроном.",
            EstimatedMinutes = 7,
            SupportedExerciseTypes =
            [
                TheoryExerciseType.BuildRhythmBar,
                TheoryExerciseType.EvaluateRhythmTap
            ],
            PrerequisiteTopicId = "theory-stage-6"
        },
        new TheoryTopic
        {
            Id = "theory-stage-8",
            StageOrder = 8,
            Category = TheoryCategory.StaffReading,
            Title = "Чтение коротких мелодий с листа",
            Description = "Объединение высоты нот и ритма при чтении коротких фраз в первой позиции.",
            EstimatedMinutes = 8,
            SupportedExerciseTypes =
            [
                TheoryExerciseType.ReadShortMelody,
                TheoryExerciseType.ReadNoteOnStaff
            ],
            PrerequisiteTopicId = "theory-stage-5"
        },
        new TheoryTopic
        {
            Id = "theory-stage-9",
            StageOrder = 9,
            Category = TheoryCategory.ChordTheory,
            Title = "Интервалы, трезвучия и формулы аккордов",
            Description = "Построение мажорных, минорных и септаккордов по интервалам (1-3-5, 1-b3-5, 1-3-5-b7).",
            EstimatedMinutes = 8,
            SupportedExerciseTypes =
            [
                TheoryExerciseType.IdentifyIntervalOrChordFormula,
                TheoryExerciseType.BuildChordFormula
            ],
            PrerequisiteTopicId = "theory-stage-4"
        }
    ];

    private static IReadOnlyList<TheoryLessonStep> BuildDefaultSteps(
        string understandHint,
        string tryHint,
        string masterHint,
        int tryCount = 4,
        int masterCount = 6) =>
    [
        new TheoryLessonStep(1, TheoryLessonStepKind.Understand, "Пойми", understandHint, null, 0),
        new TheoryLessonStep(2, TheoryLessonStepKind.Try, "Попробуй", tryHint, TheoryDifficultyTier.Tier1_Basics, tryCount),
        new TheoryLessonStep(3, TheoryLessonStepKind.Master, "Закрепи", masterHint, TheoryDifficultyTier.Tier3_Full, masterCount)
    ];

    public static IReadOnlyList<TheoryMicroLesson> MicroLessons { get; } =
    [
        new TheoryMicroLesson(
            TopicId: "theory-stage-1",
            StageOrder: 1,
            Title: "7 нот и знаки альтерации",
            KeyTakeaway: "Всего 7 основных нот: До–Ре–Ми–Фа–Соль–Ля–Си (C–D–E–F–G–A–B), а диез (#) и бемоль (b) сдвигают звук на 1 полутон.",
            Rules:
            [
                "Запомните пары: C=До, D=Ре, E=Ми, F=Фа, G=Соль, A=Ля, B=Си.",
                "Диез (#) повышает ноту на 1 лад (полутон), бемоль (b) — понижает на 1 лад.",
                "Между E–F (Ми–Фа) и B–C (Си–До) нет чёрных клавиш — между ними сразу 1 лад."
            ],
            Mnemonic: "C-D-E-F-G-A-B = До-Ре-Ми-Фа-Соль-Ля-Си (первая нота До = C)",
            Steps: BuildDefaultSteps(
                "Нажмите на ноты ниже и послушайте, как звучат C–B и C#/Db.",
                "Потренируйте перевод 7 основных нот До ↔ C без диезов.",
                "Проверьте знание всех 12 нот, включая # и b."),
            Examples:
            [
                new("s1-c", "C", "До", MidiNote: 60, FormulaHint: "Натуральная", Description: "До первой октавы (C4)"),
                new("s1-d", "D", "Ре", MidiNote: 62, FormulaHint: "+2 полутона от C", Description: "Ре первой октавы (D4)"),
                new("s1-e", "E", "Ми", MidiNote: 64, FormulaHint: "E→F = 1 лад", Description: "Ми первой октавы (E4)"),
                new("s1-f", "F", "Фа", MidiNote: 65, FormulaHint: "Без диеза от E", Description: "Фа первой октавы (F4)"),
                new("s1-g", "G", "Соль", MidiNote: 67, FormulaHint: "+2 полутона от F", Description: "Соль первой октавы (G4)"),
                new("s1-a", "A", "Ля", MidiNote: 69, FormulaHint: "440 Гц", Description: "Ля первой октавы (A4)"),
                new("s1-b", "B", "Си", MidiNote: 71, FormulaHint: "B→C = 1 лад", Description: "Си первой октавы (B4)"),
                new("s1-cs", "C# / Db", "До-диез / Ре-бемоль", MidiNote: 61, FormulaHint: "+1 / -1 полутон", Description: "Между До и Ре: один и тот же звук")
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "Зачем нотам два имени: До–Си и C–B?",
                    Paragraphs:
                    [
                        "Вся западная музыка строится из семи основных ступеней, которые в русской школе называют слогами До–Ре–Ми–Фа–Соль–Ля–Си. Но когда вы открываете табулатуры, тюнер или аккорды к любимой песне (Am, C, G, D), там почти всегда стоят латинские буквы.",
                        "Это одни и те же звуки: До = C, Ре = D, Ми = E, Фа = F, Соль = G, Ля = A, Си = B. Удобнее всего запомнить, что отсчёт начинается не с A, а с C (До): C–D–E–F–G–A–B."
                    ],
                    GuitarTip: "Нажимайте на ноты справа и проговаривайте вслух оба названия — так мозг быстрее свяжет букву на экране со звуком.",
                    ExampleIds: ["s1-c", "s1-d", "s1-e", "s1-f", "s1-g", "s1-a", "s1-b"]),
                new(
                    SlideNumber: 2,
                    Title: "Что такое полутон, диез (#) и бемоль (b)?",
                    Paragraphs:
                    [
                        "На гитаре минимальный шаг по высоте звука — это один лад, который в музыке называется полутоном. Между большинством соседних натуральных нот помещается ещё один промежуточный звук, то есть два лада.",
                        "Знак диез (#) повышает ноту на 1 лад вправо к корпусу, а бемоль (b) понижает на 1 лад влево к порожку. Поэтому C# (До-диез) и Db (Ре-бемоль) — это одна и та же точка на грифе, просто названная с разных сторон."
                    ],
                    GuitarTip: "Если нужно быстро найти C# от ноты C, просто сдвиньте палец на 1 лад ближе к розетке (к правому краю грифа).",
                    ExampleIds: ["s1-c", "s1-cs", "s1-d"]),
                new(
                    SlideNumber: 3,
                    Title: "Почему между Ми–Фа и Си–До нет диезов?",
                    Paragraphs:
                    [
                        "Если посмотреть на клавиатуру фортепиано, между белыми клавишами E–F (Ми–Фа) и B–C (Си–До) нет чёрной клавиши. Между ними уже минимальное расстояние — ровно один полутон.",
                        "На грифе гитары это работает абсолютно так же: от Ми до Фа и от Си до До — всегда соседний лад без пропуска. Это главное правило, которое экономит половину усилий при чтении грифа."
                    ],
                    GuitarTip: "Запомните исключение одной фразой: «Ми–Фа и Си–До — без диеза, сразу через 1 лад!»",
                    ExampleIds: ["s1-e", "s1-f", "s1-b", "s1-c"])
            ]),

        new TheoryMicroLesson(
            TopicId: "theory-stage-2",
            StageOrder: 2,
            Title: "6 открытых струн гитары",
            KeyTakeaway: "Струны считаются снизу вверх: 1-я — самая тонкая (E4), 6-я — самая толстая басовая (E2).",
            Rules:
            [
                "От самой толстой к самой тонкой: 6E – 5A – 4D – 3G – 2B – 1E.",
                "1-я и 6-я струны обе звучат нотой Ми (E), но с разницей в две октавы.",
                "Нажмите на каждую струну ниже, чтобы запомнить её высоту на слух."
            ],
            Mnemonic: "6 Ми (E) – 5 Ля (A) – 4 Ре (D) – 3 Соль (G) – 2 Си (B) – 1 Ми (E)",
            Steps: BuildDefaultSteps(
                "Прослушайте все 6 открытых струн от 6-й (бас) до 1-й (тонкая).",
                "Найдите открытые струны на схеме грифа.",
                "Закрепите все 6 струн без подсказок."),
            Examples:
            [
                new("s2-6", "6E2", "6-я струна: Ми", MidiNote: 40, StringNumber: 6, Fret: 0, FormulaHint: "Самая толстая", Description: "Басовая Ми (E2, 82.4 Гц)"),
                new("s2-5", "5A2", "5-я струна: Ля", MidiNote: 45, StringNumber: 5, Fret: 0, FormulaHint: "+5 полутонов", Description: "Ля (A2, 110.0 Гц)"),
                new("s2-4", "4D3", "4-я струна: Ре", MidiNote: 50, StringNumber: 4, Fret: 0, FormulaHint: "+5 полутонов", Description: "Ре (D3, 146.8 Гц)"),
                new("s2-3", "3G3", "3-я струна: Соль", MidiNote: 55, StringNumber: 3, Fret: 0, FormulaHint: "+5 полутонов", Description: "Соль (G3, 196.0 Гц)"),
                new("s2-2", "2B3", "2-я струна: Си", MidiNote: 59, StringNumber: 2, Fret: 0, FormulaHint: "+4 полутона!", Description: "Си (B3, 246.9 Гц)"),
                new("s2-1", "1E4", "1-я струна: Ми", MidiNote: 64, StringNumber: 1, Fret: 0, FormulaHint: "Самая тонкая", Description: "Верхняя Ми (E4, 329.6 Гц)")
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "Как считаются струны на гитаре",
                    Paragraphs:
                    [
                        "Новички часто путаются: 1-я струна — это не верхняя, а самая тонкая и звонкая струна, которая физически находится ближе к полу, когда вы держите гитару. Она звучит выше всех.",
                        "Счёт идёт снизу вверх от самой тонкой к самой толстой: 1-я (тонкая), 2-я, 3-я, 4-я, 5-я и 6-я — самая толстая басовая струна сверху. На схемах аккордов и табулатурах 1-я струна всегда рисуется верхней линией, как будто вы смотрите на свой гриф сверху."
                    ],
                    GuitarTip: "Проведите медиатором сверху вниз от 6-й к 1-й — вы услышите, как звук плавно поднимается из глубокого баса к яркому верху.",
                    ExampleIds: ["s2-6", "s2-1"]),
                new(
                    SlideNumber: 2,
                    Title: "Стандартный строй E–A–D–G–B–E и как его запомнить",
                    Paragraphs:
                    [
                        "Открытая струна — это когда вы дёргаете её правой рукой, ничего не зажимая левой. В классическом стандартном строе от 6-й (толстой) к 1-й (тонкой) струны настроены в ноты E–A–D–G–B–E (Ми–Ля–Ре–Соль–Си–Ми).",
                        "Обратите внимание: крайние струны (6-я и 1-я) обе называются Ми (E), просто 1-я звучит на две октавы выше 6-й. Каждая следующая струна выше предыдущей на 5 полутонов, и только между 3-й (G) и 2-й (B) шаг чуть меньше — 4 полутона."
                    ],
                    GuitarTip: "Запоминайте сначала «каркас» 6E–5A–4D (Ми–Ля–Ре) для басовых струн, а затем 3G–2B–1E (Соль–Си–Ми) для тонких.",
                    ExampleIds: ["s2-6", "s2-5", "s2-4", "s2-3", "s2-2", "s2-1"])
            ]),

        new TheoryMicroLesson(
            TopicId: "theory-stage-3",
            StageOrder: 3,
            Title: "Ноты на 6-й и 5-й струнах (лады 0–5)",
            KeyTakeaway: "Начинайте с натуральных нот на первых 5 ладах басовых струн — именно от них строятся аккорды с баррэ.",
            Rules:
            [
                "Каждый лад = +1 полутон; между E–F и B–C всегда ровно 1 лад.",
                "На 6-й струне: 0=E, 1=F, 3=G, 5=A (между F и G — целый тон = 2 лада).",
                "На 5-й струне: 0=A, 2=B, 3=C, 5=D (между B и C — сразу 1 лад)."
            ],
            Mnemonic: "6-я струна: 0-E, 1-F, 3-G, 5-A | 5-я струна: 0-A, 2-B, 3-C, 5-D",
            Steps: BuildDefaultSteps(
                "Нажмите на ноты первых 5 ладов 6-й и 5-й струн и послушайте шаги.",
                "Найдите натуральные ноты на ладах 0–5 басовых струн.",
                "Освойте весь диапазон 0–12 ладов, включая # и b."),
            Examples:
            [
                new("s3-6-0", "E2", "6 стр., 0 лад — Ми", MidiNote: 40, StringNumber: 6, Fret: 0, FormulaHint: "Открытая 6E"),
                new("s3-6-1", "F2", "6 стр., 1 лад — Фа", MidiNote: 41, StringNumber: 6, Fret: 1, FormulaHint: "E→F: 1 лад"),
                new("s3-6-3", "G2", "6 стр., 3 лад — Соль", MidiNote: 43, StringNumber: 6, Fret: 3, FormulaHint: "F→G: 2 лада"),
                new("s3-6-5", "A2", "6 стр., 5 лад — Ля", MidiNote: 45, StringNumber: 6, Fret: 5, FormulaHint: "Равна 5-й откр."),
                new("s3-5-0", "A2", "5 стр., 0 лад — Ля", MidiNote: 45, StringNumber: 5, Fret: 0, FormulaHint: "Открытая 5A"),
                new("s3-5-2", "B2", "5 стр., 2 лад — Си", MidiNote: 47, StringNumber: 5, Fret: 2, FormulaHint: "A→B: 2 лада"),
                new("s3-5-3", "C3", "5 стр., 3 лад — До", MidiNote: 48, StringNumber: 5, Fret: 3, FormulaHint: "B→C: 1 лад"),
                new("s3-5-5", "D3", "5 стр., 5 лад — Ре", MidiNote: 50, StringNumber: 5, Fret: 5, FormulaHint: "Равна 4-й откр.")
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "Гриф как хроматическая лестница",
                    Paragraphs:
                    [
                        "Не нужно учить расположение нот вслепую — достаточно знать, что каждый следующий лад на любой струне повышает ноту ровно на один полутон. Если от открытой струны двигаться лад за ладом вправо, вы просто идёте по кругу из 12 звуков.",
                        "Поэтому знание того, где между натуральными нотами 1 лад (E–F и B–C), а где 2 лада (все остальные пары), сразу открывает вам всю логику грифа."
                    ],
                    GuitarTip: "Сыграйте на 6-й струне лады 0 → 1 → 3 → 5: вы услышите чистые ступени E → F → G → A без всяких случайных нот.",
                    ExampleIds: ["s3-6-0", "s3-6-1", "s3-6-3", "s3-6-5"]),
                new(
                    SlideNumber: 2,
                    Title: "Быстрые маяки на 6-й и 5-й струнах (лады 0–5)",
                    Paragraphs:
                    [
                        "6-я и 5-я струны — самые важные для аккомпанемента, потому что именно на них почти всегда находится басовая нота (тоника) аккордов с баррэ и пауэр-аккордов.",
                        "На 6-й струне запомните ориентиры: 0 = E, 1 = F, 3 = G (первая точка на грифе), 5 = A (вторая точка). На 5-й струне ориентиры другие: 0 = A, 2 = B, 3 = C (между B и C сразу 1 лад!), 5 = D."
                    ],
                    GuitarTip: "Точки-маркеры на накладке грифа (3-й и 5-й лады) — ваши главные шпаргалки: на 6-й струне это G и A, а на 5-й — C и D.",
                    ExampleIds: ["s3-5-0", "s3-5-2", "s3-5-3", "s3-5-5"])
            ]),

        new TheoryMicroLesson(
            TopicId: "theory-stage-4",
            StageOrder: 4,
            Title: "Правило 5-го лада и унисоны на грифе",
            KeyTakeaway: "Одна и та же нота звучит на соседних струнах: 5-й лад толстой струны равен следующей открытой (кроме 3-й струны — там 4-й лад).",
            Rules:
                [
                "6 стр. 5 лад = 5 откр. (A2), 5 стр. 5 лад = 4 откр. (D3), 4 стр. 5 лад = 3 откр. (G3).",
                "Исключение: 3-я струна на 4-м ладу равна 2-й открытой (B3)!",
                "На 12-м ладу все струны повторяют свою открытую ноту ровно на октаву выше."
            ],
            Mnemonic: "5 – 5 – 5 – 4 – 5 (лады унисонов от 6-й к 2-й струне)",
            Steps: BuildDefaultSteps(
                "Сравните звучание унисонов (5-й лад и следующая открытая струна).",
                "Найдите ноты в первой позиции (лады 0–5) на всех струнах.",
                "Закрепите ноты на всём грифе до 12-го лада."),
            Examples:
            [
                new("s4-6-5", "6(5) = 5(0) A2", "Унисон Ля (A2)", MidiNote: 45, StringNumber: 6, Fret: 5, FormulaHint: "5-й лад 6-й = 5-я откр."),
                new("s4-5-5", "5(5) = 4(0) D3", "Унисон Ре (D3)", MidiNote: 50, StringNumber: 5, Fret: 5, FormulaHint: "5-й лад 5-й = 4-я откр."),
                new("s4-4-5", "4(5) = 3(0) G3", "Унисон Соль (G3)", MidiNote: 55, StringNumber: 4, Fret: 5, FormulaHint: "5-й лад 4-й = 3-я откр."),
                new("s4-3-4", "3(4) = 2(0) B3", "Исключение: 4-й лад!", MidiNote: 59, StringNumber: 3, Fret: 4, FormulaHint: "4-й лад 3-й = 2-я откр."),
                new("s4-2-5", "2(5) = 1(0) E4", "Унисон Ми (E4)", MidiNote: 64, StringNumber: 2, Fret: 5, FormulaHint: "5-й лад 2-й = 1-я откр."),
                new("s4-6-12", "6(12) E3", "Октава на 12-м ладу", MidiNote: 52, StringNumber: 6, Fret: 12, FormulaHint: "+12 полутонов от 6E2")
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "Правило 5-го лада: почему на грифе столько повторов",
                    Paragraphs:
                    [
                        "На гитаре 6 струн и минимум 12 ладов — это 72 ячейки, но учить все 72 отдельно не нужно! Почти каждая нота повторяется на соседней более тонкой струне, только на 5 ладов ближе к порожку.",
                        "Поэтому 5-й лад 6-й струны — это та же нота A2, что и открытая 5-я струна; 5-й лад 5-й равен открытой 4-й (D3); 5-й лад 4-й равен открытой 3-й (G3); 5-й лад 2-й равен открытой 1-й (E4). Единственное исключение — 3-я струна: она звучит в унисон со 2-й открытой (B3) на 4-м ладу."
                    ],
                    GuitarTip: "Именно так гитаристы настраивают гитару на слух без тюнера: сравнивают 5-й (или 4-й на 3-й струне) лад со следующей открытой струной.",
                    ExampleIds: ["s4-6-5", "s4-5-5", "s4-4-5", "s4-3-4", "s4-2-5"]),
                new(
                    SlideNumber: 2,
                    Title: "Октавы и 12-й лад: зеркало открытых струн",
                    Paragraphs:
                    [
                        "Через каждые 12 полутонов (12 ладов) нота повторяется точно под тем же именем, но ровно на октаву выше. На грифе 12-й лад легко узнать по двойной точке.",
                        "Это значит, что всё, что вы выучили на ладах 0–5, после 12-го лада просто повторяется заново: 13-й лад — это как 1-й, 15-й — как 3-й. А ещё вы можете находить любую ноту на 4-й и 3-й струнах с помощью «октавного уголка»: от ноты на 6-й или 5-й струне шагните на 2 струны вниз и 2 лада вправо."
                    ],
                    GuitarTip: "Если вы знаете 6-ю и 5-ю струны и помните правило «2 струны вниз, 2 лада вправо», вы мгновенно находите те же ноты на 4-й и 3-й струнах.",
                    ExampleIds: ["s4-6-12", "s4-6-5"])
            ]),

        new TheoryMicroLesson(
            TopicId: "theory-stage-5",
            StageOrder: 5,
            Title: "Нотный стан и скрипичный ключ (8vb)",
            KeyTakeaway: "Гитара звучит на октаву ниже, чем записано в нотах: 5 линеек снизу вверх — Ми–Соль–Си–Ре–Фа, промежутки — Фа–Ля–До–Ми.",
            Rules:
            [
                "Линейки снизу вверх (1→5): E4 (Ми) – G4 (Соль) – B4 (Си) – D5 (Ре) – F5 (Фа).",
                "Промежутки между линейками снизу вверх: F4 (Фа) – A4 (Ля) – C5 (До) – E5 (Ми).",
                "Гитарная нота E4 на нижней линейке реально звучит как E3 (4-я струна, 2-й лад)."
            ],
            Mnemonic: "Линейки: Ми-Соль-Си-Ре-Фа | Промежутки: Фа-Ля-До-Ми (слово ФА-ЛЯ-ДО-МИ)",
            Steps: BuildDefaultSteps(
                "Нажмите на ноты стана и увидьте, где они берутся на грифе.",
                "Узнавайте натуральные ноты на линейках и в промежутках.",
                "Читайте ноты в широком диапазоне со знаками альтерации."),
            Examples:
            [
                new("s5-e4", "E4 (1-я лин.)", "Ми — 1-я линейка", MidiNote: 52, StringNumber: 4, Fret: 2, StaffWrittenMidi: 64, FormulaHint: "Звучит E3"),
                new("s5-f4", "F4 (1-й пром.)", "Фа — 1-й промежуток", MidiNote: 53, StringNumber: 4, Fret: 3, StaffWrittenMidi: 65, FormulaHint: "Звучит F3"),
                new("s5-g4", "G4 (2-я лин.)", "Соль — 2-я линейка", MidiNote: 55, StringNumber: 3, Fret: 0, StaffWrittenMidi: 67, FormulaHint: "3-я откр."),
                new("s5-a4", "A4 (2-й пром.)", "Ля — 2-й промежуток", MidiNote: 57, StringNumber: 3, Fret: 2, StaffWrittenMidi: 69, FormulaHint: "3 стр., 2 лад"),
                new("s5-b4", "B4 (3-я лин.)", "Си — 3-я линейка", MidiNote: 59, StringNumber: 2, Fret: 0, StaffWrittenMidi: 71, FormulaHint: "2-я откр."),
                new("s5-c5", "C5 (3-й пром.)", "До — 3-й промежуток", MidiNote: 60, StringNumber: 2, Fret: 1, StaffWrittenMidi: 72, FormulaHint: "2 стр., 1 лад"),
                new("s5-d5", "D5 (4-я лин.)", "Ре — 4-я линейка", MidiNote: 62, StringNumber: 2, Fret: 3, StaffWrittenMidi: 74, FormulaHint: "2 стр., 3 лад"),
                new("s5-e5", "E5 (4-й пром.)", "Ми — 4-й промежуток", MidiNote: 64, StringNumber: 1, Fret: 0, StaffWrittenMidi: 76, FormulaHint: "1-я откр."),
                new("s5-f5", "F5 (5-я лин.)", "Фа — 5-я линейка", MidiNote: 65, StringNumber: 1, Fret: 1, StaffWrittenMidi: 77, FormulaHint: "1 стр., 1 лад")
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "5 линеек и почему гитара пишется в ключе 8vb",
                    Paragraphs:
                    [
                        "Нотный стан — это 5 горизонтальных линеек, на которых ноты располагаются по высоте снизу вверх: чем выше кружок, тем выше звук. Скрипичный ключ (ключ «Соль») обвивает 2-ю линейку снизу — там живёт нота Соль (G).",
                        "Важная особенность гитары: её реальный диапазон находится ниже фортепианного, поэтому чтобы не рисовать десятки добавочных линеек под станом, гитарные ноты записывают на октаву выше (значок 8vb под ключом). Так, нота Ми (E4) на нижней линейке реально звучит на гитаре как E3 — 4-я струна, 2-й лад."
                    ],
                    GuitarTip: "Нажимайте на ноты справа — на гитарном грифе сразу подсветится, где именно звучит каждая нота со стана.",
                    ExampleIds: ["s5-e4", "s5-g4", "s5-e5"]),
                new(
                    SlideNumber: 2,
                    Title: "Промежутки ФА–ЛЯ–ДО–МИ и линейки МИ–СОЛЬ–СИ–РЕ–ФА",
                    Paragraphs:
                    [
                        "Чтобы читать ноты с листа без подсчёта линеек пальцем, запомните два коротких набора снизу вверх. Промежутки между линейками складываются в певучее слово «ФА–ЛЯ–ДО–МИ» (F–A–C–E).",
                        "А сами пять линеек снизу вверх дают последовательность МИ–СОЛЬ–СИ–РЕ–ФА (E–G–B–D–F). Зная эти два ориентира, вы за секунду назовёте любую натуральную ноту внутри стана."
                    ],
                    GuitarTip: "Сначала выучите 3 якорные ноты на открытых струнах: 2-я линейка = открытая 3-я (G), 3-я линейка = открытая 2-я (B), 4-й промежуток = открытая 1-я (E).",
                    ExampleIds: ["s5-f4", "s5-a4", "s5-c5", "s5-e5", "s5-b4", "s5-d5", "s5-f5"])
            ]),

        new TheoryMicroLesson(
            TopicId: "theory-stage-6",
            StageOrder: 6,
            Title: "Пирамида длительностей нот и пауз",
            KeyTakeaway: "Каждая следующая длительность ровно вдвое короче предыдущей: 1/1 → 1/2 → 1/4 → 1/8 → 1/16, а точка справа добавляет +50%.",
            Rules:
            [
                "В такте 4/4 целая (1/1) длится 4 счёта, половинная (1/2) — 2, четвертная (1/4) — 1.",
                "Восьмая (1/8) = полсчёта (2 на удар), шестнадцатая (1/16) = четверть счёта (4 на удар).",
                "Точка справа прибавляет половину длины (1/2 с точкой = 3 счёта); пауза — тишина той же длины."
            ],
            Mnemonic: "1 целая = 2 половинных = 4 четвертных = 8 восьмых = 16 шестнадцатых",
            Steps: BuildDefaultSteps(
                "Изучите пирамиду длительностей от целой до шестнадцатой.",
                "Различайте базовые длительности: 1/1, 1/2, 1/4, 1/8.",
                "Определяйте все длительности, паузы и ноты с точкой."),
            Examples:
            [
                new("s6-1", "1/1", "Целая нота", MidiNote: 60, FormulaHint: "4 доли (16/16)", Duration: RhythmDurationKind.Whole),
                new("s6-2", "1/2", "Половинная нота", MidiNote: 60, FormulaHint: "2 доли (8/16)", Duration: RhythmDurationKind.Half),
                new("s6-4", "1/4", "Четвертная нота", MidiNote: 60, FormulaHint: "1 доля (4/16)", Duration: RhythmDurationKind.Quarter),
                new("s6-8", "1/8", "Восьмая нота", MidiNote: 60, FormulaHint: "0.5 доли (2/16)", Duration: RhythmDurationKind.Eighth),
                new("s6-16", "1/16", "Шестнадцатая нота", MidiNote: 60, FormulaHint: "0.25 доли (1/16)", Duration: RhythmDurationKind.Sixteenth),
                new("s6-d2", "3/4", "Половинная с точкой", MidiNote: 60, FormulaHint: "+50% = 3 доли", Duration: RhythmDurationKind.DottedHalf),
                new("s6-d4", "3/8", "Четвертная с точкой", MidiNote: 60, FormulaHint: "+50% = 1.5 доли", Duration: RhythmDurationKind.DottedQuarter),
                new("s6-r4", "1/4r", "Четвертная пауза", FormulaHint: "Тишина 1 доля", Duration: RhythmDurationKind.QuarterRest)
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "Как делится время: от целой ноты к шестнадцатой",
                    Paragraphs:
                    [
                        "В музыке важно не только какая нота звучит, но и сколько времени она тянется. За точку отсчёта берётся целая нота (1/1) — в самом популярном размере 4/4 она длится ровно 4 ровных счёта («раз-два-три-четыре»).",
                        "Каждая следующая длительность делит предыдущую ровно пополам: половинная (1/2) длится 2 счёта, четвертная (1/4) — ровно 1 счёт (один удар метронома), восьмая (1/8) — полсчёта (два удара на один клик), а шестнадцатая (1/16) — четверть счёта (четыре быстрых удара на клик)."
                    ],
                    GuitarTip: "Включите счёт вслух «1 — 2 — 3 — 4» и нажмите на примеры справа: четвертная бьёт на каждую цифру, а восьмые — на «1 и 2 и 3 и 4 и».",
                    ExampleIds: ["s6-1", "s6-2", "s6-4", "s6-8", "s6-16"]),
                new(
                    SlideNumber: 2,
                    Title: "Точка справа от ноты и музыкальные паузы",
                    Paragraphs:
                    [
                        "Иногда ритму нужна длина в 1.5 или 3 доли. Для этого справа от ноты ставят точку: она всегда прибавляет ровно половину её исходной длительности. Так, половинная с точкой (2 + 1) длится 3 доли, а четвертная с точкой (1 + 0.5) — полторы доли.",
                        "Пауза — это не ошибка, а «звучащая тишина» точно такой же длины. У каждой ноты есть свой знак паузы: если в табулатуре стоит четвертная пауза (1/4r), вы глушите струны рукой ровно на 1 счёт."
                    ],
                    GuitarTip: "Паузы делают гитарный рифф «качающим» — вовремя заглушить струны правой рукой так же важно, как вовремя ударить по ним.",
                    ExampleIds: ["s6-d2", "s6-d4", "s6-r4"])
            ]),

        new TheoryMicroLesson(
            TopicId: "theory-stage-7",
            StageOrder: 7,
            Title: "Такты, размеры и ритмическая сетка",
            KeyTakeaway: "Верхняя цифра размера — сколько долей в такте, нижняя — какая длительность считается за 1 долю.",
            Rules:
            [
                "2/4 — две четверти в такте (марш: РАЗ-два); 3/4 — три четверти (вальс: РАЗ-два-три).",
                "4/4 — четыре четверти (самый частый размер: 16 шестнадцатых в такте).",
                "6/8 — шесть восьмых, обычно группируются по три (РАЗ-два-три ЧЕТЫРЕ-пять-шесть)."
            ],
            Mnemonic: "Верхнее число = СКОЛЬКО, нижнее = ЧЕГО (4 = четвертных, 8 = восьмых)",
            Steps: BuildDefaultSteps(
                "Посмотрите сетку долей для размеров 2/4, 3/4, 4/4 и 6/8.",
                "Соберите простые такты 2/4 и 4/4.",
                "Соберите и простучите любые размеры, включая 3/4 и 6/8."),
            Examples:
            [
                new("s7-24", "2/4", "Две четверти (8/16)", MidiNote: 60, FormulaHint: "РАЗ-два", TimeSignature: "2/4", Description: "Маршевый двухдольный размер"),
                new("s7-34", "3/4", "Три четверти (12/16)", MidiNote: 60, FormulaHint: "РАЗ-два-три", TimeSignature: "3/4", Description: "Вальсовый трёхдольный размер"),
                new("s7-44", "4/4", "Четыре четверти (16/16)", MidiNote: 60, FormulaHint: "РАЗ-два-три-четыре", TimeSignature: "4/4", Description: "Основной эстрадно-роковый размер"),
                new("s7-68", "6/8", "Шесть восьмых (12/16)", MidiNote: 60, FormulaHint: "1-2-3 / 4-5-6", TimeSignature: "6/8", Description: "Балладный качающий размер")
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "Что означают две цифры размера в начале такта",
                    Paragraphs:
                    [
                        "Чтобы музыка не превращалась в бесконечный поток нот, её делят вертикальными чертами на равные отрезки — такты. В самом начале нотной строки стоит размер в виде дроби: например, 4/4 или 3/4.",
                        "Верхняя цифра всегда отвечает на вопрос «СКОЛЬКО долей помещается в одном такте?», а нижняя — «КАКАЯ длительность считается за одну долю?» (4 означает четвертную ноту 1/4, а 8 — восьмую ноту 1/8). В любом такте сумма длительностей всех нот и пауз должна точно совпадать с размером."
                    ],
                    GuitarTip: "Для проверки себя переводите всё в шестнадцатые (1/16): такт 4/4 всегда вмещает ровно 16/16, такт 3/4 — 12/16, а такт 2/4 — 8/16.",
                    ExampleIds: ["s7-24", "s7-44"]),
                new(
                    SlideNumber: 2,
                    Title: "Характер размеров: 2/4, 3/4, 4/4 и 6/8",
                    Paragraphs:
                    [
                        "Размер задаёт ощущение пульса и акцентов. 4/4 («РАЗ-два-три-четыре») — основа 90% рок- и поп-песен. 2/4 («РАЗ-два») — чёткий маршевый шаг, а 3/4 («РАЗ-два-три») — плавный вальс.",
                        "Особый случай — размер 6/8: в нём шесть восьмых долей, которые ощущаются как два широких триольных качка: «РАЗ-два-три, ЧЕТЫРЕ-пять-шесть». Именно так играются многие гитарные баллады."
                    ],
                    GuitarTip: "Нажимайте на размеры справа и сравнивайте сетку такта на нотном стане — так проще почувствовать разницу между 3/4 и 6/8.",
                    ExampleIds: ["s7-34", "s7-68"])
            ]),

        new TheoryMicroLesson(
            TopicId: "theory-stage-8",
            StageOrder: 8,
            Title: "Чтение коротких мелодий с листа",
            KeyTakeaway: "При чтении мелодии сразу связывайте движение нот на стане (вверх/вниз) с открытыми струнами и ладами 0–3.",
            Rules:
            [
                "Сначала найдите первую ноту на стане и её позицию в первой позиции (лады 0–3).",
                "Движение на соседнюю линейку/промежуток — это шаг на соседнюю ступень гаммы.",
                "Пойте или проговаривайте ноты вслух ровным пульсом перед тем, как сыграть."
            ],
            Mnemonic: "Шаг вверх на стане = выше по звуку и правее на грифе (или тоньше струна)",
            Steps: BuildDefaultSteps(
                "Прослушайте и проследите простую 4-нотную фразу G–A–B–C.",
                "Прочитайте короткие мелодии из 4 нот в тональности До мажор.",
                "Закрепите чтение мелодий со скачками."),
            Examples:
            [
                new("s8-1", "G3", "1. Соль (3 откр.)", MidiNote: 55, StringNumber: 3, Fret: 0, StaffWrittenMidi: 67, Duration: RhythmDurationKind.Quarter, FormulaHint: "2-я линейка"),
                new("s8-2", "A3", "2. Ля (3 стр., 2 лад)", MidiNote: 57, StringNumber: 3, Fret: 2, StaffWrittenMidi: 69, Duration: RhythmDurationKind.Quarter, FormulaHint: "2-й пром."),
                new("s8-3", "B3", "3. Си (2 откр.)", MidiNote: 59, StringNumber: 2, Fret: 0, StaffWrittenMidi: 71, Duration: RhythmDurationKind.Quarter, FormulaHint: "3-я линейка"),
                new("s8-4", "C4", "4. До (2 стр., 1 лад)", MidiNote: 60, StringNumber: 2, Fret: 1, StaffWrittenMidi: 72, Duration: RhythmDurationKind.Quarter, FormulaHint: "3-й пром.")
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "Как читать ноты потоком, а не по одной",
                    Paragraphs:
                    [
                        "Когда вы читаете текст, вы не складываете каждое слово по буквам — вы видите контур. В нотах работает тот же принцип: не обязательно каждый раз вспоминать название ноты с нуля, достаточно прочитать первую ноту, а дальше следить за контуром вверх и вниз.",
                        "Если следующая нота перешла с линейки на соседний промежуток (или с промежутка на соседнюю линейку) — это шаг на следующую ступень гаммы. Если перепрыгнула через линейку — значит, мелодия делает скачок через одну ноту."
                    ],
                    GuitarTip: "Прокликайте фразу G3 → A3 → B3 → C4 справа по порядку: на стане каждая нота поднимается ровно на один шаг (линейка → промежуток → линейка → промежуток).",
                    ExampleIds: ["s8-1", "s8-2", "s8-3", "s8-4"]),
                new(
                    SlideNumber: 2,
                    Title: "Первая позиция (лады 0–3): вся мелодия под рукой",
                    Paragraphs:
                    [
                        "Для большинства простых мелодий не нужно бегать рукой по всему грифу. В «первой позиции» указательный палец отвечает за 1-й лад, средний — за 2-й, безымянный — за 3-й.",
                        "Смотрите, как удобно ложится фраза G–A–B–C: Соль (G3) — открытая 3-я струна, Ля (A3) — 2-й лад 3-й струны, Си (B3) — открытая 2-я струна, До (C4) — 1-й лад 2-й струны. Ладонь остаётся на месте, двигаются только пальцы."
                    ],
                    GuitarTip: "Перед тем как сыграть мелодию с листа, найдите первую ноту и мысленно «пройдите» ритм взглядом от начала до конца.",
                    ExampleIds: ["s8-1", "s8-2", "s8-3", "s8-4"])
            ]),

        new TheoryMicroLesson(
            TopicId: "theory-stage-9",
            StageOrder: 9,
            Title: "Интервалы, трезвучия и формулы аккордов",
            KeyTakeaway: "Любой аккорд строится из интервалов от тоники (1): мажор = 1–3–5, минор = 1–b3–5, доминантсепт = 1–3–5–b7.",
            Rules:
            [
                "Терции задают настроение: малая терция (м3 = 3 лада) звучит грустно, большая (б3 = 4 лада) — светло.",
                "Чистая квинта (ч5 = 7 ладов) даёт опору и «пауэр-аккорд»; октава (ч8 = 12 ладов) дублирует тонику.",
                "Соберите аккорд от тоники: Мажор = 1–3–5 (C–E–G), Минор = 1–b3–5 (C–Eb–G), Септ = 1–3–5–b7 (C–E–G–Bb)."
            ],
            Mnemonic: "Мажор = 4 + 3 полутона | Минор = 3 + 4 полутона | Доминантсепт = Мажор + b7 (10 ладов)",
            Steps: BuildDefaultSteps(
                "Нажмите на интервалы (м3, б3, ч5, ч8) и трезвучия, чтобы услышать разницу.",
                "Определяйте интервалы и формулы базовых трезвучий (1–3–5 и 1–b3–5).",
                "Собирайте ноты мажорных, минорных и септаккордов от любой тоники."),
            Examples:
            [
                new("s9-m3", "м3 (1–b3)", "Малая терция от C", MidiNote: 48, MidiNotes: [48, 51], StringNumber: 5, Fret: 3, FormulaHint: "3 полутона (C–Eb)", Description: "Грустное минорное звучание"),
                new("s9-M3", "б3 (1–3)", "Большая терция от C", MidiNote: 48, MidiNotes: [48, 52], StringNumber: 5, Fret: 3, FormulaHint: "4 полутона (C–E)", Description: "Светлое мажорное звучание"),
                new("s9-p5", "ч5 (1–5)", "Чистая квинта от C", MidiNote: 48, MidiNotes: [48, 55], StringNumber: 5, Fret: 3, FormulaHint: "7 полутонов (C–G)", Description: "Основа пауэр-аккорда C5"),
                new("s9-p8", "ч8 (1–8)", "Чистая октава от C", MidiNote: 48, MidiNotes: [48, 60], StringNumber: 5, Fret: 3, FormulaHint: "12 полутонов (C3–C4)", Description: "Та же нота вдвое выше"),
                new("s9-maj", "C (1–3–5)", "Мажорное трезвучие", MidiNote: 48, MidiNotes: [48, 52, 55], StringNumber: 5, Fret: 3, FormulaHint: "C – E – G", Description: "Тоника + б3 + ч5"),
                new("s9-min", "Cm (1–b3–5)", "Минорное трезвучие", MidiNote: 48, MidiNotes: [48, 51, 55], StringNumber: 5, Fret: 3, FormulaHint: "C – Eb – G", Description: "Тоника + м3 + ч5"),
                new("s9-dom7", "C7 (1–3–5–b7)", "Доминантсептаккорд", MidiNote: 48, MidiNotes: [48, 52, 55, 58], StringNumber: 5, Fret: 3, FormulaHint: "C – E – G – Bb", Description: "Мажор + малая септима (b7)")
            ],
            Slides:
            [
                new(
                    SlideNumber: 1,
                    Title: "Интервалы — кирпичики, из которых строятся аккорды",
                    Paragraphs:
                    [
                        "Интервал — это расстояние между двумя нотами, которое удобно считать в полутонах (ладах) от главной ноты — тоники (1). Именно интервалы отвечают за эмоциональную окраску музыки.",
                        "Две главные краски — терции: большая терция (б3, 4 лада вверх от тоники) звучит светло и радостно, а малая терция (м3, 3 лада) — мягко и грустно. Чистая квинта (ч5, 7 ладов) даёт мощный нейтральный каркас без окраски — это и есть рок-н-ролльный пауэр-аккорд."
                    ],
                    GuitarTip: "Послушайте м3 и б3 справа — вы сразу услышите, как всего 1 лад разницы меняет настроение с минорного на мажорное.",
                    ExampleIds: ["s9-m3", "s9-M3", "s9-p5", "s9-p8"]),
                new(
                    SlideNumber: 2,
                    Title: "Универсальные формулы: Мажор (1–3–5), Минор (1–b3–5), Септ (1–3–5–b7)",
                    Paragraphs:
                    [
                        "Зная интервалы, вам больше не нужно заучивать сотни аккордов вслепую — любой аккорд собирается по формуле. Мажорное трезвучие (C) — это 1–3–5 (тоника + большая терция + квинта = C–E–G). Минорное трезвучие (Cm) — это 1–b3–5 (понизили 3-ю ступень на 1 лад = C–Eb–G).",
                        "Если добавить к мажору четвёртую ноту — малую септиму b7 (10 ладов от тоники, на тон ниже октавы), получится доминантсептаккорд C7 (1–3–5–b7 = C–E–G–Bb), который создаёт острое блюзовое тяготение."
                    ],
                    GuitarTip: "Когда зажимаете обычный аккорд Am или E на гитаре, все 5–6 струн на самом деле играют всего 3 разные ноты из формулы аккорда, просто продублированные в разных октавах!",
                    ExampleIds: ["s9-maj", "s9-min", "s9-dom7"])
            ])
    ];

    public static IReadOnlyList<TheoryTopic> GetAll() => All;

    public static TheoryTopic? FindById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<TheoryMicroLesson> GetAllMicroLessons() => MicroLessons;

    public static TheoryMicroLesson? GetMicroLesson(string? topicId) =>
        string.IsNullOrWhiteSpace(topicId)
            ? null
            : MicroLessons.FirstOrDefault(m => string.Equals(m.TopicId, topicId, StringComparison.OrdinalIgnoreCase));
}
