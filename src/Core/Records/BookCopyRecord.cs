namespace Core.Records;

public sealed record BookCopyRecord(
    string Id,
    string Isbn,
    bool IsIssued) : LibraryItemRecord(Id);
