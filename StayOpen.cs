namespace Musisland;

/// <summary>Картка сама стала меншою, і курсор опинився за краєм: чекаємо, доки людина до неї повернеться.</summary>
public sealed class StayOpen
{
    public const int Ms = 3000;
    const double Near = 40; // мишу біля пункту меню можна трохи зрушити

    double _width, _height, _x, _y;
    long _until;

    /// <summary>Висота змінилася. Чекаємо, лише якщо курсор був на картці, а тепер — під нею.</summary>
    public bool Shrunk(double width, double was, double now, double x, double y, long time)
    {
        if (time < _until) was = Math.Max(was, _height); // кілька змін поспіль
        if (x < 0 || x > width || y <= now || y > was) return false;
        (_width, _height, _x, _y, _until) = (width, was, x, y, time + Ms);
        return true;
    }

    /// <summary>Вибрали пункт меню: курсор міг бути де завгодно поруч.</summary>
    public void Chose(double width, double height, double x, double y, long time) => (_width, _height, _x, _y, _until) = (width, height, x, y, time + Ms);

    public bool Holds(double x, double y, long time) => time < _until
        && (x >= 0 && x <= _width && y >= 0 && y <= _height || Math.Abs(x - _x) <= Near && Math.Abs(y - _y) <= Near);

    public void Reset() => _until = 0;
}
