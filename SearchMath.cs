using System.Globalization;

namespace Musisland;

/// <summary>Чиста частина пошуку: калькулятор, інша розкладка, оцінка назви.</summary>
public static class SearchMath
{
    // ---------- калькулятор ----------

    /// <summary>«125*8», «(2+3)^2», «200+10%», «1,5 / 3». null — це не приклад.</summary>
    public static double? Calc(string text)
    {
        var s = text.Replace(" ", "").Replace("\u00A0", "").Replace(',', '.').Replace('×', '*').Replace('х', '*').Replace('x', '*').Replace('÷', '/').Replace(':', '/').Replace('−', '-').TrimEnd('=');
        if (s.Length > 200 || !s.Any(char.IsAsciiDigit) || !s.Skip(1).Any(c => "+-*/^%".Contains(c)) || s.Any(c => !char.IsAsciiDigit(c) && !"+-*/^%().".Contains(c))) return null;
        var at = 0;
        var percent = false; // щойно прочитане — відсоток: «200+10%» — це 200 і ще десята частина від 200
        var r = Sum();
        return at == s.Length && double.IsFinite(r) ? r : null;

        double Sum()
        {
            var a = Product();
            while (at < s.Length && s[at] is '+' or '-')
            {
                var plus = s[at++] == '+';
                var b = Product();
                if (percent) b *= a;
                a = plus ? a + b : a - b;
                percent = false;
            }
            return a;
        }
        double Product()
        {
            var a = Unary();
            while (at < s.Length && s[at] is '*' or '/')
            {
                var times = s[at++] == '*';
                var b = Unary();
                percent = false;
                a = times ? a * b : a / b;
            }
            return a;
        }
        double Unary()
        {
            if (at < s.Length && s[at] is '-' or '+') return s[at++] == '-' ? -Unary() : Unary();
            var a = Atom();
            percent = false;
            if (at < s.Length && s[at] == '^') { at++; a = Math.Pow(a, Unary()); }
            if (at < s.Length && s[at] == '%') { at++; a /= 100; percent = true; }
            return a;
        }
        double Atom()
        {
            if (at < s.Length && s[at] == '(')
            {
                at++;
                var a = Sum();
                if (at >= s.Length || s[at++] != ')') return double.NaN;
                return a;
            }
            var from = at;
            while (at < s.Length && (char.IsAsciiDigit(s[at]) || s[at] == '.')) at++;
            return double.TryParse(s.AsSpan(from, at - from), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : double.NaN;
        }
    }

    /// <summary>Без хвостів на кшталт 0,30000000000000004.</summary>
    public static string Show(double n) => Math.Round(n, 10) is var r && Math.Abs(r) is < 1e15 and (>= 1e-9 or 0) ? r.ToString("#,0.##########", CultureInfo.GetCultureInfo("uk-UA")) : n.ToString("G10", CultureInfo.GetCultureInfo("uk-UA"));

    // ---------- розкладка ----------

    const string En = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`", Uk = "йцукенгшщзхїфівапролджєячсмитьбю'", Ru = "йцукенгшщзхъфывапролджэячсмитьбюё";

    /// <summary>Те саме, набране в іншій розкладці: «ntktuhfv» → «телеграм», «сркщьу» → «chrome».</summary>
    public static IEnumerable<string> OtherLayouts(string text)
    {
        var s = text.ToLowerInvariant();
        string Turn(string from, string to) => string.Concat(s.Select(c => from.IndexOf(c) is >= 0 and var i ? to[i] : c));
        return (s.Any(char.IsAsciiLetterLower) ? new[] { Turn(En, Uk), Turn(En, Ru) } : new[] { Turn(Uk, En), Turn(Ru, En) }).Distinct().Where(t => t != s);
    }

    // ---------- назви застосунків і дій ----------

    /// <summary>Наскільки назва підходить: 0 — ніяк. Уся назва, її початок, початок слова, перші літери слів («vsc»), середина.</summary>
    public static int Match(string name, string query)
    {
        var (n, q) = (name.ToLowerInvariant(), query.ToLowerInvariant().Trim());
        if (q.Length == 0) return 0;
        if (n == q) return 120;
        if (n.StartsWith(q, StringComparison.Ordinal)) return 100;
        var words = n.Split([' ', '-', '_', '.', '(', ')', ':'], StringSplitOptions.RemoveEmptyEntries);
        var asked = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (asked.All(a => words.Any(w => w.StartsWith(a, StringComparison.Ordinal)))) return 85;
        if (q.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(q, StringComparison.Ordinal)) return 75;
        return q.Length > 1 && asked.All(a => n.Contains(a, StringComparison.Ordinal)) ? 50 : 0;
    }
}
