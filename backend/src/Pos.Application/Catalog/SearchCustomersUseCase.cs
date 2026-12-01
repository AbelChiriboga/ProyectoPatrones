using System.Globalization;
using Pos.Application.Common;

namespace Pos.Application.Catalog;

public sealed record CustomerMatch(int Id, string Name);
public interface ICustomerDirectory
{
    Task<IReadOnlyList<CustomerMatch>> SearchAsync(string term, int limit, CancellationToken ct);
}

public sealed class SearchCustomersUseCase(ICustomerDirectory directory)
{
    public Task<IReadOnlyList<CustomerMatch>> ExecuteAsync(string? search, int? limit, CancellationToken ct)
    {
        var count = limit ?? 10;
        if (count is < 1 or > 20)
            throw new ValidationException("customers.invalid_limit", "El límite de clientes debe estar entre 1 y 20.");
        if (search is { Length: > 100 } || search?.Any(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) == true)
            throw new ValidationException("customers.invalid_search", "Ingrese un texto de hasta 100 caracteres sin caracteres de control.");
        var term = search?.Trim();
        if (term is null || term.Length < 2)
            return Task.FromResult<IReadOnlyList<CustomerMatch>>([]);
        if (!term.Any(char.IsLetterOrDigit))
            throw new ValidationException("customers.invalid_search", "Ingrese letras o números de un nombre o referencia.");
        return directory.SearchAsync(term, count, ct);
    }
}
