using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Catalogs;

/// <summary>
/// Built-in catalog of 15 technical exercises across all 5 categories from Spec 8.1.
/// </summary>
public static class DefaultExerciseCatalog
{
    public static IReadOnlyList<Exercise> All { get; } = BuildExercises();

    public static IReadOnlyList<Exercise> GetAll() => All;

    public static Exercise? FindById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<Exercise> GetByCategory(ExerciseCategory category) =>
        All.Where(e => e.Category == category).OrderBy(e => e.SortOrder).ToList();

    private static IReadOnlyList<Exercise> BuildExercises() =>
    [
        // 1. FingerDexterity (Развитие пальцев 1-2-3-4)
        new Exercise
        {
            Id = "ex-finger-chromatic-1234",
            Title = "Хроматическая «гусеница» 1-2-3-4",
            Description = "Базовое упражнение на независимость и точную постановку всех четырёх пальцев левой руки в 5-й позиции.",
            Category = ExerciseCategory.FingerDexterity,
            Difficulty = 1,
            RecommendedStartBpm = 60,
            TargetBpm = 110,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "6: 5-6-7-8 | 5: 5-6-7-8 | 4: 5-6-7-8 | 3: 5-6-7-8 | 2: 5-6-7-8 | 1: 5-6-7-8",
            Steps =
            [
                new(0, 6, 5, FingerNumber.Index, DurationCode: "1/8", IsAccent: true),
                new(1, 6, 6, FingerNumber.Middle, DurationCode: "1/8"),
                new(2, 6, 7, FingerNumber.Ring, DurationCode: "1/8"),
                new(3, 6, 8, FingerNumber.Pinky, DurationCode: "1/8"),
                new(4, 5, 5, FingerNumber.Index, DurationCode: "1/8", IsAccent: true),
                new(5, 5, 6, FingerNumber.Middle, DurationCode: "1/8"),
                new(6, 5, 7, FingerNumber.Ring, DurationCode: "1/8"),
                new(7, 5, 8, FingerNumber.Pinky, DurationCode: "1/8")
            ],
            VerificationCriteria = "Чистая атака без дребезга ладов, пальцы остаются у струны и не улетают вверх.",
            SortOrder = 1
        },
        new Exercise
        {
            Id = "ex-finger-spider-1324",
            Title = "«Паук» 1-3-2-4 на соседних струнах",
            Description = "Чередование пальцев через один с переходом на соседнюю струну для устранения зависимости безымянного и мизинца.",
            Category = ExerciseCategory.FingerDexterity,
            Difficulty = 2,
            RecommendedStartBpm = 55,
            TargetBpm = 100,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "6:5(1) -> 5:7(3) -> 6:6(2) -> 5:8(4) | Повтор на всех парах струн",
            Steps =
            [
                new(0, 6, 5, FingerNumber.Index, DurationCode: "1/8", IsAccent: true),
                new(1, 5, 7, FingerNumber.Ring, DurationCode: "1/8"),
                new(2, 6, 6, FingerNumber.Middle, DurationCode: "1/8"),
                new(3, 5, 8, FingerNumber.Pinky, DurationCode: "1/8")
            ],
            VerificationCriteria = "Никаких посторонних призвуков открытых струн, ровный ритм восьмыми.",
            SortOrder = 2
        },
        new Exercise
        {
            Id = "ex-finger-stretch-124",
            Title = "Растяжка 1-2-4 и 1-3-4 в первой позиции",
            Description = "Мягкое расширение дистанции между указательным, средним и мизинцем на ладах 1–5.",
            Category = ExerciseCategory.FingerDexterity,
            Difficulty = 3,
            RecommendedStartBpm = 50,
            TargetBpm = 90,
            RecommendedDurationSeconds = 90,
            TimeSignature = "3/4",
            PatternNotation = "3:1(1)-3(2)-5(4) | 2:1(1)-3(2)-5(4) | 1:1(1)-3(2)-5(4)",
            Steps =
            [
                new(0, 3, 1, FingerNumber.Index, DurationCode: "1/4", IsAccent: true),
                new(1, 3, 3, FingerNumber.Middle, DurationCode: "1/4"),
                new(2, 3, 5, FingerNumber.Pinky, DurationCode: "1/4"),
                new(3, 2, 1, FingerNumber.Index, DurationCode: "1/4", IsAccent: true),
                new(4, 2, 3, FingerNumber.Middle, DurationCode: "1/4"),
                new(5, 2, 5, FingerNumber.Pinky, DurationCode: "1/4")
            ],
            VerificationCriteria = "Большой палец сзади по центру грифа, отсутствие напряжения в запястье.",
            SortOrder = 3
        },

        // 2. RightHandTechnique (Правая рука)
        new Exercise
        {
            Id = "ex-right-alternate-open",
            Title = "Переменный штрих на открытых струнах (Down–Up)",
            Description = "Тренировка стабильного движения медиатора вниз-вверх по одной струне и при переходах.",
            Category = ExerciseCategory.RightHandTechnique,
            Difficulty = 1,
            RecommendedStartBpm = 65,
            TargetBpm = 130,
            RecommendedDurationSeconds = 90,
            TimeSignature = "4/4",
            PatternNotation = "6: 0(D)-0(U)-0(D)-0(U) | 5: 0(D)-0(U)-0(D)-0(U) | 4: 0(D)-0(U)...",
            Steps =
            [
                new(0, 6, 0, DurationCode: "1/8", IsAccent: true, TechniqueHint: "Down"),
                new(1, 6, 0, DurationCode: "1/8", TechniqueHint: "Up"),
                new(2, 6, 0, DurationCode: "1/8", TechniqueHint: "Down"),
                new(3, 6, 0, DurationCode: "1/8", TechniqueHint: "Up"),
                new(4, 5, 0, DurationCode: "1/8", IsAccent: true, TechniqueHint: "Down"),
                new(5, 5, 0, DurationCode: "1/8", TechniqueHint: "Up")
            ],
            VerificationCriteria = "Одинаковая громкость ударов вниз и вверх, без зацепа соседних струн.",
            SortOrder = 4
        },
        new Exercise
        {
            Id = "ex-right-strum-six",
            Title = "Базовый бой «Шестёрка» (D D U U D U)",
            Description = "Отработка ровного маятникового движения кисти правой руки на аккорде Em.",
            Category = ExerciseCategory.RightHandTechnique,
            Difficulty = 1,
            RecommendedStartBpm = 70,
            TargetBpm = 120,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "Em: D (1) - D (2) U (2и) - [пропуск 3] U (3и) - D (4) U (4и)",
            Steps =
            [
                new(0, 6, 0, ChordSymbol: "Em", DurationCode: "1/4", IsAccent: true, TechniqueHint: "Down"),
                new(1, 6, 0, ChordSymbol: "Em", DurationCode: "1/8", TechniqueHint: "Down"),
                new(2, 1, 0, ChordSymbol: "Em", DurationCode: "1/8", TechniqueHint: "Up"),
                new(3, 1, 0, ChordSymbol: "Em", DurationCode: "1/8", TechniqueHint: "Up (after miss)"),
                new(4, 6, 0, ChordSymbol: "Em", DurationCode: "1/8", IsAccent: true, TechniqueHint: "Down"),
                new(5, 1, 0, ChordSymbol: "Em", DurationCode: "1/8", TechniqueHint: "Up")
            ],
            VerificationCriteria = "Рука движется непрерывно как маятник на все 8 долей, акцент на 1 и 4.",
            SortOrder = 5
        },
        new Exercise
        {
            Id = "ex-right-arpeggio-pima",
            Title = "Классический перебор P-I-M-A-M-I",
            Description = "Независимая работа большого, указательного, среднего и безымянного пальцев правой руки.",
            Category = ExerciseCategory.RightHandTechnique,
            Difficulty = 2,
            RecommendedStartBpm = 60,
            TargetBpm = 105,
            RecommendedDurationSeconds = 120,
            TimeSignature = "3/4",
            PatternNotation = "Am: 5(P) - 3(I) - 2(M) - 1(A) - 2(M) - 3(I)",
            Steps =
            [
                new(0, 5, 0, ChordSymbol: "Am", DurationCode: "1/8", IsAccent: true, TechniqueHint: "P"),
                new(1, 3, 2, FingerNumber.Ring, "Am", "1/8", TechniqueHint: "I"),
                new(2, 2, 1, FingerNumber.Index, "Am", "1/8", TechniqueHint: "M"),
                new(3, 1, 0, ChordSymbol: "Am", DurationCode: "1/8", TechniqueHint: "A"),
                new(4, 2, 1, FingerNumber.Index, "Am", "1/8", TechniqueHint: "M"),
                new(5, 3, 2, FingerNumber.Ring, "Am", "1/8", TechniqueHint: "I")
            ],
            VerificationCriteria = "Все ноты перебора звучат слитно и перекрываются без глушения соседними пальцами.",
            SortOrder = 6
        },

        // 3. HandSynchronization (Синхронизация рук)
        new Exercise
        {
            Id = "ex-sync-pentatonic-am",
            Title = "Синхронизация на боксе Am пентатоники",
            Description = "Восходящее и нисходящее движение по двум нотам на струне с переменным штрихом.",
            Category = ExerciseCategory.HandSynchronization,
            Difficulty = 2,
            RecommendedStartBpm = 65,
            TargetBpm = 125,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "6:5-8 | 5:5-7 | 4:5-7 | 3:5-7 | 2:5-8 | 1:5-8",
            Steps =
            [
                new(0, 6, 5, FingerNumber.Index, DurationCode: "1/8", IsAccent: true, TechniqueHint: "Down"),
                new(1, 6, 8, FingerNumber.Pinky, DurationCode: "1/8", TechniqueHint: "Up"),
                new(2, 5, 5, FingerNumber.Index, DurationCode: "1/8", TechniqueHint: "Down"),
                new(3, 5, 7, FingerNumber.Ring, DurationCode: "1/8", TechniqueHint: "Up"),
                new(4, 4, 5, FingerNumber.Index, DurationCode: "1/8", TechniqueHint: "Down"),
                new(5, 4, 7, FingerNumber.Ring, DurationCode: "1/8", TechniqueHint: "Up")
            ],
            VerificationCriteria = "Атака медиатора совпадает с моментом постановки пальца без «пустых» щелчков.",
            SortOrder = 7
        },
        new Exercise
        {
            Id = "ex-sync-legato-hopo",
            Title = "Легато: Hammer-on и Pull-off в позиции V",
            Description = "Чёткое извлечение восходящего и нисходящего легато с опорой на удар медиатором на сильную долю.",
            Category = ExerciseCategory.HandSynchronization,
            Difficulty = 2,
            RecommendedStartBpm = 60,
            TargetBpm = 115,
            RecommendedDurationSeconds = 90,
            TimeSignature = "4/4",
            PatternNotation = "3: 5h7p5h7 | 2: 5h8p5h8 | 1: 5h8p5h8",
            Steps =
            [
                new(0, 3, 5, FingerNumber.Index, DurationCode: "1/8", IsAccent: true, TechniqueHint: "Pick"),
                new(1, 3, 7, FingerNumber.Ring, DurationCode: "1/8", TechniqueHint: "Hammer-on"),
                new(2, 3, 5, FingerNumber.Index, DurationCode: "1/8", TechniqueHint: "Pull-off"),
                new(3, 3, 7, FingerNumber.Ring, DurationCode: "1/8", TechniqueHint: "Hammer-on")
            ],
            VerificationCriteria = "Ноты от Hammer-on и Pull-off не уступают по громкости щипку медиатором.",
            SortOrder = 8
        },
        new Exercise
        {
            Id = "ex-sync-position-shift",
            Title = "Плавная смена позиции со скольжением",
            Description = "Синхронизация левой и правой руки при переходе от V к VII и IX ладу на 3-й и 2-й струнах.",
            Category = ExerciseCategory.HandSynchronization,
            Difficulty = 3,
            RecommendedStartBpm = 60,
            TargetBpm = 110,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "3:5-7 -> slide 7-9 | 2:8-10 -> return 8-7-5",
            Steps =
            [
                new(0, 3, 5, FingerNumber.Index, DurationCode: "1/4", IsAccent: true),
                new(1, 3, 7, FingerNumber.Ring, DurationCode: "1/4"),
                new(2, 3, 9, FingerNumber.Ring, DurationCode: "1/4", TechniqueHint: "Slide"),
                new(3, 2, 8, FingerNumber.Middle, DurationCode: "1/4")
            ],
            VerificationCriteria = "Переход между позициями происходит без разрыва длительности предыдущей ноты.",
            SortOrder = 9
        },

        // 4. Rhythm (Ритм)
        new Exercise
        {
            Id = "ex-rhythm-subdivision-pyramid",
            Title = "Ритмическая пирамида: 1/4 → 1/8 → триоли → 1/16",
            Description = "Удержание ровного пульса при переключении подразделений внутри одного темпа.",
            Category = ExerciseCategory.Rhythm,
            Difficulty = 2,
            RecommendedStartBpm = 55,
            TargetBpm = 95,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "Такт 1: 4x 1/4 | Такт 2: 8x 1/8 | Такт 3: 12x 1/8T | Такт 4: 16x 1/16",
            Steps =
            [
                new(0, 6, 0, DurationCode: "1/4", IsAccent: true),
                new(1, 6, 0, DurationCode: "1/4"),
                new(2, 6, 0, DurationCode: "1/8", IsAccent: true),
                new(3, 6, 0, DurationCode: "1/8"),
                new(4, 6, 0, DurationCode: "1/16", IsAccent: true),
                new(5, 6, 0, DurationCode: "1/16")
            ],
            VerificationCriteria = "Первая доля каждого такта точно совпадает с акцентом метронома без ускорения.",
            SortOrder = 10
        },
        new Exercise
        {
            Id = "ex-rhythm-muted-groove",
            Title = "Синкопированный грув с глушением струн (Chuck)",
            Description = "Чередование звучащих аккордов и перкуссионных глушёных ударов на 2-ю и 4-ю доли.",
            Category = ExerciseCategory.Rhythm,
            Difficulty = 2,
            RecommendedStartBpm = 65,
            TargetBpm = 115,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "Am: 1(D) 1и(U) 2(X) 2и(U) | 3(пропуск) 3и(U) 4(X) 4и(U)",
            Steps =
            [
                new(0, 5, 0, ChordSymbol: "Am", DurationCode: "1/8", IsAccent: true),
                new(1, 1, 0, ChordSymbol: "Am", DurationCode: "1/8"),
                new(2, 6, 0, ChordSymbol: "Am", DurationCode: "1/8", IsMuted: true, TechniqueHint: "Mute"),
                new(3, 1, 0, ChordSymbol: "Am", DurationCode: "1/8")
            ],
            VerificationCriteria = "Щелчки на 2 и 4 чёткие и без тонального гула открытых струн.",
            SortOrder = 11
        },
        new Exercise
        {
            Id = "ex-rhythm-offbeat-accent",
            Title = "Акцент на слабую долю («и»)",
            Description = "Развитие внутреннего грува через смещение динамического акцента на слабые восьмые доли.",
            Category = ExerciseCategory.Rhythm,
            Difficulty = 3,
            RecommendedStartBpm = 60,
            TargetBpm = 105,
            RecommendedDurationSeconds = 90,
            TimeSignature = "4/4",
            PatternNotation = "1(тихо) 1и(АКЦЕНТ) 2(тихо) 2и(АКЦЕНТ) 3(тихо) 3и(АКЦЕНТ) 4(тихо) 4и(АКЦЕНТ)",
            Steps =
            [
                new(0, 6, 0, ChordSymbol: "Em", DurationCode: "1/8"),
                new(1, 1, 0, ChordSymbol: "Em", DurationCode: "1/8", IsAccent: true),
                new(2, 6, 0, ChordSymbol: "Em", DurationCode: "1/8"),
                new(3, 1, 0, ChordSymbol: "Em", DurationCode: "1/8", IsAccent: true)
            ],
            VerificationCriteria = "Устойчивая разница громкости между сильной (тихой) и слабой (акцентированной) долями.",
            SortOrder = 12
        },

        // 5. ChordTechnique (Аккордовая техника)
        new Exercise
        {
            Id = "ex-chord-barre-roll",
            Title = "Чистая постановка и перекат баррэ (F → G → Am)",
            Description = "Тренировка одновременного прижатия всех струн ребром указательного пальца и скольжения по грифу.",
            Category = ExerciseCategory.ChordTechnique,
            Difficulty = 3,
            RecommendedStartBpm = 50,
            TargetBpm = 90,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "F (I лад, 4 доли) -> G (III лад, 4 доли) -> Am (V лад, 4 доли)",
            Steps =
            [
                new(0, 6, 1, FingerNumber.Index, "F", "1/1", IsAccent: true),
                new(1, 6, 3, FingerNumber.Index, "G", "1/1", IsAccent: true),
                new(2, 6, 5, FingerNumber.Index, "Am", "1/1", IsAccent: true)
            ],
            VerificationCriteria = "Все 6 струн звучат без глушения 2-й и 3-й струны при арпеджио-проверке.",
            SortOrder = 13
        },
        new Exercise
        {
            Id = "ex-chord-bass-alternation",
            Title = "Чередование «Бас + аккорд» (C – G – Am – F)",
            Description = "Прицельное извлечение тоники на 6/5/4 струнах с последующим лёгким ударом по верхним струнам.",
            Category = ExerciseCategory.ChordTechnique,
            Difficulty = 2,
            RecommendedStartBpm = 65,
            TargetBpm = 115,
            RecommendedDurationSeconds = 120,
            TimeSignature = "4/4",
            PatternNotation = "C: 5-стр + аккорд | G: 6-стр + аккорд | Am: 5-стр + аккорд | F: 4-стр + аккорд",
            Steps =
            [
                new(0, 5, 3, FingerNumber.Ring, "C", "1/4", IsAccent: true, TechniqueHint: "Bass"),
                new(1, 3, 0, ChordSymbol: "C", DurationCode: "1/4", TechniqueHint: "Treble strum"),
                new(2, 6, 3, FingerNumber.Middle, "G", "1/4", IsAccent: true, TechniqueHint: "Bass"),
                new(3, 3, 0, ChordSymbol: "G", DurationCode: "1/4", TechniqueHint: "Treble strum")
            ],
            VerificationCriteria = "Точное попадание в нужную басовую струну без случайного удара по глушёным струнам.",
            SortOrder = 14
        },
        new Exercise
        {
            Id = "ex-chord-palm-mute-power",
            Title = "Ритмичный Palm Muting на квинтаккордах (E5)",
            Description = "Контролируемое приглушение струн ребром ладони у бриджа с открытыми акцентами.",
            Category = ExerciseCategory.ChordTechnique,
            Difficulty = 2,
            RecommendedStartBpm = 75,
            TargetBpm = 135,
            RecommendedDurationSeconds = 90,
            TimeSignature = "4/4",
            PatternNotation = "E5: PM(1) PM(1и) OPEN(2) PM(2и) PM(3) PM(3и) OPEN(4) PM(4и)",
            Steps =
            [
                new(0, 6, 0, ChordSymbol: "E5", DurationCode: "1/8", IsMuted: true, TechniqueHint: "Palm Mute"),
                new(1, 6, 0, ChordSymbol: "E5", DurationCode: "1/8", IsMuted: true, TechniqueHint: "Palm Mute"),
                new(2, 6, 0, ChordSymbol: "E5", DurationCode: "1/8", IsAccent: true, TechniqueHint: "Open"),
                new(3, 6, 0, ChordSymbol: "E5", DurationCode: "1/8", IsMuted: true, TechniqueHint: "Palm Mute")
            ],
            VerificationCriteria = "Плотный собранный бас без дребезга при глушении и яркий контраст на акцентах.",
            SortOrder = 15
        }
    ];
}
