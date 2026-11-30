using Core.Records;

namespace Core.Domain;

// Видача примірника читачу. Стан змінюється лише переходами Open → Lost → Closed.
public sealed class Loan : ILibraryEntity
{
    // Строк за замовчуванням; дата повернення не зберігається, а обчислюється від дати видачі.
    // З тижня 9 строк задає конфігурація (Library:LoanDays) і він фіксується у видачі в момент Open:
    // зміна налаштування не пересуває дат уже виданих примірників.
    public const int DefaultLoanDays = 14;

    public string Id { get; }
    public BookCopy Copy { get; }
    public string ReaderId { get; }
    public DateOnly IssuedOn { get; }
    public DateOnly? ReturnedOn { get; private set; }
    public LoanStatus Status { get; private set; }
    public int LoanDays { get; }
    public DateOnly DueOn => IssuedOn.AddDays(LoanDays);

    // Втрачений примірник теж рахується за читачем, доки видачу не закрито.
    public bool IsActive => Status != LoanStatus.Closed;

    private Loan(string id, BookCopy copy, string readerId, DateOnly issuedOn, DateOnly? returnedOn, LoanStatus status,
        int loanDays)
    {
        Id = id;
        Copy = copy;
        ReaderId = readerId;
        IssuedOn = issuedOn;
        ReturnedOn = returnedOn;
        Status = status;
        LoanDays = loanDays;
    }

    public static Loan Open(string id, BookCopy copy, string readerId, DateOnly issuedOn,
        int loanDays = DefaultLoanDays)
    {
        ValidateArguments(id, copy, readerId, issuedOn);
        EnsureLoanDays(loanDays);

        // Примірник сам відмовить, якщо вже виданий; об'єкт видачі тоді не створюється.
        copy.Issue();

        return new Loan(id.Trim(), copy, readerId.Trim(), issuedOn, returnedOn: null, LoanStatus.Open, loanDays);
    }

    public static void EnsureLoanDays(int loanDays)
    {
        if (loanDays is < 1 or > 365)
            throw new ArgumentOutOfRangeException(nameof(loanDays), loanDays, "Строк видачі має бути в межах 1..365 днів");
    }

    public void Close(DateOnly returnedOn)
    {
        EnsureReturnDate(IssuedOn, returnedOn);
        EnsureCanMoveTo(LoanStatus.Closed);

        Copy.Return();
        ReturnedOn = returnedOn;
        Status = LoanStatus.Closed;
    }

    public void MarkLost()
    {
        EnsureCanMoveTo(LoanStatus.Lost);

        Status = LoanStatus.Lost;
    }

    // Допустимі переходи описано в одному місці.
    private void EnsureCanMoveTo(LoanStatus target)
    {
        string? error = (Status, target) switch
        {
            (LoanStatus.Open, LoanStatus.Lost or LoanStatus.Closed) => null,
            (LoanStatus.Lost, LoanStatus.Closed) => null,
            (LoanStatus.Closed, _) => $"Видача {Id} вже закрита {ReturnedOn:dd.MM.yyyy}, змінити її стан неможливо",
            (LoanStatus.Lost, LoanStatus.Lost) => $"Примірник {Copy.Id} за видачею {Id} вже позначено як втрачений",
            _ => $"Видача {Id}: перехід {Status} → {target} не передбачено"
        };

        if (error is not null)
            throw new DomainException(error);
    }

    private static void ValidateArguments(string id, BookCopy copy, string readerId, DateOnly issuedOn)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Ідентифікатор видачі обов'язковий", nameof(id));
        ArgumentNullException.ThrowIfNull(copy);
        if (string.IsNullOrWhiteSpace(readerId))
            throw new ArgumentException("Ідентифікатор читача обов'язковий", nameof(readerId));
        if (issuedOn == default)
            throw new ArgumentOutOfRangeException(nameof(issuedOn), issuedOn, "Дата видачі обов'язкова");
    }

    private static void EnsureReturnDate(DateOnly issuedOn, DateOnly returnedOn)
    {
        if (returnedOn < issuedOn)
            throw new ArgumentOutOfRangeException(nameof(returnedOn), returnedOn,
                $"Дата повернення {returnedOn:dd.MM.yyyy} не може бути раніше дати видачі {issuedOn:dd.MM.yyyy}");
    }

    public LoanRecord ToRecord() => new(Id, Copy.Id, ReaderId, IssuedOn, ReturnedOn, Status.ToString(), LoanDays);

    // Відновлення з файлу: ті самі перевірки аргументів + узгодженість статусу, дат і примірника.
    public static Loan FromRecord(LoanRecord dto, BookCopy copy)
    {
        ArgumentNullException.ThrowIfNull(dto);
        ValidateArguments(dto.Id, copy, dto.ReaderId, dto.IssuedOn);
        EnsureLoanDays(dto.LoanDays);

        if (!string.Equals(copy.Id, dto.CopyId?.Trim(), StringComparison.Ordinal))
            throw new ArgumentException(
                $"Видача {dto.Id} посилається на примірник '{dto.CopyId}', а передано {copy.Id}", nameof(copy));

        if (!Enum.TryParse(dto.Status, ignoreCase: true, out LoanStatus status) || !Enum.IsDefined(status))
            throw new ArgumentException($"Невідомий статус видачі {dto.Id}: '{dto.Status}'", nameof(dto));

        switch (status, dto.ReturnedOn)
        {
            case (LoanStatus.Closed, null):
                throw new ArgumentException($"Закрита видача {dto.Id} не має дати повернення", nameof(dto));
            case (LoanStatus.Closed, DateOnly returnedOn):
                EnsureReturnDate(dto.IssuedOn, returnedOn);
                break;
            case (_, not null):
                throw new ArgumentException($"Незакрита видача {dto.Id} не може мати дату повернення", nameof(dto));
            case (_, null) when !copy.IsIssued:
                throw new ArgumentException(
                    $"Видача {dto.Id} активна, але примірник {copy.Id} позначено як на полиці", nameof(copy));
        }

        return new Loan(dto.Id.Trim(), copy, dto.ReaderId.Trim(), dto.IssuedOn, dto.ReturnedOn, status, dto.LoanDays);
    }

    public override string ToString()
    {
        string state = Status switch
        {
            LoanStatus.Open => "відкрита",
            LoanStatus.Lost => "примірник втрачено",
            LoanStatus.Closed => $"закрита {ReturnedOn:dd.MM.yyyy}",
            _ => Status.ToString()
        };
        return $"{Id}: примірник {Copy.Id} → читач {ReaderId}, видано {IssuedOn:dd.MM.yyyy}, {state}";
    }
}
