using System.Globalization;

namespace NcerLauncher.Core;

public sealed class CalculatorSearch(Func<string,string> localize, Action<string> copy) : ISearchProvider
{
    public string Id => "calculator";
    public string Prefix => "=";
    public bool Matches(string text) => text.IndexOfAny(['+', '-', '*', '/']) >= 0 &&
        text.All(c => char.IsAsciiDigit(c) || char.IsWhiteSpace(c) || ".+-*/()".Contains(c));

    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery query, CancellationToken token)
    {
        IReadOnlyList<SearchResult> results;
        try
        {
            var value = new Expression(query.Text).Evaluate().ToString("G29", CultureInfo.InvariantCulture);
            results = [new(Id, "value", value, Rank: -1, Hint: localize("SearchCopy"))];
        }
        catch (Exception ex) when (ex is FormatException or ArithmeticException)
        {
            var key = ex switch { DivideByZeroException => "SearchDivideZero", OverflowException => "SearchOverflow",
                _ => ex.Message };
            results = query.Explicit ? [new(Id, "error", localize(key), Actionable: false)] : [];
        }
        return Task.FromResult(results);
    }

    public Task<bool> ActivateAsync(SearchResult result) { copy(result.Title); return Task.FromResult(true); }

    private sealed class Expression(string text)
    {
        private int position;
        private char Peek()
        {
            while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
            return position < text.Length ? text[position] : '\0';
        }
        public decimal Evaluate()
        {
            var value = Sum(0);
            if (Peek() != '\0' || position != text.Length) throw new FormatException("SearchInvalid");
            return value;
        }
        private decimal Sum(int depth)
        {
            var value = Product(depth);
            while (Peek() is '+' or '-')
            {
                var op = text[position++];
                var right = Product(depth);
                value = op == '+' ? value + right : value - right;
            }
            return value;
        }
        private decimal Product(int depth)
        {
            var value = Factor(depth);
            while (Peek() is '*' or '/')
            {
                var op = text[position++];
                var right = Factor(depth);
                value = op == '*' ? value * right : value / right;
            }
            return value;
        }
        private decimal Factor(int depth)
        {
            bool negative = false;
            while (Peek() is '+' or '-') negative ^= text[position++] == '-';
            decimal value;
            if (Peek() == '(')
            {
                if (depth >= 64) throw new FormatException("SearchInvalid");
                position++;
                value = Sum(depth + 1);
                if (Peek() != ')') throw new FormatException("SearchParen");
                position++;
            }
            else
            {
                int start = position;
                while (position < text.Length && char.IsAsciiDigit(text[position])) position++;
                if (position < text.Length && text[position] == '.')
                {
                    position++;
                    while (position < text.Length && char.IsAsciiDigit(text[position])) position++;
                }
                if (start == position || text[start..position] == ".") throw new FormatException("SearchInvalid");
                value = decimal.Parse(text.AsSpan(start, position - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            }
            return negative ? -value : value;
        }
    }
}
