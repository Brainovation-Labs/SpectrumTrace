using System.Globalization;
using System.Text.RegularExpressions;

namespace SpectrumTrace.Identification;

/// <summary>
/// One way of testing a value. Each has a class of its own (the Strategy pattern), so that the engine doesn't change when
/// another is added.
/// </summary>
public abstract class ValueTest {
    private protected ValueTest() {
    }

    public abstract bool Passes(string value);
}

internal sealed class NotEmptyTest : ValueTest {
    public override bool Passes(string value) => value.Length > 0;
}

internal sealed class OneOfTest(IReadOnlySet<string> wanted) : ValueTest {
    public override bool Passes(string value) => wanted.Contains(value);
}

internal sealed class RangeTest(double minimum, double maximum) : ValueTest {
    public override bool Passes(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
        && number >= minimum && number <= maximum;
}

internal sealed class PrefixTest(string text) : ValueTest {
    public override bool Passes(string value) => value.StartsWith(text, StringComparison.OrdinalIgnoreCase);
}

internal sealed class ContainsTest(string text) : ValueTest {
    public override bool Passes(string value) => value.Contains(text, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Names are chosen by strangers and patterns come from files. This engine takes linear time whatever the two are, so
/// neither can make a program hang.
/// </summary>
internal sealed class PatternTest(string pattern) : ValueTest {
    private readonly Regex _pattern = new(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    public override bool Passes(string value) => _pattern.IsMatch(value);
}
