using System.Text;
using System.Text.Json;
using Core.Records;

namespace Core.Import;

public static class BookJsonImporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static ImportResult<BookRecord> Load(string path, Action<string>? onSkipped = null)
    {
        var items = new List<BookRecord>();
        var errors = new List<string>();

        void Skip(string reason)
        {
            errors.Add(reason);
            onSkipped?.Invoke(reason);
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            List<BookRecord> list = JsonSerializer.Deserialize<List<BookRecord>>(json, JsonOptions) ?? [];

            for (int i = 0; i < list.Count; i++)
            {
                int index = i + 1;
                BookRecord? book = list[i];

                if (book is null)
                {
                    Skip($"елемент {index}: об'єкт порожній (null)");
                    continue;
                }

                int currentYear = DateTime.Now.Year;

                switch (book)
                {
                    case { Id: "" or { Length: 0 } }:
                        Skip($"елемент {index}: ID порожній");
                        break;
                    case { Isbn: "" or { Length: 0 } } or { Title: "" or { Length: 0 } }:
                        Skip($"елемент {index} ({book.Id}): ISBN або назва порожні");
                        break;
                    case { Year: var y } when y < 1450 || y > currentYear:
                        Skip($"елемент {index} ({book.Id}): рік '{book.Year}' поза допустимими межами (1450..{currentYear})");
                        break;
                    default:
                        items.Add(book);
                        break;
                }
            }
        }
        catch (JsonException ex)
        {
            Skip($"Помилка структури JSON: {ex.Message}");
        }
        catch (Exception ex)
        {
            Skip($"Помилка читання файлу: {ex.Message}");
        }

        return new ImportResult<BookRecord>(items, errors);
    }
}
