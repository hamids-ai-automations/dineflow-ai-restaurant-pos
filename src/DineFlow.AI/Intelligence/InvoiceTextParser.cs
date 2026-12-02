using System.Globalization;
using System.Text.RegularExpressions;
using DineFlow.Application.Abstractions;

namespace DineFlow.AI.Intelligence;

public sealed record ParsedInvoiceLine(
    string RawText,
    string Description,
    decimal Quantity,
    string Unit,
    decimal UnitCost,
    decimal LineTotal,
    Guid? MatchedIngredientId,
    string? MatchedIngredientName,
    double MatchConfidence);

public sealed record ParsedInvoice(
    string? SupplierName,
    DateOnly? InvoiceDate,
    string? InvoiceNumber,
    decimal Total,
    IReadOnlyList<ParsedInvoiceLine> Lines,
    IReadOnlyList<string> Warnings)
{
    public bool HasReliableLines => Lines.Count > 0 && Lines.Count(l => l.MatchConfidence >= 0.7) >= Math.Max(1, Lines.Count / 2);
}

/// <summary>
/// Turns pasted or OCR'd supplier invoice text into structured quantities and costs.
/// Matching against existing ingredients is fuzzy on purpose: a human always confirms the result
/// before stock is posted, so the parser optimises for "close enough to review", not perfection.
/// </summary>
public sealed partial class InvoiceTextParser
{
    private readonly IUnitOfWork _uow;

    public InvoiceTextParser(IUnitOfWork uow) => _uow = uow;

    public async Task<ParsedInvoice> ParseAsync(string text, Guid branchId, CancellationToken ct = default)
    {
        var warnings = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return new ParsedInvoice(null, null, null, 0m, Array.Empty<ParsedInvoiceLine>(), new[] { "No text was supplied." });

        var ingredients = await _uow.Repository<Domain.Entities.Ingredient>()
            .ListAsync(i => i.BranchId == branchId && !i.IsDeleted, ct);

        string? supplier = null;
        DateOnly? invoiceDate = null;
        string? invoiceNumber = null;
        decimal total = 0m;

        var lines = new List<ParsedInvoiceLine>();

        foreach (var rawLine in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length < 3) continue;

            if (supplier is null && SupplierRegex().IsMatch(line))
            {
                supplier = SupplierRegex().Match(line).Groups["name"].Value.Trim(' ', ':', '-');
                continue;
            }

            if (invoiceNumber is null && InvoiceNumberRegex().IsMatch(line))
            {
                invoiceNumber = InvoiceNumberRegex().Match(line).Groups["no"].Value.Trim();
                continue;
            }

            if (invoiceDate is null && DateRegex().IsMatch(line))
            {
                var raw = DateRegex().Match(line).Groups["date"].Value;
                foreach (var format in new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "dd.MM.yyyy" })
                {
                    if (DateOnly.TryParseExact(raw, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    {
                        invoiceDate = parsed;
                        break;
                    }
                }
                if (invoiceDate.HasValue) continue;
            }

            if (TotalRegex().IsMatch(line))
            {
                total = ParseMoney(TotalRegex().Match(line).Groups["value"].Value);
                continue;
            }

            var match = LineWithPriceRegex().Match(line);
            if (!match.Success)
            {
                if (line.Any(char.IsDigit)) warnings.Add($"Skipped unparsed line: {Truncate(line, 60)}");
                continue;
            }

            var description = match.Groups["desc"].Value.Trim(' ', '-', '*', '|', '.');
            var quantity = ParseMoney(match.Groups["qty"].Value);
            var unit = match.Groups["unit"].Success ? match.Groups["unit"].Value.ToLowerInvariant() : "pcs";
            var price = ParseMoney(match.Groups["price"].Value);

            if (quantity <= 0m || price <= 0m)
            {
                warnings.Add($"Skipped line with zero quantity or price: {Truncate(line, 60)}");
                continue;
            }

            var (ingredient, confidence) = BestMatch(ingredients, description);

            lines.Add(new ParsedInvoiceLine(
                line,
                description,
                quantity,
                unit,
                price,
                Math.Round(quantity * price, 2),
                ingredient?.Id,
                ingredient?.Name,
                confidence));
        }

        if (lines.Count == 0)
            warnings.Add("No invoice lines were recognised. Try pasting one item per line, e.g. 'Chicken breast 5 kg 1250'.");

        if (total <= 0m && lines.Count > 0)
            total = Math.Round(lines.Sum(l => l.LineTotal), 2);

        return new ParsedInvoice(supplier, invoiceDate, invoiceNumber, total, lines, warnings);
    }

