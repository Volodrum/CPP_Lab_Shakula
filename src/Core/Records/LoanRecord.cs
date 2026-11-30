namespace Core.Records;

public sealed record LoanRecord(
    string Id,
    string CopyId,
    string ReaderId,
    DateOnly IssuedOn,
    DateOnly? ReturnedOn,
    string Status,
    int LoanDays = 14) : LibraryItemRecord(Id); // у файлах до тижня 9 поля loanDays немає — тоді строк за замовчуванням
