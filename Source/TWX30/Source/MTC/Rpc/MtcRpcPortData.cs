using System.Text.Json;
using TWXProxy.Core;

namespace MTC;

internal sealed class MtcRpcPortUpdate
{
    public required string GameName { get; init; }
    public int Sector { get; init; }
    public byte BuildTime { get; init; }
    public byte? ExpectedBuildTime { get; set; }

    public static MtcRpcPortUpdate Parse(JsonElement? parameters)
    {
        if (parameters is not { ValueKind: JsonValueKind.Object } obj)
            throw new MtcRpcException(-32602, "Port update parameters must be an object.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in obj.EnumerateObject())
            if (!seen.Add(field.Name) || field.Name is not ("gameName" or "sector" or "buildTime" or "expectedBuildTime"))
                throw new MtcRpcException(-32602, $"Unsupported or duplicate port update field: {field.Name}.");
        if (!obj.TryGetProperty("gameName", out var game) || game.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(game.GetString()))
            throw new MtcRpcException(-32602, "gameName is required.");
        if (!obj.TryGetProperty("sector", out var sector) || sector.ValueKind != JsonValueKind.Number || !sector.TryGetInt32(out int number) || number < 1)
            throw new MtcRpcException(-32602, "sector must be a positive integer.");
        if (!obj.TryGetProperty("buildTime", out var build) || build.ValueKind != JsonValueKind.Number || !build.TryGetByte(out byte days))
            throw new MtcRpcException(-32602, "buildTime must be an integer from 0 to 255.");
        byte? expectedDays = null;
        if (obj.TryGetProperty("expectedBuildTime", out var expected))
        {
            if (expected.ValueKind != JsonValueKind.Number || !expected.TryGetByte(out byte previous))
                throw new MtcRpcException(-32602, "expectedBuildTime must be an integer from 0 to 255.");
            expectedDays = previous;
        }
        return new MtcRpcPortUpdate { GameName = game.GetString()!, Sector = number, BuildTime = days, ExpectedBuildTime = expectedDays };
    }
}

internal sealed class MtcRpcPortSnapshot
{
    public required string GameName { get; init; }
    public int Sector { get; init; }
    public required string Name { get; init; }
    public byte Class { get; init; }
    public byte BuildTime { get; init; }
    public ushort FuelOre { get; init; }
    public ushort Organics { get; init; }
    public ushort Equipment { get; init; }
}

internal static class MtcRpcPortData
{
    public static MtcRpcPortSnapshot Read(ModDatabase? database, string ownerGame, string gameName, int sector)
    {
        Port port = RequirePort(database, ownerGame, gameName, sector).SectorPort!;
        return new MtcRpcPortSnapshot
        {
            GameName = ownerGame, Sector = sector, Name = port.Name, Class = port.ClassIndex, BuildTime = port.BuildTime,
            FuelOre = port.ProductAmount.GetValueOrDefault(ProductType.FuelOre),
            Organics = port.ProductAmount.GetValueOrDefault(ProductType.Organics),
            Equipment = port.ProductAmount.GetValueOrDefault(ProductType.Equipment),
        };
    }

    public static MtcRpcPortSnapshot Update(ModDatabase? database, string ownerGame, MtcRpcPortUpdate request)
    {
        SectorData sector = RequirePort(database, ownerGame, request.GameName, request.Sector);
        Port port = sector.SectorPort!;
        byte before = port.BuildTime;
        if (request.ExpectedBuildTime is { } expected && before != expected)
            throw new MtcRpcException(-32005, $"Port construction time changed: expected {expected}, found {before}.");
        port.BuildTime = request.BuildTime;
        database!.SaveSector(sector);
        try
        {
            database.SaveDatabase();
        }
        catch
        {
            port.BuildTime = before;
            database.SaveSector(sector);
            throw;
        }
        return Read(database, ownerGame, request.GameName, request.Sector);
    }

    private static SectorData RequirePort(ModDatabase? database, string ownerGame, string gameName, int sector)
    {
        if (string.IsNullOrWhiteSpace(gameName) || !string.Equals(ownerGame, gameName, StringComparison.OrdinalIgnoreCase) ||
            database is not { IsOpen: true } ||
            !string.Equals(Path.GetFileNameWithoutExtension(database.DatabaseName), gameName, StringComparison.OrdinalIgnoreCase))
            throw new MtcRpcException(-32005, "The requested game is not this endpoint's active database.");
        if (sector < 1 || sector > database.SectorCount)
            throw new MtcRpcException(-32602, "Sector is outside this game's database.");
        var record = database.GetSector(sector);
        if (record?.SectorPort is not { Dead: false } port || string.IsNullOrWhiteSpace(port.Name))
            throw new MtcRpcException(-32005, "No live port is recorded in that sector.");
        return record;
    }
}
