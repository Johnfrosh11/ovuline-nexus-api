namespace Nexus.Application.Common;

/// <summary>Collects field errors and throws one <see cref="ValidationException"/>.</summary>
public sealed class Validator
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.OrdinalIgnoreCase);

    public Validator Require(bool condition, string field, string error)
    {
        if (!condition)
        {
            if (!_errors.TryGetValue(field, out var list))
            {
                _errors[field] = list = [];
            }

            list.Add(error);
        }

        return this;
    }

    public Validator NotBlank(string? value, string field, int maxLength)
    {
        Require(!string.IsNullOrWhiteSpace(value), field, "Required.");
        return Require(value is null || value.Length <= maxLength, field, $"At most {maxLength} characters.");
    }

    public Validator MaxLength(string? value, string field, int maxLength) =>
        Require(value is null || value.Length <= maxLength, field, $"At most {maxLength} characters.");

    public void ThrowIfInvalid()
    {
        if (_errors.Count > 0)
        {
            throw new ValidationException(_errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        }
    }
}
