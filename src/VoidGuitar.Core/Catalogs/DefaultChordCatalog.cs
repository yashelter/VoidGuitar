using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Core.Catalogs;

/// <summary>
/// Built-in starter chord catalog containing 35 essential open, barre, 7th, sus, and power chords
/// with multiple verified fingering shapes, intervals, and Russian/English names.
/// </summary>
public static class DefaultChordCatalog
{
    public static IReadOnlyList<Chord> All { get; } = BuildChords();

    public static IReadOnlyList<Chord> GetAll() => All;

    public static Chord? FindById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(c => string.Equals(c.Id, NormalizeSymbol(id), StringComparison.OrdinalIgnoreCase));

    public static Chord? FindBySymbol(string? symbol) =>
        string.IsNullOrWhiteSpace(symbol)
            ? null
            : All.FirstOrDefault(c => string.Equals(c.Symbol, NormalizeSymbol(symbol), StringComparison.OrdinalIgnoreCase));

    public static string NormalizeSymbol(string symbol)
    {
        string trimmed = symbol.Trim();
        return trimmed.StartsWith('H') || trimmed.StartsWith('h') ? "B" + trimmed[1..] : trimmed;
    }

    private static IReadOnlyList<Chord> BuildChords()
    {
        var list = new List<Chord>
        {
            CreateChord(
                "C", "До мажор", "C Major", ChordType.Major, PitchClass.C,
                [PitchClass.C, PitchClass.E, PitchClass.G], ["1", "3", "5"], difficulty: 1, sortOrder: 1,
                shapes:
                [
                    Shape("C", "C-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, 3, FingerNumber.Ring, isRoot: true),
                            P(4, 2, FingerNumber.Middle),
                            P(3, 0),
                            P(2, 1, FingerNumber.Index, isRoot: true),
                            P(1, 0)
                        ]),
                    Shape("C", "C-barre-3", "Баррэ на III ладу (форма A)", 2, 3, true, 3,
                        [
                            P(6, -1),
                            P(5, 3, FingerNumber.Index, isRoot: true),
                            P(4, 5, FingerNumber.Middle),
                            P(3, 5, FingerNumber.Ring, isRoot: true),
                            P(2, 5, FingerNumber.Pinky),
                            P(1, 3, FingerNumber.Index)
                        ],
                        [new BarreDefinition(3, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "D", "Ре мажор", "D Major", ChordType.Major, PitchClass.D,
                [PitchClass.D, PitchClass.FSharp, PitchClass.A], ["1", "3", "5"], difficulty: 1, sortOrder: 2,
                shapes:
                [
                    Shape("D", "D-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, -1),
                            P(4, 0, isRoot: true),
                            P(3, 2, FingerNumber.Index),
                            P(2, 3, FingerNumber.Ring, isRoot: true),
                            P(1, 2, FingerNumber.Middle)
                        ]),
                    Shape("D", "D-barre-5", "Баррэ на V ладу (форма A)", 2, 5, true, 3,
                        [
                            P(6, -1),
                            P(5, 5, FingerNumber.Index, isRoot: true),
                            P(4, 7, FingerNumber.Middle),
                            P(3, 7, FingerNumber.Ring, isRoot: true),
                            P(2, 7, FingerNumber.Pinky),
                            P(1, 5, FingerNumber.Index)
                        ],
                        [new BarreDefinition(5, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Dm", "Ре минор", "D Minor", ChordType.Minor, PitchClass.D,
                [PitchClass.D, PitchClass.F, PitchClass.A], ["1", "b3", "5"], difficulty: 1, sortOrder: 3,
                shapes:
                [
                    Shape("Dm", "Dm-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, -1),
                            P(4, 0, isRoot: true),
                            P(3, 2, FingerNumber.Middle),
                            P(2, 3, FingerNumber.Ring, isRoot: true),
                            P(1, 1, FingerNumber.Index)
                        ]),
                    Shape("Dm", "Dm-barre-5", "Баррэ на V ладу (форма Am)", 2, 5, true, 3,
                        [
                            P(6, -1),
                            P(5, 5, FingerNumber.Index, isRoot: true),
                            P(4, 7, FingerNumber.Ring),
                            P(3, 7, FingerNumber.Pinky, isRoot: true),
                            P(2, 6, FingerNumber.Middle),
                            P(1, 5, FingerNumber.Index)
                        ],
                        [new BarreDefinition(5, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "E", "Ми мажор", "E Major", ChordType.Major, PitchClass.E,
                [PitchClass.E, PitchClass.GSharp, PitchClass.B], ["1", "3", "5"], difficulty: 1, sortOrder: 4,
                shapes:
                [
                    Shape("E", "E-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, 0, isRoot: true),
                            P(5, 2, FingerNumber.Middle),
                            P(4, 2, FingerNumber.Ring, isRoot: true),
                            P(3, 1, FingerNumber.Index),
                            P(2, 0),
                            P(1, 0, isRoot: true)
                        ]),
                    Shape("E", "E-barre-7", "Баррэ на VII ладу (форма A)", 2, 7, true, 3,
                        [
                            P(6, -1),
                            P(5, 7, FingerNumber.Index, isRoot: true),
                            P(4, 9, FingerNumber.Middle),
                            P(3, 9, FingerNumber.Ring, isRoot: true),
                            P(2, 9, FingerNumber.Pinky),
                            P(1, 7, FingerNumber.Index)
                        ],
                        [new BarreDefinition(7, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Em", "Ми минор", "E Minor", ChordType.Minor, PitchClass.E,
                [PitchClass.E, PitchClass.G, PitchClass.B], ["1", "b3", "5"], difficulty: 1, sortOrder: 5,
                shapes:
                [
                    Shape("Em", "Em-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, 0, isRoot: true),
                            P(5, 2, FingerNumber.Middle),
                            P(4, 2, FingerNumber.Ring, isRoot: true),
                            P(3, 0),
                            P(2, 0),
                            P(1, 0, isRoot: true)
                        ]),
                    Shape("Em", "Em-barre-7", "Баррэ на VII ладу (форма Am)", 2, 7, true, 3,
                        [
                            P(6, -1),
                            P(5, 7, FingerNumber.Index, isRoot: true),
                            P(4, 9, FingerNumber.Ring),
                            P(3, 9, FingerNumber.Pinky, isRoot: true),
                            P(2, 8, FingerNumber.Middle),
                            P(1, 7, FingerNumber.Index)
                        ],
                        [new BarreDefinition(7, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "F", "Фа мажор", "F Major", ChordType.Major, PitchClass.F,
                [PitchClass.F, PitchClass.A, PitchClass.C], ["1", "3", "5"], difficulty: 3, sortOrder: 6,
                shapes:
                [
                    Shape("F", "F-barre-1", "Полное баррэ на I ладу (форма E)", 1, 1, true, 3,
                        [
                            P(6, 1, FingerNumber.Index, isRoot: true),
                            P(5, 3, FingerNumber.Ring),
                            P(4, 3, FingerNumber.Pinky, isRoot: true),
                            P(3, 2, FingerNumber.Middle),
                            P(2, 1, FingerNumber.Index),
                            P(1, 1, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(1, 6, 1, FingerNumber.Index)]),
                    Shape("F", "F-mini-barre", "Упрощённое малое баррэ (4 струны)", 2, 1, true, 2,
                        [
                            P(6, -1),
                            P(5, -1),
                            P(4, 3, FingerNumber.Ring, isRoot: true),
                            P(3, 2, FingerNumber.Middle),
                            P(2, 1, FingerNumber.Index),
                            P(1, 1, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(1, 2, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "G", "Соль мажор", "G Major", ChordType.Major, PitchClass.G,
                [PitchClass.G, PitchClass.B, PitchClass.D], ["1", "3", "5"], difficulty: 1, sortOrder: 7,
                shapes:
                [
                    Shape("G", "G-open-3", "Открытая аппликатура (3 пальца)", 1, 1, false, 1,
                        [
                            P(6, 3, FingerNumber.Middle, isRoot: true),
                            P(5, 2, FingerNumber.Index),
                            P(4, 0),
                            P(3, 0, isRoot: true),
                            P(2, 0),
                            P(1, 3, FingerNumber.Ring, isRoot: true)
                        ]),
                    Shape("G", "G-open-4", "Открытая аппликатура (4 пальца)", 2, 1, false, 2,
                        [
                            P(6, 3, FingerNumber.Middle, isRoot: true),
                            P(5, 2, FingerNumber.Index),
                            P(4, 0),
                            P(3, 0, isRoot: true),
                            P(2, 3, FingerNumber.Ring),
                            P(1, 3, FingerNumber.Pinky, isRoot: true)
                        ]),
                    Shape("G", "G-barre-3", "Баррэ на III ладу (форма E)", 3, 3, true, 3,
                        [
                            P(6, 3, FingerNumber.Index, isRoot: true),
                            P(5, 5, FingerNumber.Ring),
                            P(4, 5, FingerNumber.Pinky, isRoot: true),
                            P(3, 4, FingerNumber.Middle),
                            P(2, 3, FingerNumber.Index),
                            P(1, 3, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(3, 6, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "A", "Ля мажор", "A Major", ChordType.Major, PitchClass.A,
                [PitchClass.A, PitchClass.CSharp, PitchClass.E], ["1", "3", "5"], difficulty: 1, sortOrder: 8,
                shapes:
                [
                    Shape("A", "A-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, 0, isRoot: true),
                            P(4, 2, FingerNumber.Index),
                            P(3, 2, FingerNumber.Middle, isRoot: true),
                            P(2, 2, FingerNumber.Ring),
                            P(1, 0)
                        ]),
                    Shape("A", "A-barre-5", "Баррэ на V ладу (форма E)", 2, 5, true, 3,
                        [
                            P(6, 5, FingerNumber.Index, isRoot: true),
                            P(5, 7, FingerNumber.Ring),
                            P(4, 7, FingerNumber.Pinky, isRoot: true),
                            P(3, 6, FingerNumber.Middle),
                            P(2, 5, FingerNumber.Index),
                            P(1, 5, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(5, 6, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Am", "Ля минор", "A Minor", ChordType.Minor, PitchClass.A,
                [PitchClass.A, PitchClass.C, PitchClass.E], ["1", "b3", "5"], difficulty: 1, sortOrder: 9,
                shapes:
                [
                    Shape("Am", "Am-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, 0, isRoot: true),
                            P(4, 2, FingerNumber.Middle),
                            P(3, 2, FingerNumber.Ring, isRoot: true),
                            P(2, 1, FingerNumber.Index),
                            P(1, 0)
                        ]),
                    Shape("Am", "Am-barre-5", "Баррэ на V ладу (форма Em)", 2, 5, true, 3,
                        [
                            P(6, 5, FingerNumber.Index, isRoot: true),
                            P(5, 7, FingerNumber.Ring),
                            P(4, 7, FingerNumber.Pinky, isRoot: true),
                            P(3, 5, FingerNumber.Index),
                            P(2, 5, FingerNumber.Index),
                            P(1, 5, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(5, 6, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Bm", "Си минор", "B Minor", ChordType.Minor, PitchClass.B,
                [PitchClass.B, PitchClass.D, PitchClass.FSharp], ["1", "b3", "5"], difficulty: 3, sortOrder: 10,
                shapes:
                [
                    Shape("Bm", "Bm-barre-2", "Баррэ на II ладу (форма Am)", 1, 2, true, 3,
                        [
                            P(6, -1),
                            P(5, 2, FingerNumber.Index, isRoot: true),
                            P(4, 4, FingerNumber.Ring),
                            P(3, 4, FingerNumber.Pinky, isRoot: true),
                            P(2, 3, FingerNumber.Middle),
                            P(1, 2, FingerNumber.Index)
                        ],
                        [new BarreDefinition(2, 5, 1, FingerNumber.Index)]),
                    Shape("Bm", "Bm-barre-7", "Баррэ на VII ладу (форма Em)", 2, 7, true, 4,
                        [
                            P(6, 7, FingerNumber.Index, isRoot: true),
                            P(5, 9, FingerNumber.Ring),
                            P(4, 9, FingerNumber.Pinky, isRoot: true),
                            P(3, 7, FingerNumber.Index),
                            P(2, 7, FingerNumber.Index),
                            P(1, 7, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(7, 6, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "A7", "Ля септаккорд", "A Dominant 7", ChordType.Dominant7, PitchClass.A,
                [PitchClass.A, PitchClass.CSharp, PitchClass.E, PitchClass.G], ["1", "3", "5", "b7"], difficulty: 2, sortOrder: 11,
                shapes:
                [
                    Shape("A7", "A7-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, 0, isRoot: true),
                            P(4, 2, FingerNumber.Middle),
                            P(3, 0),
                            P(2, 2, FingerNumber.Ring),
                            P(1, 0)
                        ]),
                    Shape("A7", "A7-barre-5", "Баррэ на V ладу (форма E7)", 2, 5, true, 3,
                        [
                            P(6, 5, FingerNumber.Index, isRoot: true),
                            P(5, 7, FingerNumber.Ring),
                            P(4, 5, FingerNumber.Index),
                            P(3, 6, FingerNumber.Middle),
                            P(2, 5, FingerNumber.Index),
                            P(1, 5, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(5, 6, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "B7", "Си септаккорд", "B Dominant 7", ChordType.Dominant7, PitchClass.B,
                [PitchClass.B, PitchClass.DSharp, PitchClass.FSharp, PitchClass.A], ["1", "3", "5", "b7"], difficulty: 2, sortOrder: 12,
                shapes:
                [
                    Shape("B7", "B7-open", "Открытая аппликатура", 1, 1, false, 2,
                        [
                            P(6, -1),
                            P(5, 2, FingerNumber.Middle, isRoot: true),
                            P(4, 1, FingerNumber.Index),
                            P(3, 2, FingerNumber.Ring),
                            P(2, 0, isRoot: true),
                            P(1, 2, FingerNumber.Pinky)
                        ]),
                    Shape("B7", "B7-barre-2", "Баррэ на II ладу (форма A7)", 2, 2, true, 3,
                        [
                            P(6, -1),
                            P(5, 2, FingerNumber.Index, isRoot: true),
                            P(4, 4, FingerNumber.Ring),
                            P(3, 2, FingerNumber.Index),
                            P(2, 4, FingerNumber.Pinky),
                            P(1, 2, FingerNumber.Index)
                        ],
                        [new BarreDefinition(2, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "C7", "До септаккорд", "C Dominant 7", ChordType.Dominant7, PitchClass.C,
                [PitchClass.C, PitchClass.E, PitchClass.G, PitchClass.ASharp], ["1", "3", "5", "b7"], difficulty: 2, sortOrder: 13,
                shapes:
                [
                    Shape("C7", "C7-open", "Открытая аппликатура", 1, 1, false, 2,
                        [
                            P(6, -1),
                            P(5, 3, FingerNumber.Ring, isRoot: true),
                            P(4, 2, FingerNumber.Middle),
                            P(3, 3, FingerNumber.Pinky),
                            P(2, 1, FingerNumber.Index, isRoot: true),
                            P(1, 0)
                        ]),
                    Shape("C7", "C7-barre-3", "Баррэ на III ладу (форма A7)", 2, 3, true, 3,
                        [
                            P(6, -1),
                            P(5, 3, FingerNumber.Index, isRoot: true),
                            P(4, 5, FingerNumber.Ring),
                            P(3, 3, FingerNumber.Index),
                            P(2, 5, FingerNumber.Pinky),
                            P(1, 3, FingerNumber.Index)
                        ],
                        [new BarreDefinition(3, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "D7", "Ре септаккорд", "D Dominant 7", ChordType.Dominant7, PitchClass.D,
                [PitchClass.D, PitchClass.FSharp, PitchClass.A, PitchClass.C], ["1", "3", "5", "b7"], difficulty: 2, sortOrder: 14,
                shapes:
                [
                    Shape("D7", "D7-open", "Открытая аппликатура", 1, 1, false, 2,
                        [
                            P(6, -1),
                            P(5, -1),
                            P(4, 0, isRoot: true),
                            P(3, 2, FingerNumber.Middle),
                            P(2, 1, FingerNumber.Index),
                            P(1, 2, FingerNumber.Ring)
                        ]),
                    Shape("D7", "D7-barre-5", "Баррэ на V ладу (форма A7)", 2, 5, true, 3,
                        [
                            P(6, -1),
                            P(5, 5, FingerNumber.Index, isRoot: true),
                            P(4, 7, FingerNumber.Ring),
                            P(3, 5, FingerNumber.Index),
                            P(2, 7, FingerNumber.Pinky),
                            P(1, 5, FingerNumber.Index)
                        ],
                        [new BarreDefinition(5, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "E7", "Ми септаккорд", "E Dominant 7", ChordType.Dominant7, PitchClass.E,
                [PitchClass.E, PitchClass.GSharp, PitchClass.B, PitchClass.D], ["1", "3", "5", "b7"], difficulty: 1, sortOrder: 15,
                shapes:
                [
                    Shape("E7", "E7-open-2", "Открытая аппликатура (2 пальца)", 1, 1, false, 1,
                        [
                            P(6, 0, isRoot: true),
                            P(5, 2, FingerNumber.Middle),
                            P(4, 0),
                            P(3, 1, FingerNumber.Index),
                            P(2, 0),
                            P(1, 0, isRoot: true)
                        ]),
                    Shape("E7", "E7-open-4", "Открытая аппликатура (4 пальца)", 2, 1, false, 2,
                        [
                            P(6, 0, isRoot: true),
                            P(5, 2, FingerNumber.Middle),
                            P(4, 2, FingerNumber.Ring, isRoot: true),
                            P(3, 1, FingerNumber.Index),
                            P(2, 3, FingerNumber.Pinky),
                            P(1, 0, isRoot: true)
                        ])
                ]),

            CreateChord(
                "G7", "Соль септаккорд", "G Dominant 7", ChordType.Dominant7, PitchClass.G,
                [PitchClass.G, PitchClass.B, PitchClass.D, PitchClass.F], ["1", "3", "5", "b7"], difficulty: 2, sortOrder: 16,
                shapes:
                [
                    Shape("G7", "G7-open", "Открытая аппликатура", 1, 1, false, 2,
                        [
                            P(6, 3, FingerNumber.Ring, isRoot: true),
                            P(5, 2, FingerNumber.Middle),
                            P(4, 0),
                            P(3, 0, isRoot: true),
                            P(2, 0),
                            P(1, 1, FingerNumber.Index)
                        ]),
                    Shape("G7", "G7-barre-3", "Баррэ на III ладу (форма E7)", 2, 3, true, 3,
                        [
                            P(6, 3, FingerNumber.Index, isRoot: true),
                            P(5, 5, FingerNumber.Ring),
                            P(4, 3, FingerNumber.Index),
                            P(3, 4, FingerNumber.Middle),
                            P(2, 3, FingerNumber.Index),
                            P(1, 3, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(3, 6, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Am7", "Ля минорный септаккорд", "A Minor 7", ChordType.Minor7, PitchClass.A,
                [PitchClass.A, PitchClass.C, PitchClass.E, PitchClass.G], ["1", "b3", "5", "b7"], difficulty: 1, sortOrder: 17,
                shapes:
                [
                    Shape("Am7", "Am7-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, 0, isRoot: true),
                            P(4, 2, FingerNumber.Middle),
                            P(3, 0),
                            P(2, 1, FingerNumber.Index),
                            P(1, 0)
                        ]),
                    Shape("Am7", "Am7-barre-5", "Баррэ на V ладу (форма Em7)", 2, 5, true, 3,
                        [
                            P(6, 5, FingerNumber.Index, isRoot: true),
                            P(5, 7, FingerNumber.Ring),
                            P(4, 5, FingerNumber.Index),
                            P(3, 5, FingerNumber.Index),
                            P(2, 5, FingerNumber.Index),
                            P(1, 5, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(5, 6, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Dm7", "Ре минорный септаккорд", "D Minor 7", ChordType.Minor7, PitchClass.D,
                [PitchClass.D, PitchClass.F, PitchClass.A, PitchClass.C], ["1", "b3", "5", "b7"], difficulty: 2, sortOrder: 18,
                shapes:
                [
                    Shape("Dm7", "Dm7-open", "Открытая аппликатура (малое баррэ)", 1, 1, true, 2,
                        [
                            P(6, -1),
                            P(5, -1),
                            P(4, 0, isRoot: true),
                            P(3, 2, FingerNumber.Middle),
                            P(2, 1, FingerNumber.Index),
                            P(1, 1, FingerNumber.Index)
                        ],
                        [new BarreDefinition(1, 2, 1, FingerNumber.Index)]),
                    Shape("Dm7", "Dm7-barre-5", "Баррэ на V ладу (форма Am7)", 2, 5, true, 3,
                        [
                            P(6, -1),
                            P(5, 5, FingerNumber.Index, isRoot: true),
                            P(4, 7, FingerNumber.Ring),
                            P(3, 5, FingerNumber.Index),
                            P(2, 6, FingerNumber.Middle),
                            P(1, 5, FingerNumber.Index)
                        ],
                        [new BarreDefinition(5, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Em7", "Ми минорный септаккорд", "E Minor 7", ChordType.Minor7, PitchClass.E,
                [PitchClass.E, PitchClass.G, PitchClass.B, PitchClass.D], ["1", "b3", "5", "b7"], difficulty: 1, sortOrder: 19,
                shapes:
                [
                    Shape("Em7", "Em7-open-1", "Открытая аппликатура (1 палец)", 1, 1, false, 1,
                        [
                            P(6, 0, isRoot: true),
                            P(5, 2, FingerNumber.Index),
                            P(4, 0),
                            P(3, 0),
                            P(2, 0),
                            P(1, 0, isRoot: true)
                        ]),
                    Shape("Em7", "Em7-open-4", "Открытая аппликатура (4 пальца)", 2, 1, false, 2,
                        [
                            P(6, 0, isRoot: true),
                            P(5, 2, FingerNumber.Index),
                            P(4, 2, FingerNumber.Middle, isRoot: true),
                            P(3, 0),
                            P(2, 3, FingerNumber.Ring),
                            P(1, 3, FingerNumber.Pinky)
                        ])
                ]),

            CreateChord(
                "Cmaj7", "До большой мажорный септаккорд", "C Major 7", ChordType.Major7, PitchClass.C,
                [PitchClass.C, PitchClass.E, PitchClass.G, PitchClass.B], ["1", "3", "5", "7"], difficulty: 1, sortOrder: 20,
                shapes:
                [
                    Shape("Cmaj7", "Cmaj7-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, 3, FingerNumber.Ring, isRoot: true),
                            P(4, 2, FingerNumber.Middle),
                            P(3, 0),
                            P(2, 0),
                            P(1, 0)
                        ]),
                    Shape("Cmaj7", "Cmaj7-barre-3", "Баррэ на III ладу (форма Amaj7)", 2, 3, true, 3,
                        [
                            P(6, -1),
                            P(5, 3, FingerNumber.Index, isRoot: true),
                            P(4, 5, FingerNumber.Ring),
                            P(3, 4, FingerNumber.Middle),
                            P(2, 5, FingerNumber.Pinky),
                            P(1, 3, FingerNumber.Index)
                        ],
                        [new BarreDefinition(3, 5, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Fmaj7", "Фа большой мажорный септаккорд", "F Major 7", ChordType.Major7, PitchClass.F,
                [PitchClass.F, PitchClass.A, PitchClass.C, PitchClass.E], ["1", "3", "5", "7"], difficulty: 2, sortOrder: 21,
                shapes:
                [
                    Shape("Fmaj7", "Fmaj7-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, -1),
                            P(4, 3, FingerNumber.Ring, isRoot: true),
                            P(3, 2, FingerNumber.Middle),
                            P(2, 1, FingerNumber.Index),
                            P(1, 0)
                        ]),
                    Shape("Fmaj7", "Fmaj7-thumb", "Полный вариант с большим пальцем (T)", 2, 1, false, 3,
                        [
                            P(6, 1, FingerNumber.Thumb, isRoot: true),
                            P(5, 3, FingerNumber.Ring),
                            P(4, 3, FingerNumber.Pinky, isRoot: true),
                            P(3, 2, FingerNumber.Middle),
                            P(2, 1, FingerNumber.Index),
                            P(1, 0)
                        ])
                ]),

            CreateChord(
                "F#m", "Фа-диез минор", "F# Minor", ChordType.Minor, PitchClass.FSharp,
                [PitchClass.FSharp, PitchClass.A, PitchClass.CSharp], ["1", "b3", "5"], difficulty: 3, sortOrder: 22,
                shapes:
                [
                    Shape("F#m", "F#m-barre-2", "Баррэ на II ладу (форма Em)", 1, 2, true, 3,
                        [
                            P(6, 2, FingerNumber.Index, isRoot: true),
                            P(5, 4, FingerNumber.Ring),
                            P(4, 4, FingerNumber.Pinky, isRoot: true),
                            P(3, 2, FingerNumber.Index),
                            P(2, 2, FingerNumber.Index),
                            P(1, 2, FingerNumber.Index, isRoot: true)
                        ],
                        [new BarreDefinition(2, 6, 1, FingerNumber.Index)])
                ]),

            CreateChord(
                "Asus2", "Ля сас-два", "A Suspended 2", ChordType.Sus2, PitchClass.A,
                [PitchClass.A, PitchClass.B, PitchClass.E], ["1", "2", "5"], difficulty: 1, sortOrder: 23,
                shapes:
                [
                    Shape("Asus2", "Asus2-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, 0, isRoot: true),
                            P(4, 2, FingerNumber.Index),
                            P(3, 2, FingerNumber.Middle, isRoot: true),
                            P(2, 0),
                            P(1, 0)
                        ])
                ]),

            CreateChord(
                "Dsus4", "Ре сас-четыре", "D Suspended 4", ChordType.Sus4, PitchClass.D,
                [PitchClass.D, PitchClass.G, PitchClass.A], ["1", "4", "5"], difficulty: 1, sortOrder: 24,
                shapes:
                [
                    Shape("Dsus4", "Dsus4-open", "Открытая аппликатура", 1, 1, false, 1,
                        [
                            P(6, -1),
                            P(5, -1),
                            P(4, 0, isRoot: true),
                            P(3, 2, FingerNumber.Index),
                            P(2, 3, FingerNumber.Ring, isRoot: true),
                            P(1, 3, FingerNumber.Pinky)
                        ])
                ]),

            CreateChord(
                "E5", "Ми квинтаккорд", "E Power Chord", ChordType.Power, PitchClass.E,
                [PitchClass.E, PitchClass.B], ["1", "5"], difficulty: 1, sortOrder: 25,
                shapes:
                [
                    Shape("E5", "E5-open", "Открытый квинтаккорд", 1, 1, false, 1,
                        [
                            P(6, 0, isRoot: true),
                            P(5, 2, FingerNumber.Index),
                            P(4, 2, FingerNumber.Middle, isRoot: true),
                            P(3, -1),
                            P(2, -1),
                            P(1, -1)
                        ])
                ]),

            CreateChord("B", "Си мажор", "B Major", ChordType.Major, PitchClass.B,
                [PitchClass.B, PitchClass.DSharp, PitchClass.FSharp], ["1", "3", "5"], difficulty: 3, sortOrder: 26,
                [Shape("B", "B-standard", "Основная", 1, 2, true, 3,
                    [P(6, -1), P(5, 2, FingerNumber.Index, isRoot: true), P(4, 4, FingerNumber.Middle),
                     P(3, 4, FingerNumber.Ring, isRoot: true), P(2, 4, FingerNumber.Pinky), P(1, 2, FingerNumber.Index)], [new BarreDefinition(2, 5, 1, FingerNumber.Index)])]),

            CreateChord("Bb", "Си-бемоль мажор", "Bb Major", ChordType.Major, PitchClass.ASharp,
                [PitchClass.ASharp, PitchClass.D, PitchClass.F], ["1", "3", "5"], difficulty: 3, sortOrder: 27,
                [Shape("Bb", "Bb-standard", "Основная", 1, 1, true, 3,
                    [P(6, -1), P(5, 1, FingerNumber.Index, isRoot: true), P(4, 3, FingerNumber.Middle),
                     P(3, 3, FingerNumber.Ring, isRoot: true), P(2, 3, FingerNumber.Pinky), P(1, 1, FingerNumber.Index)], [new BarreDefinition(1, 5, 1, FingerNumber.Index)])]),

            CreateChord("Cm", "До минор", "Cm Minor", ChordType.Minor, PitchClass.C,
                [PitchClass.C, PitchClass.DSharp, PitchClass.G], ["1", "b3", "5"], difficulty: 3, sortOrder: 28,
                [Shape("Cm", "Cm-standard", "Основная", 1, 3, true, 3,
                    [P(6, -1), P(5, 3, FingerNumber.Index, isRoot: true), P(4, 5, FingerNumber.Ring),
                     P(3, 5, FingerNumber.Pinky, isRoot: true), P(2, 4, FingerNumber.Middle), P(1, 3, FingerNumber.Index)], [new BarreDefinition(3, 5, 1, FingerNumber.Index)])]),

            CreateChord("Gm", "Соль минор", "Gm Minor", ChordType.Minor, PitchClass.G,
                [PitchClass.G, PitchClass.ASharp, PitchClass.D], ["1", "b3", "5"], difficulty: 3, sortOrder: 29,
                [Shape("Gm", "Gm-standard", "Основная", 1, 3, true, 3,
                    [P(6, 3, FingerNumber.Index, isRoot: true), P(5, 5, FingerNumber.Ring), P(4, 5, FingerNumber.Pinky, isRoot: true),
                     P(3, 3, FingerNumber.Index), P(2, 3, FingerNumber.Index), P(1, 3, FingerNumber.Index, isRoot: true)], [new BarreDefinition(3, 6, 1, FingerNumber.Index)])]),

            CreateChord("C#m", "До-диез минор", "C#m Minor", ChordType.Minor, PitchClass.CSharp,
                [PitchClass.CSharp, PitchClass.E, PitchClass.GSharp], ["1", "b3", "5"], difficulty: 3, sortOrder: 30,
                [Shape("C#m", "C#m-standard", "Основная", 1, 4, true, 3,
                    [P(6, -1), P(5, 4, FingerNumber.Index, isRoot: true), P(4, 6, FingerNumber.Ring),
                     P(3, 6, FingerNumber.Pinky, isRoot: true), P(2, 5, FingerNumber.Middle), P(1, 4, FingerNumber.Index)], [new BarreDefinition(4, 5, 1, FingerNumber.Index)])]),

            CreateChord("Cadd9", "До мажор с ноной", "Cadd9 Add9", ChordType.Add9, PitchClass.C,
                [PitchClass.C, PitchClass.E, PitchClass.G, PitchClass.D], ["1", "3", "5", "9"], difficulty: 1, sortOrder: 31,
                [Shape("Cadd9", "Cadd9-standard", "Основная", 1, 1, false, 1,
                    [P(6, -1), P(5, 3, FingerNumber.Middle, isRoot: true), P(4, 2, FingerNumber.Index),
                     P(3, 0), P(2, 3, FingerNumber.Ring), P(1, 3, FingerNumber.Pinky)])]),

            CreateChord("Asus4", "Ля с задержанием", "Asus4 Sus4", ChordType.Sus4, PitchClass.A,
                [PitchClass.A, PitchClass.D, PitchClass.E], ["1", "4", "5"], difficulty: 1, sortOrder: 32,
                [Shape("Asus4", "Asus4-standard", "Основная", 1, 1, false, 1,
                    [P(6, -1), P(5, 0, isRoot: true), P(4, 2, FingerNumber.Index),
                     P(3, 2, FingerNumber.Middle, isRoot: true), P(2, 3, FingerNumber.Ring), P(1, 0)])]),

            CreateChord("A5", "Ля-квинта", "A5 Power", ChordType.Power, PitchClass.A,
                [PitchClass.A, PitchClass.E], ["1", "5"], difficulty: 1, sortOrder: 33,
                [Shape("A5", "A5-standard", "Основная", 1, 1, false, 1,
                    [P(6, -1), P(5, 0, isRoot: true), P(4, 2, FingerNumber.Index),
                     P(3, 2, FingerNumber.Middle, isRoot: true), P(2, -1), P(1, -1)])]),

            CreateChord("D5", "Ре-квинта", "D5 Power", ChordType.Power, PitchClass.D,
                [PitchClass.D, PitchClass.A], ["1", "5"], difficulty: 1, sortOrder: 34,
                [Shape("D5", "D5-standard", "Основная", 1, 1, false, 1,
                    [P(6, -1), P(5, -1), P(4, 0, isRoot: true),
                     P(3, 2, FingerNumber.Index), P(2, 3, FingerNumber.Middle, isRoot: true), P(1, -1)])]),

            CreateChord("G5", "Соль-квинта", "G5 Power", ChordType.Power, PitchClass.G,
                [PitchClass.G, PitchClass.D], ["1", "5"], difficulty: 1, sortOrder: 35,
                [Shape("G5", "G5-standard", "Основная", 1, 1, false, 1,
                    [P(6, 3, FingerNumber.Index, isRoot: true), P(5, 5, FingerNumber.Ring), P(4, 5, FingerNumber.Pinky, isRoot: true),
                     P(3, -1), P(2, -1), P(1, -1)])])
        };

        return list;
    }

    private static Chord CreateChord(
        string symbol,
        string russianName,
        string englishName,
        ChordType type,
        PitchClass rootNote,
        List<PitchClass> notes,
        List<string> intervalFormula,
        int difficulty,
        int sortOrder,
        List<ChordShape> shapes) =>
        new()
        {
            Id = symbol,
            Symbol = symbol,
            RussianName = russianName,
            EnglishName = englishName,
            Type = type,
            RootNote = rootNote,
            Notes = notes,
            IntervalFormula = intervalFormula,
            Difficulty = difficulty,
            IsCustom = false,
            SortOrder = sortOrder,
            Shapes = shapes
        };

    private static ChordShape Shape(
        string chordId,
        string shapeId,
        string name,
        int variantIndex,
        int startingFret,
        bool isBarre,
        int difficulty,
        List<StringFretFinger> positions,
        List<BarreDefinition>? barres = null) =>
        new()
        {
            Id = shapeId,
            ChordId = chordId,
            Name = name,
            VariantIndex = variantIndex,
            StartingFret = startingFret,
            IsBarre = isBarre,
            Difficulty = difficulty,
            Positions = positions,
            Barres = barres ?? []
        };

    private static StringFretFinger P(
        int stringNumber,
        int fret,
        FingerNumber finger = FingerNumber.None,
        bool isRoot = false) =>
        new(stringNumber, fret, finger, isRoot);
}
