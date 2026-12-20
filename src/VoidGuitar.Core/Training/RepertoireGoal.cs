namespace VoidGuitar.Core.Training;

public sealed record RepertoireGoal(string Title, string Instrument, string Opening, string Parts, string Join, long SongsterrId = 0, string Tuning = "")
{
    public static IReadOnlyList<RepertoireGoal> StarterSet { get; } =
    [
        new("Pacific Rim", "Электрогитара",
            "Выбери ведущую партию. Зацикли первую фразу основного риффа и сыграй её трижды ровно, затем без плеера.",
            "Разбери вступление, главную мелодию и финал по отдельности. Проверь, что мелодию слышно без второй гитары.",
            "Соедини рифф с мелодией. Повтори последний такт риффа и первый такт темы без паузы, затем добавь финал.",
            3069483, "Drop D · D A D G B E"),
        new("Never Fade Away", "Акустика · фингерстайл",
            "Выбери сольную версию с мелодией и басом. Сыграй первую фразу вокальной мелодии на верхних струнах без сопровождения.",
            "Разбери бас куплета и припева большим пальцем. Добавь мелодию по одному такту, сохраняя ровный бас.",
            "Соедини куплет с припевом без разрыва баса. Добавь вступление и закончи на устойчивом аккорде.",
            607085, "Стандартный · E A D G B E")
    ];

    public IReadOnlyList<string> Steps { get; } =
    [
        Opening, Parts, Join,
        "Сыграй всю версию медленно без остановок. После ошибки продолжай с ближайшей сильной доли.",
        "Сыграй от вступления до финала в выбранном концертном темпе без фонограммы.",
        "Закрой табулатуру и сыграй всю пьесу по памяти без вокала и фонограммы.",
        "Повтори всю пьесу по памяти с первой попытки без подсказок и фонограммы."
    ];
}

public sealed record RepertoireProgress(int Completed = 0, DateTimeOffset? MemorizedAt = null)
{
    public const int STEP_COUNT = 7;
    private const int MEMORY_STEP = STEP_COUNT - 1;
    private const int REVIEW_DAYS = 7;

    public bool Ready => Completed == STEP_COUNT;
    public DateTimeOffset? ReviewAt => Completed == MEMORY_STEP ? MemorizedAt?.AddDays(REVIEW_DAYS) : null;

    public RepertoireProgress Advance(DateTimeOffset now)
    {
        if (Ready || (Completed == MEMORY_STEP && !(ReviewAt <= now)))
        {
            return this;
        }

        return new RepertoireProgress(Completed + 1, Completed + 1 == MEMORY_STEP ? now : MemorizedAt);
    }

    public RepertoireProgress Undo() =>
        new(Math.Max(0, Completed - 1), Ready ? MemorizedAt : null);
}
