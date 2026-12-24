namespace AutoMapper;

/// <summary>Splits a member name into the words used to match flattened members.</summary>
public interface INamingConvention
{
    /// <summary>The words of the name, or an empty array for a single word.</summary>
    string[] Split(string input);

    /// <summary>What joins the words of a name.</summary>
    string SeparatorCharacter { get; }
}

/// <summary>Names match only as a whole, so nothing is flattened.</summary>
public sealed class ExactMatchNamingConvention : INamingConvention
{
    public static readonly ExactMatchNamingConvention Instance = new();
    public string[] Split(string input) => [];
    public string SeparatorCharacter => null;
}

/// <summary>Words start with an upper case letter. The default.</summary>
public sealed class PascalCaseNamingConvention : INamingConvention
{
    public static readonly PascalCaseNamingConvention Instance = new();
    public string SeparatorCharacter => "";

    public string[] Split(string input)
    {
        var words = new List<string>();
        var start = 0;
        for (var index = 1; index < input.Length; index++)
        {
            if (char.IsUpper(input[index]))
            {
                words.Add(input.Substring(start, index - start));
                start = index;
            }
        }
        if (start == 0)
        {
            return [];
        }
        words.Add(input.Substring(start));
        return [.. words];
    }
}

/// <summary>Words are separated by underscores.</summary>
public sealed class LowerUnderscoreNamingConvention : INamingConvention
{
    public static readonly LowerUnderscoreNamingConvention Instance = new();
    public string SeparatorCharacter => "_";
    public string[] Split(string input) => input.Split(['_'], StringSplitOptions.RemoveEmptyEntries);
}
