using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MTC;

// Prototype transport. The desktop approval path still submits a single command.
internal sealed record GameAgentWorkflowState(object Session, string Prompt, int Sector, int LandedPlanet,
    IReadOnlyDictionary<int, GameAgentWorkflowPlanet> Planets, IReadOnlyDictionary<int, GameAgentWorkflowPort> Ports);
internal sealed record GameAgentWorkflowPlanet(int Sector, bool Owned, long Colonists);
internal sealed record GameAgentWorkflowPort(string? Type, bool HasOwnedResidentPlanet);
internal sealed record GameAgentWorkflowRun(Guid Id, string CommandLine);
internal sealed record GameAgentWorkflowObservation(GameAgentWorkflowRun Run, GameAgentWorkflowState State, bool ScriptStopped,
    IReadOnlyList<string> Output, int ConfirmedTerraRoundTrips);

internal interface IGameAgentWorkflowTransport
{
    GameAgentWorkflowState ReadState();
    IReadOnlyList<int> ReadSectorList(string file);
    Task<GameAgentWorkflowState> LandAsync(object session, int sector, int registry, CancellationToken cancellationToken);
    GameAgentWorkflowRun Dispatch(GameAgentWorkflowState expected, string command);
    // Return post-dispatch game output and refreshed state after the matching stop.
    // Count only round trips with a Terra pickup and a deposit on the target.
    Task<GameAgentWorkflowObservation> ObserveAsync(GameAgentWorkflowRun run, CancellationToken cancellationToken);
}

internal static class GameAgentWorkflow
{
    private sealed record Step(string Command, GameAgentWorkflowState Ready,
        Func<GameAgentWorkflowObservation, bool> Verify);

    public static async Task<IReadOnlyList<string>> ColonizeAsync(IGameAgentWorkflowTransport game,
        object approvedSession, IReadOnlyList<int> approvedPlanets, string mode, int cycles, CancellationToken token)
    {
        int[] targets = approvedPlanets.ToArray();
        if (targets.Length == 0 || targets.Any(id => id <= 0) || targets.Distinct().Count() != targets.Length ||
            mode is not ("s" or "p") || cycles <= 0)
            throw new ArgumentException("Approve distinct planet registries, a speed mode and a positive cycle limit.");

        var state = game.ReadState();
        foreach (int registry in targets) RequireOwnedLocalPlanet(state, approvedSession, registry);

        var receipts = new List<string>();
        foreach (int registry in targets)
        {
            token.ThrowIfCancellationRequested();
            state = game.ReadState();
            RequireOwnedLocalPlanet(state, approvedSession, registry);
            int sector = state.Sector;
            if (state.Prompt is not ("Command" or "Planet" or "Citadel"))
                throw new InvalidOperationException("Wait for a ready game prompt before landing.");
            var landed = await game.LandAsync(approvedSession, sector, registry, token);
            var before = RequireOwnedLocalPlanet(landed, approvedSession, registry);
            if (landed.Sector != sector || landed.LandedPlanet != registry || landed.Prompt is not ("Planet" or "Citadel"))
                throw new InvalidOperationException($"Landing on planet #{registry} was not verified.");

            var step = new Step($"colo {mode} {cycles}", landed, observed =>
                observed.ConfirmedTerraRoundTrips == cycles &&
                observed.Output.Any(line => line.Contains("The Colonists disembark", StringComparison.Ordinal)) &&
                observed.State.Sector == sector && observed.State.LandedPlanet == registry &&
                observed.State.Prompt is "Planet" or "Citadel" &&
                observed.State.Planets.TryGetValue(registry, out var planet) && planet.Owned &&
                planet.Sector == sector && planet.Colonists > before.Colonists);
            await RunAsync(game, step, token);
            receipts.Add($"Planet #{registry}: verified {cycles} colonization cycles.");
        }
        return receipts;
    }

    public static async Task<string> BuildPortsAsync(IGameAgentWorkflowTransport game, object approvedSession,
        IReadOnlyList<int> approvedSectors, string sectorFile, string type, CancellationToken token)
    {
        int[] sectors = approvedSectors.ToArray();
        if (sectors.Length == 0 || sectors.Any(id => id <= 0) || sectors.Distinct().Count() != sectors.Length ||
            string.IsNullOrEmpty(sectorFile) || sectorFile is "." or ".." ||
            sectorFile.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '-' or '_')) ||
            type.Length != 3 || type.Any(ch => ch is not ('s' or 'b')))
            throw new ArgumentException("Approve distinct sectors, a sector-list filename and a port type.");

        token.ThrowIfCancellationRequested();
        var state = game.ReadState();
        RequireOwnedLocalPlanet(state, approvedSession, state.LandedPlanet);
        if (state.Prompt != "Citadel" || !sectors.SequenceEqual(game.ReadSectorList(sectorFile)) ||
            !sectors.All(id => state.Ports.TryGetValue(id, out var port) && port.Type == null && port.HasOwnedResidentPlanet))
            throw new InvalidOperationException("Verify the source citadel, sector list and empty sectors with resident owned planets.");

        var step = new Step($"makeports file:{sectorFile} type:{type} p", state, observed =>
            observed.Output.Contains($"Made {sectors.Length} ports", StringComparer.Ordinal) &&
            observed.State.Sector == state.Sector && observed.State.LandedPlanet == state.LandedPlanet &&
            observed.State.Prompt == "Citadel" &&
            observed.State.Planets.TryGetValue(state.LandedPlanet, out var source) && source.Owned &&
            source.Sector == state.Sector &&
            sectors.All(id => observed.State.Ports.TryGetValue(id, out var port) &&
                string.Equals(port.Type, type, StringComparison.OrdinalIgnoreCase)));
        await RunAsync(game, step, token);
        return $"Verified {type.ToUpperInvariant()} ports in sectors {string.Join(", ", sectors)}.";
    }

    private static GameAgentWorkflowPlanet RequireOwnedLocalPlanet(GameAgentWorkflowState state, object session, int registry)
    {
        if (!ReferenceEquals(state.Session, session) || registry <= 0 ||
            !state.Planets.TryGetValue(registry, out var planet) || !planet.Owned || planet.Sector != state.Sector)
            throw new InvalidOperationException($"Could not verify owned planet #{registry} in this sector and session.");
        return planet;
    }

    private static async Task RunAsync(IGameAgentWorkflowTransport game, Step step, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var run = game.Dispatch(step.Ready, step.Command);
        if (run.Id == Guid.Empty || run.CommandLine != step.Command)
            throw new InvalidOperationException("Dispatch did not match the approved step.");
        var observed = await game.ObserveAsync(run, token);
        token.ThrowIfCancellationRequested();
        if (observed.Run != run || !ReferenceEquals(observed.State.Session, step.Ready.Session) ||
            !observed.ScriptStopped || !step.Verify(observed))
            throw new InvalidOperationException($"Could not verify completion of {step.Command}.");
    }
}
