using System.Globalization;
using System.Threading;

namespace MTC;

// TWGS prompt TL is a time limit, not wall time. Prefer explicit clock replies to startup reports.
internal sealed class GameTimeZoneDetector
{
    private const long ObservationWindowTicks = 15 * TimeSpan.TicksPerMinute;
    private const long ClockReplyWindowTicks = 5 * TimeSpan.TicksPerSecond;
    private long _connectedUtcTicks;
    private long _deadlineUtcTicks;
    private long _clockReplyDeadlineUtcTicks;
    private int _state;
    private string _label = string.Empty;
    private readonly object _sync = new();

    public string Label => Volatile.Read(ref _label);

    public void Reset(DateTimeOffset connectedAt)
    {
        lock (_sync)
        {
            Volatile.Write(ref _state, 0);
            Volatile.Write(ref _label, string.Empty);
            Volatile.Write(ref _clockReplyDeadlineUtcTicks, 0);
            _connectedUtcTicks = connectedAt.UtcTicks;
            _deadlineUtcTicks = connectedAt.UtcTicks + ObservationWindowTicks;
            Volatile.Write(ref _state, 1);
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            Volatile.Write(ref _state, 0);
            Volatile.Write(ref _label, string.Empty);
            Volatile.Write(ref _clockReplyDeadlineUtcTicks, 0);
        }
    }

    public void Observe(string line) => ObserveLine(line.AsSpan().Trim(), null);

    internal void Observe(string line, DateTimeOffset receivedAt) => ObserveLine(line.AsSpan().Trim(), receivedAt);

    private void ObserveLine(ReadOnlySpan<char> text, DateTimeOffset? receivedAt)
    {
        int state = Volatile.Read(ref _state);
        if (state == 0 || text.IsEmpty)
            return;

        if (text.StartsWith("Computer command ", StringComparison.OrdinalIgnoreCase))
        {
            const string help = "(?=Help)?";
            int promptEnd = text.LastIndexOf(help, StringComparison.OrdinalIgnoreCase);
            var now = receivedAt ?? DateTimeOffset.Now;
            lock (_sync)
            {
                if (_state != 0 && now.UtcTicks >= _connectedUtcTicks)
                {
                    bool requestedTime = promptEnd >= 0 &&
                        text[(promptEnd + help.Length)..].Trim().Equals("T", StringComparison.OrdinalIgnoreCase);
                    Volatile.Write(ref _clockReplyDeadlineUtcTicks,
                        requestedTime ? now.UtcTicks + ClockReplyWindowTicks : 0);
                }
            }
            return;
        }

        const string currentTime = "Current time: ";
        if (text.StartsWith(currentTime, StringComparison.OrdinalIgnoreCase))
        {
            if (TryReadClock(text[currentTime.Length..], out TimeSpan clock))
                ObserveServerTime(clock, receivedAt ?? DateTimeOffset.Now, explicitClock: true);
            return;
        }

        if (Volatile.Read(ref _clockReplyDeadlineUtcTicks) != 0)
        {
            if (text.StartsWith("Command [TL=", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("<Computer deactivated>", StringComparison.OrdinalIgnoreCase))
            {
                Volatile.Write(ref _clockReplyDeadlineUtcTicks, 0);
            }
            else if (char.IsAsciiDigit(text[0]) && DateTime.TryParseExact(text,
                         ["h:mm:ss tt ddd MMM d, yyyy", "h:mm tt ddd MMM d, yyyy"],
                         CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime clock))
            {
                ObserveServerTime(clock.TimeOfDay, receivedAt ?? DateTimeOffset.Now, explicitClock: true, computerReply: true);
                return;
            }
        }

        if (state == 1 && TryReadReportTime(text, out TimeSpan serverTime))
            ObserveServerTime(serverTime, receivedAt ?? DateTimeOffset.Now, explicitClock: false);
    }

    private void ObserveServerTime(TimeSpan serverTime, DateTimeOffset receivedAt, bool explicitClock, bool computerReply = false)
    {
        lock (_sync)
        {
            if (_state == 0 || receivedAt.UtcTicks < _connectedUtcTicks || (!explicitClock && _state != 1))
                return;
            if (computerReply)
            {
                if (_clockReplyDeadlineUtcTicks == 0 || receivedAt.UtcTicks > _clockReplyDeadlineUtcTicks)
                    return;
                Volatile.Write(ref _clockReplyDeadlineUtcTicks, 0);
            }
            if (!explicitClock && receivedAt.UtcTicks > _deadlineUtcTicks)
            {
                Volatile.Write(ref _state, 2);
                return;
            }

            int differenceSeconds = (int)(serverTime - receivedAt.TimeOfDay).TotalSeconds;
            if (differenceSeconds > 12 * 3600) differenceSeconds -= 24 * 3600;
            if (differenceSeconds < -12 * 3600) differenceSeconds += 24 * 3600;

            int quarterHours = (int)Math.Round(differenceSeconds / 900.0, MidpointRounding.AwayFromZero);
            if (Math.Abs(differenceSeconds - quarterHours * 900) > 180)
                return;

            string label = string.Empty;
            if (quarterHours != 0)
            {
                int magnitude = Math.Abs(quarterHours);
                label = magnitude % 4 == 0
                    ? $"TZ{(quarterHours > 0 ? '+' : '-')}{magnitude / 4}H"
                    : $"TZ{(quarterHours > 0 ? '+' : '-')}{magnitude / 4}:{magnitude % 4 * 15:00}";
            }

            Volatile.Write(ref _label, label);
            Volatile.Write(ref _state, 2);
        }
    }

    private static bool TryReadReportTime(ReadOnlySpan<char> text, out TimeSpan time)
    {
        time = default;
        if (text.StartsWith("-=-=-=-  Current Stats for ", StringComparison.OrdinalIgnoreCase))
        {
            text = text["-=-=-=-  Current Stats for ".Length..];
        }
        else if (text.StartsWith("Commerce report for ", StringComparison.OrdinalIgnoreCase) ||
                 text.StartsWith("Commerce report for:", StringComparison.OrdinalIgnoreCase))
        {
            int separator = text.IndexOf(": ", StringComparison.Ordinal);
            if (separator < 0) return false;
            text = text[(separator + 2)..];
        }
        else if (text.StartsWith("Trade Wars 2002 Trader Rankings : ", StringComparison.OrdinalIgnoreCase))
        {
            text = text["Trade Wars 2002 Trader Rankings : ".Length..];
            int dateEnd = text.IndexOf(' ');
            if (dateEnd < 0) return false;
            text = text[(dateEnd + 1)..];
        }
        else
        {
            return false;
        }

        return TryReadClock(text, out time);
    }

    private static bool TryReadClock(ReadOnlySpan<char> text, out TimeSpan time)
    {
        time = default;
        int am = text.IndexOf(" AM", StringComparison.OrdinalIgnoreCase);
        int pm = text.IndexOf(" PM", StringComparison.OrdinalIgnoreCase);
        int suffix = am >= 0 ? am : pm;
        if (suffix < 0) return false;
        ReadOnlySpan<char> clock = text[..(suffix + 3)];
        if (!DateTime.TryParseExact(clock, ["h:mm:ss tt", "h:mm tt"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime parsed))
            return false;

        time = parsed.TimeOfDay;
        return true;
    }
}
