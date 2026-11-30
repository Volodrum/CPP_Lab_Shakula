namespace Core.Records;

public sealed record BookRecord(
    string Id,
    string Isbn,
    string Title,
    int Year,
    string? Author = null) : LibraryItemRecord(Id);
