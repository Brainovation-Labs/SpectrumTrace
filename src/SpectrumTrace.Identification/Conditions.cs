using SpectrumTrace.Domain.Catalog;

namespace SpectrumTrace.Identification;

/// <summary>
/// Something that holds for a device or doesn't. A single test and a combination of them are used in the same way (the
/// Composite pattern), so the engine knows nothing about how a rule is built.
/// </summary>
public abstract class Condition {
    private protected Condition() {
    }

    /// <summary>What the condition looks at.</summary>
    internal abstract IEnumerable<ValueCondition> Parts { get; }

    /// <summary>A part that must find a value for the whole to hold, so that a device without one needs no further look.</summary>
    internal abstract ValueCondition? Key { get; }

    internal abstract bool Holds(DeviceView device);

    /// <summary>The device's values that make the condition hold.</summary>
    internal abstract IEnumerable<MatchedValues> Basis(DeviceView device);
}

/// <summary>One test of one subject.</summary>
public sealed class ValueCondition : Condition {
    private readonly bool _negate;

    internal ValueCondition(string subject, AttributeDefinition? attribute, ValueTest test, bool negate) {
        Subject = subject;
        Attribute = attribute;
        Test = test;
        _negate = negate;
    }

    public string Subject { get; }

    /// <summary>The catalog's attribute, or null for a <see cref="DerivedSubject"/>.</summary>
    public AttributeDefinition? Attribute { get; }

    public ValueTest Test { get; }

    internal override IEnumerable<ValueCondition> Parts => [this];

    internal override ValueCondition? Key => _negate ? null : this;

    internal override bool Holds(DeviceView device) {
        foreach (string value in device.ValuesOf(Subject)) {
            if (Test.Passes(value)) {
                return !_negate;
            }
        }

        return _negate;
    }

    /// <summary>A negated condition rests on something not being there, which has no value to show.</summary>
    internal override IEnumerable<MatchedValues> Basis(DeviceView device) =>
        _negate ? [] : [new MatchedValues(Subject, [.. device.ValuesOf(Subject).Where(Test.Passes).Distinct()])];
}

/// <summary>Holds when all of its parts do.</summary>
internal sealed class AllOf(IReadOnlyList<Condition> parts) : Condition {
    private readonly Condition[] _parts = [.. parts];

    internal override IEnumerable<ValueCondition> Parts => _parts.SelectMany(p => p.Parts);

    internal override ValueCondition? Key { get; } = parts.Select(p => p.Key).FirstOrDefault(k => k is not null);

    internal override bool Holds(DeviceView device) => Array.TrueForAll(_parts, p => p.Holds(device));

    internal override IEnumerable<MatchedValues> Basis(DeviceView device) => _parts.SelectMany(p => p.Basis(device));
}
