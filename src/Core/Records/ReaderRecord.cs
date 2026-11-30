namespace Core.Records;

public sealed record ReaderRecord(
    string Id,
    string FullName,
    string TicketNumber,
    string? Phone = null) : LibraryItemRecord(Id);
