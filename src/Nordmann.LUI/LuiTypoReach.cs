namespace Nordmann.LUI;

/// <summary>
/// How far into a word a typo is corrected (ADR-0095): the typo dictionary holds the beginnings of every word up to this many
/// letters, and an error behind the last of them is not corrected. An <b>enumeration, not a number</b>, as
/// <see cref="LuiTypoDistance"/> is: the dictionary grows with every letter, so the steps are the ones that were measured.
/// <para>
/// The reach belongs to the <b>index</b>, beside the distance: <c>TypoTolerance().TypoReach(reach)</c> in its definition. It is
/// part of the stored definition, so an index that is opened again builds the dictionary it had; an index that is created
/// again with another reach is another definition, as with another distance.
/// </para>
/// <para>
/// What the steps cost is measured, not promised, and on one word list (685,829 German words, 380,875 of them longer than ten
/// letters) — the numbers stand in <c>docs/typo-dictionary.md</c>. A list of short words pays little for a longer reach: a
/// word only has the beginnings it has.
/// </para>
/// </summary>
public enum LuiTypoReach
{
    /// <summary>
    /// The first ten letters of a word — the default, and what every index had before the setting. An error in the eleventh
    /// letter or behind it is not corrected.
    /// </summary>
    TenLetters = 10,

    /// <summary>
    /// The first twelve letters. Measured with one error: about a third more memory than <see cref="TenLetters"/> (177 to 185 MB
    /// against 130 to 138 MB) and a fifth to two fifths more time for the build; 61 per cent of the errors in the letters 11 and 12 were corrected.
    /// </summary>
    TwelveLetters = 12,

    /// <summary>
    /// The first fifteen letters. Measured with one error: about half more memory than <see cref="TenLetters"/> (203 to 212 MB) and
    /// two fifths more time for the build; 99.7 per cent of the errors in the letters 11 and 12 and 78 per cent of those in
    /// the letters 13 to 15 were corrected. More than the budget of ADR-0020 allows, as two errors are.
    /// </summary>
    FifteenLetters = 15,
}
