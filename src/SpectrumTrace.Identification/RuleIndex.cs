using System.Collections.Concurrent;

namespace SpectrumTrace.Identification;

/// <summary>
/// Finds the few rules that could apply to a device, so that the others needn't be tried. Each rule is filed under one
/// condition that must hold. The answers for a value are kept, because most values, such as the name of a manufacturer,
/// belong to many devices.
/// </summary>
internal sealed class RuleIndex {
    /// <summary>Per subject. Names are chosen by strangers, so there must be a limit.</summary>
    private const int MostKept = 1 << 16;

    private readonly int[] _always;
    private readonly Drawer[] _drawers;

    /// <param name="rules">In their order. The index gives their positions.</param>
    public RuleIndex(IReadOnlyList<CompiledRule> rules) {
        ILookup<string?, (int Position, ValueTest? Test)> bySubject = rules
            .Select((rule, position) => (rule.When.Key, position))
            .ToLookup(r => r.Key?.Subject, r => (r.position, r.Key?.Test));
        _always = [.. bySubject[null].Select(r => r.Position)];
        _drawers = [.. bySubject.Where(g => g.Key is not null).Select(g => new Drawer(g.Key!, [.. g.Select(r => (r.Position, r.Test!))]))];
    }

    /// <summary>The positions of all rules that could apply, in order and each once.</summary>
    public IReadOnlyList<int> Find(DeviceView device) {
        List<int> found = [.. _always];
        foreach (Drawer drawer in _drawers) {
            foreach (string value in device.ValuesOf(drawer.Subject)) {
                found.AddRange(drawer.Find(value));
            }
        }

        if (found.Count < 2) {
            return found;
        }

        found.Sort();
        return [.. found.Distinct()];
    }

    /// <summary>The rules filed under one subject.</summary>
    private sealed class Drawer(string subject, (int Position, ValueTest Test)[] rules) {
        private readonly ConcurrentDictionary<string, int[]> _known = new(StringComparer.Ordinal);
        private int _count;

        public string Subject => subject;

        public int[] Find(string value) {
            if (_known.TryGetValue(value, out int[]? found)) {
                return found;
            }

            found = [.. rules.Where(r => r.Test.Passes(value)).Select(r => r.Position)];
            if (Volatile.Read(ref _count) < MostKept && _known.TryAdd(value, found)) {
                Interlocked.Increment(ref _count);
            }

            return found;
        }
    }
}
