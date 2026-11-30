using System.Text.Json.Serialization;

namespace Core.Records;

// Тиждень 5: файлове сховище пише видання, примірники й видачі в один JSON-список LibraryItemRecord.
// Поле "kind" підказує серіалізатору, який саме record відновити.
// Тиждень 13: простір імен Core.Dto → Core.Records, суфікс Dto → Record (BookDto → BookRecord тощо).
// Це записи файлового формату й імпорту, а не DTO HTTP-контракту (ті — у src/Contracts). JSON файлів не змінився:
// імена властивостей і дискримінатори "book"/"copy"/"loan" ті самі.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(BookRecord), "book")]
[JsonDerivedType(typeof(BookCopyRecord), "copy")]
[JsonDerivedType(typeof(LoanRecord), "loan")]
public abstract record LibraryItemRecord([property: JsonPropertyOrder(-1)] string Id); // id — першим після "kind"
