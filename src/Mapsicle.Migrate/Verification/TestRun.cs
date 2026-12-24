using System.Xml;
using System.Xml.Linq;

namespace Mapsicle.Migrate.Verification;

internal enum TestOutcome
{
    Passed,
    Failed,
    Skipped,
}

/// <summary>One name in one project and framework. A name that ran more than once counts as its worst result.</summary>
internal sealed record TestKey(string Project, string Method, string Name);

internal sealed record TestResult(TestOutcome Outcome, int Count);

/// <summary>What one run of the tests gave, by test name.</summary>
internal sealed class TestRun
{
    private readonly Dictionary<TestKey, TestResult> _results = [];

    public IReadOnlyDictionary<TestKey, TestResult> Results => _results;
    public int Passed => _results.Values.Where(r => r.Outcome == TestOutcome.Passed).Sum(r => r.Count);
    public int Failed => _results.Values.Where(r => r.Outcome == TestOutcome.Failed).Sum(r => r.Count);

    public void Add(TestKey key, TestOutcome outcome)
    {
        if (!_results.TryGetValue(key, out var known))
        {
            _results[key] = new TestResult(outcome, 1);
            return;
        }
        var worst = known.Outcome == TestOutcome.Failed || outcome == TestOutcome.Failed ? TestOutcome.Failed
            : known.Outcome == TestOutcome.Skipped || outcome == TestOutcome.Skipped ? TestOutcome.Skipped
            : TestOutcome.Passed;
        _results[key] = new TestResult(worst, known.Count + 1);
    }

    /// <summary>Reads one trx file. Returns false when it could not be read, which is not the same as no tests.</summary>
    public bool ReadTrx(string project, string path)
    {
        XDocument document;
        try
        {
            document = XDocument.Load(path);
        }
        catch (XmlException)
        {
            return false;
        }

        var definitions = new Dictionary<string, (string Class, string Method, string Framework)>();
        foreach (var test in Elements("UnitTest"))
        {
            var method = test.Elements().FirstOrDefault(e => e.Name.LocalName == "TestMethod");
            var storage = (string?)test.Attribute("storage") ?? "";
            var framework = Path.GetFileName(Path.GetDirectoryName(storage.Replace('\\', '/')) ?? "");
            // xunit and NUnit put the parameters in the method name of some versions.
            var name = ((string?)method?.Attribute("name") ?? "").Split('(')[0];
            var type = ((string?)method?.Attribute("className") ?? "").Split(',')[0];
            definitions[(string?)test.Attribute("id") ?? ""] = (type, name, framework);
        }
        foreach (var result in Elements("UnitTestResult"))
        {
            var name = (string?)result.Attribute("testName") ?? "";
            definitions.TryGetValue((string?)result.Attribute("testId") ?? "", out var definition);
            var type = definition.Class ?? "";
            var method = (definition.Method ?? "").StartsWith(type + ".", StringComparison.Ordinal) ? definition.Method! : $"{type}.{definition.Method}";
            var full = type.Length == 0 || name.StartsWith(type, StringComparison.Ordinal) ? name : $"{type}.{name}";
            var where = string.IsNullOrEmpty(definition.Framework) ? project : $"{project} ({definition.Framework})";
            Add(new TestKey(where, method, full), Outcome((string?)result.Attribute("outcome")));
        }
        return true;

        IEnumerable<XElement> Elements(string name) => document.Descendants().Where(e => e.Name.LocalName == name);
    }

    private static TestOutcome Outcome(string? text) => text switch
    {
        "Passed" or "PassedButRunAborted" => TestOutcome.Passed,
        "NotExecuted" or "Pending" or "NotRunnable" or "Inconclusive" => TestOutcome.Skipped,
        _ => TestOutcome.Failed,
    };
}
