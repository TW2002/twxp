using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MTC;

internal sealed class GameAgentConversation
{
    private readonly Queue<(string Speaker, string Message)> _turns = new();
    private readonly Dictionary<string, Result> _results = new();
    private readonly object _gate = new();
    private int _nextId;

    private sealed record Result(string Provenance, string[] Values);

    internal void AddTurn(string speaker, string message)
    {
        lock (_gate)
        {
            _turns.Enqueue((speaker, GameAgentProviders.Trim(message, 1200)));
            if (_turns.Count > 12) _turns.Dequeue();
        }
    }

    internal string? SaveValues(string provenance, IReadOnlyCollection<string> values)
    {
        if (values.Count > 20_000 || values.Any(value => value.Length > 256)) return null;
        lock (_gate)
        {
            string id = "result-" + (++_nextId).ToString(CultureInfo.InvariantCulture);
            _results.Add(id, new Result(GameAgentProviders.Trim(provenance, 500), values.ToArray()));
            if (_results.Count > 8) _results.Remove(_results.Keys.First());
            return id;
        }
    }

    internal string[]? FindValues(string id)
    {
        lock (_gate) return _results.TryGetValue(id, out Result? result) ? result.Values : null;
    }

    internal string Describe()
    {
        lock (_gate)
        {
            var lines = _turns.Select(turn => $"{turn.Speaker}: {turn.Message}")
                .Concat(_results.Select(item => $"{item.Key}: {item.Value.Values.Length} values. {item.Value.Provenance}"));
            return string.Join("\n", lines);
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            _turns.Clear();
            _results.Clear();
        }
    }
}
