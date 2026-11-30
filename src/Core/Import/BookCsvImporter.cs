using System.Globalization;
using System.Text;
using Core.Records;

namespace Core.Import;

public static class BookCsvImporter
{
    private const char Separator = ';';

    // onSkipped (лаб. 6, дод. завдання 2): викликач дізнається про пропущений рядок одразу, а не лише з Errors наприкінці.
    public static ImportResult<BookRecord> Load(string path, Action<string>? onSkipped = null)
    {
        var items = new List<BookRecord>();
        var errors = new List<string>();

        void Skip(string reason)
        {
            errors.Add(reason);
            onSkipped?.Invoke(reason);
        }

        string[] lines = File.ReadAllLines(path, Encoding.UTF8);

        for (int i = 0; i < lines.Length; i++)
        {
            int number = i + 1;
            string line = lines[i];

            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
                continue;

            if (number == 1 && line.StartsWith("id", StringComparison.OrdinalIgnoreCase))
                continue;

            switch (ParseLine(line))
            {
                case ParseOk ok:
                    items.Add(ok.Value);
                    break;
                case ParseFailed failed:
                    Skip($"рядок {number}: {failed.Reason}");
                    break;
            }
        }

        return new ImportResult<BookRecord>(items, errors);
    }

    private static ParseOutcome ParseLine(string line)
    {
        string[] parts = line.Split(Separator, StringSplitOptions.TrimEntries);

        return parts switch
        {
            { Length: < 4 } => new ParseFailed($"очікую щонайменше 4 колонки, отримав {parts.Length}"),
            ["", ..] => new ParseFailed("ID порожній"),
            [_, "", _, _, ..] or [_, _, "", _, ..] => new ParseFailed("ISBN або назва порожні"),
            [_, _, _, var yearStr, ..] when !int.TryParse(yearStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) || y < 1450 || y > DateTime.Now.Year
                => new ParseFailed($"рік '{yearStr}' не є цілим числом або виходить за допустимі межі (1450..{DateTime.Now.Year})"),
            [var id, var isbn, var title, var yearStr]
                => new ParseOk(new BookRecord(id, isbn, title, int.Parse(yearStr, CultureInfo.InvariantCulture))),
            [var id, var isbn, var title, var yearStr, var author]
                => new ParseOk(new BookRecord(id, isbn, title, int.Parse(yearStr, CultureInfo.InvariantCulture), string.IsNullOrWhiteSpace(author) ? null : author)),
            _ => new ParseFailed($"занадто багато колонок: {parts.Length}")
        };
    }

    private abstract record ParseOutcome;
    private sealed record ParseOk(BookRecord Value) : ParseOutcome;
    private sealed record ParseFailed(string Reason) : ParseOutcome;
}
