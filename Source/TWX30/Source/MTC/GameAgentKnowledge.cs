using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace MTC;

internal static class GameAgentKnowledge
{
    private static readonly Lazy<string> References = new(ReadReferences);

    internal static string ForQuestions => References.Value;

    private static string ReadReferences()
    {
        Assembly assembly = typeof(GameAgentKnowledge).Assembly;
        return string.Join("\n\n", assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("MTC.TradeWars.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(name =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                return reader.ReadToEnd();
            }));
    }
}
