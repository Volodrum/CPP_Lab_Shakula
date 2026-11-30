namespace CrossApp.Contracts;

// Тиждень 13 (дод. завдання 3): версія — частина HTTP-контракту, тому маршрут лежить поруч із DTO,
// і Api, і Web беруть його звідси, а не з двох однакових літералів.
//   V1     — поточна версія: /api/v1/books. Її формат JSON заморожено (див. README, «Версіонування»).
//   Legacy — маршрут тижнів 10–12 без версії; лишається псевдонімом v1 з заголовками Deprecation/Sunset.
// Шляхи відносні (без початкового «/»): HttpClient у Web додає їх до BaseAddress, Api додає «/» сам.
public static class BookRoutes
{
    public const string V1 = "api/v1/books";
    public const string Legacy = "api/books";
}