    private static (Domain.Entities.Ingredient? Ingredient, double Confidence) BestMatch(
        List<Domain.Entities.Ingredient> ingredients,
        string description)
    {
        if (string.IsNullOrWhiteSpace(description) || ingredients.Count == 0) return (null, 0d);

        var needle = Normalise(description);
        Domain.Entities.Ingredient? best = null;
        var bestScore = 0d;

        foreach (var ingredient in ingredients)
        {
            var candidate = Normalise(ingredient.Name);
            double score;

            if (candidate == needle) score = 1.0;
            else if (candidate.Contains(needle) || needle.Contains(candidate)) score = 0.86;
            else score = TokenSimilarity(needle, candidate);

            if (score > bestScore)
            {
                bestScore = score;
                best = ingredient;
            }
        }

        return bestScore >= 0.5 ? (best, Math.Round(bestScore, 2)) : (null, 0d);
    }

    private static double TokenSimilarity(string a, string b)
    {
        var tokensA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var tokensB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (tokensA.Count == 0 || tokensB.Count == 0) return 0d;

        var shared = tokensA.Intersect(tokensB).Count();
        return (double)shared / Math.Max(tokensA.Count, tokensB.Count) * 0.9;
    }

    private static string Normalise(string value) =>
        new string(value.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray()).Trim();

    private static decimal ParseMoney(string raw)
    {
        var cleaned = raw.Replace(" ", string.Empty).Trim();
        // Handle 1.250,00 (EU) as well as 1,250.00 (US/UK).
        if (cleaned.Contains(',') && cleaned.Contains('.'))
        {
            cleaned = cleaned.LastIndexOf(',') > cleaned.LastIndexOf('.')
                ? cleaned.Replace(".", string.Empty).Replace(',', '.')
                : cleaned.Replace(",", string.Empty);
        }
        else if (cleaned.Count(c => c == ',') == 1 && cleaned.Split(',')[1].Length == 2)
        {
            cleaned = cleaned.Replace(',', '.');
        }
        else
        {
            cleaned = cleaned.Replace(",", string.Empty);
        }

        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max] + "...";

    [GeneratedRegex(@"^(supplier|vendor|from)\s*[:\-]\s*(?<name>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SupplierRegex();

    [GeneratedRegex(@"(invoice|inv)\s*(no|#|number)?\s*[:#\-]?\s*(?<no>[A-Za-z0-9\-\/]{3,})", RegexOptions.IgnoreCase)]
    private static partial Regex InvoiceNumberRegex();

    [GeneratedRegex(@"\b(?<date>\d{1,2}[\/\-\.]\d{1,2}[\/\-\.]\d{2,4}|\d{4}-\d{2}-\d{2})\b")]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"^(total|grand total|amount due)\s*[:\-]?\s*(?<value>[\d\.,]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex TotalRegex();

    [GeneratedRegex(@"^(?<desc>.+?)\s+(?<qty>\d+(?:[.,]\d+)?)\s*(?<unit>kg|g|l|ml|pcs|pc|box|btl|dozen|dz)?\s*(?:@|x|×|\bat\b)?\s*(?<price>\d+(?:[.,]\d+)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex LineWithPriceRegex();
}
