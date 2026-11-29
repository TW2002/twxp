using System.Reflection;
using MTC.mombot;
using TWXProxy.Core;

internal static class MombotCommunicationPrefixTests
{
    public static void Run()
    {
        var context = new TwxRuntimeContext("mombot-communication-prefix-test");
        using var scope = GlobalModules.UseRuntimeContext(context);
        var output = new List<string>();
        var service = new mombotService(context);
        var config = new mombotConfig
        {
            Configured = true,
            Enabled = true,
            AcceptSelfCommands = true,
            AcceptSubspaceCommands = true,
            AcceptPrivateCommands = true,
        };
        service.AttachSession(null, null, null, config, _ => Task.CompletedTask, output.Add);
        config.Enabled = true;
        service.ApplyConfig(config);

        MethodInfo parse = typeof(mombotService).GetMethod(
            "TryParseFixedWidthCommand", BindingFlags.Static | BindingFlags.NonPublic)!;
        string[] rejected =
        [
            "Ports   : All Your Base Are Belong , Class 7 (SSS)",
            "Ports   : All communication_prefix_probe",
            "Reports : All communication_prefix_probe",
            "Planets : All communication_prefix_probe",
            "P\treaper all communication_prefix_probe",
            "R\treaper all communication_prefix_probe",
            "Preaper  all communication_prefix_probe",
            "Rreaper  all communication_prefix_probe",
            " P reaper all communication_prefix_probe",
            " R reaper all communication_prefix_probe",
            "P",
            "R",
            "P ",
            "R ",
            "",
        ];
        foreach (string line in rejected)
        {
            if (service.ObserveServerLine(line, observeWatcher: false) || output.Count != 0)
                throw new InvalidOperationException($"Non-communication line dispatched a command: {line}");
            foreach (char prefix in new[] { 'P', 'R' })
            {
                object?[] args = [line, prefix, null, null];
                if ((bool)parse.Invoke(null, args)!)
                    throw new InvalidOperationException($"Fixed-width parser accepted an invalid {prefix} prefix: {line}");
            }
        }

        foreach (char prefix in new[] { 'P', 'R', 'p', 'r' })
        {
            foreach (string sender in new[] { "reaper", "Bob" })
            {
                const string payload = "all communication_prefix_probe";
                string line = $"{prefix} {sender,-6} {payload}";
                object?[] args = [line, char.ToUpperInvariant(prefix), null, null];
                if (!(bool)parse.Invoke(null, args)! || (string?)args[2] != sender || (string?)args[3] != payload)
                    throw new InvalidOperationException($"Valid communication failed to parse: {line}");
                int before = output.Count;
                if (!service.ObserveServerLine(line, observeWatcher: false) || output.Count != before + 1 ||
                    !output[^1].Contains("is not a valid command", StringComparison.Ordinal))
                    throw new InvalidOperationException($"Valid communication did not dispatch its probe command: {line}");
            }
        }
    }
}
