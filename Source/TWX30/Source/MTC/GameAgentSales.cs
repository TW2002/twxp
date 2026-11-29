using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using TWXProxy.Core;

namespace MTC;

internal static class GameAgentSales
{
    internal static string? TryAnswer(string question, string directory, string game, DateOnly today, CancellationToken token)
    {
        string text = question.Trim().TrimEnd('?', '.').ToLowerInvariant();
        if (!text.StartsWith("how many ", StringComparison.Ordinal)) return null;
        int dateStart = text.LastIndexOf(' ');
        if (dateStart < 0) return null;
        string questionWithoutDate = text[..dateStart];
        if (questionWithoutDate.EndsWith(" on", StringComparison.Ordinal))
            questionWithoutDate = questionWithoutDate[..^3];
        bool distinctPorts = questionWithoutDate is "how many ports have i sold product to"
            or "how many ports did i sell product to" or "how many different ports did i sell product to";
        bool merchantSales = questionWithoutDate is "how many successful sales did merchant have"
            or "how many successful sales did planet merchant have" or "how many sales did planet merchant make"
            or "how many sales did merch make";
        if (!distinctPorts && !merchantSales) return null;
        DateOnly date;
        if (text.EndsWith(" yesterday", StringComparison.Ordinal)) date = today.AddDays(-1);
        else if (text.EndsWith(" today", StringComparison.Ordinal)) date = today;
        else if (text.Length < 10 || !DateOnly.TryParseExact(text[^10..], "yyyy-MM-dd",
                     CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return null;

        string filename = $"{date:yyyy-MM-dd} {game}.log";
        if (!Directory.Exists(directory) || SharedPaths.SanitizeFileComponent(game) != game || game.Length == 0)
            return "No saved game log is available for the selected game.";
        string? path = Directory.EnumerateFiles(directory, "*.log")
            .FirstOrDefault(file => Path.GetFileName(file).Equals(filename, StringComparison.OrdinalIgnoreCase));
        if (path == null || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            return $"No saved game log was found for {date:yyyy-MM-dd} in {game}.";
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var result = CountPlanetarySales(reader, token);
        string answer = distinctPorts
            ? $"The saved log confirms planetary sales to {result.Sectors} distinct {(result.Sectors == 1 ? "port" : "ports")}."
            : result.MerchantStarts > 0
                ? $"The saved log confirms {result.MerchantSales} successful commodity sales during {result.MerchantStarts} recorded Planet Merchant runs."
                : $"The saved log confirms {result.Sales} successful planetary commodity sales. It has no Planet Merchant start marker for attributing them to that script.";
        if (result.UnknownSector > 0)
            answer += $" {result.UnknownSector} confirmed sales had no recorded sector and could not contribute to the distinct-port count.";
        return $"{answer} Source: {Path.GetFileName(path)}.";
    }

    internal static (int Sales, int Sectors, int UnknownSector, int MerchantSales, int MerchantStarts)
        CountPlanetarySales(TextReader reader, CancellationToken token)
    {
        int sector = 0, sales = 0, unknownSector = 0;
        int merchantSales = 0, merchantStarts = 0;
        var sectors = new HashSet<int>();
        bool planetary = false, sellPrompt = false, quantityAgreed = false;
        bool merchantRunning = false;
        long? credits = null;
        while (reader.ReadLine() is { } raw)
        {
            token.ThrowIfCancellationRequested();
            string line = AnsiCodes.NormalizeTerminalText(raw).Trim();
            if (line.Contains("[Merch]", StringComparison.OrdinalIgnoreCase))
            {
                if (line.Contains("Planet Merchant starting up", StringComparison.OrdinalIgnoreCase))
                {
                    merchantStarts++;
                    merchantRunning = true;
                }
                else if (line.Contains("Planet Merchant completed", StringComparison.OrdinalIgnoreCase))
                    merchantRunning = false;
            }
            int command = line.IndexOf("Command [TL=", StringComparison.Ordinal);
            if (command >= 0)
            {
                int start = line.IndexOf("]:[", command, StringComparison.Ordinal);
                int end = start < 0 ? -1 : line.IndexOf(']', start + 3);
                sector = end < 0 || !int.TryParse(line.AsSpan(start + 3, end - start - 3), out int id) ? 0 : id;
                planetary = sellPrompt = quantityAgreed = false;
                credits = null;
            }
            if (line.Contains("Negotiate agreement with which planet", StringComparison.Ordinal))
            {
                planetary = true;
                sellPrompt = quantityAgreed = false;
                credits = null;
            }
            if (!planetary) continue;
            if (line.Contains("do you want to sell", StringComparison.Ordinal))
            {
                sellPrompt = true;
                quantityAgreed = false;
            }
            else if (sellPrompt && line.StartsWith("Agreed,", StringComparison.Ordinal))
                quantityAgreed = true;
            else if (line.StartsWith("You have ", StringComparison.Ordinal) && line.EndsWith(" credits.", StringComparison.Ordinal) &&
                     long.TryParse(line.AsSpan(9, line.Length - 18), NumberStyles.AllowThousands,
                         CultureInfo.InvariantCulture, out long balance))
            {
                if (quantityAgreed && credits is long previous && balance > previous)
                {
                    sales++;
                    if (merchantRunning) merchantSales++;
                    if (sector > 0) sectors.Add(sector);
                    else unknownSector++;
                }
                credits = balance;
                sellPrompt = quantityAgreed = false;
            }
        }
        return (sales, sectors.Count, unknownSector, merchantSales, merchantStarts);
    }
}
