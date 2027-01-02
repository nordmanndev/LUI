using Nordmann.LUI.Storage;

namespace Nordmann.LUI.Indexes;

/// <summary>
/// Where the typo dictionary of an index reads its words from: the statement its content source gives
/// (<see cref="Schema.SourceStatements.Texts"/>, <c>(text, weight)</c>).
/// </summary>
internal static class TypoSource
{
    /// <summary>The texts and weights of the index, one row at a time, on a connection of their own.</summary>
    internal static IEnumerable<(string Text, int Weight)> Read(Database database, string sql)
    {
        database.Seams.TypoTextsReading?.Invoke(true);
        try
        {
            using var connection = database.OpenReadConnection();
            using var command = Sql.Command(connection, transaction: null, sql);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                yield return (reader.GetString(0), reader.GetInt32(1));
            }
        }
        finally
        {
            database.Seams.TypoTextsReading?.Invoke(false);
        }
    }
}
