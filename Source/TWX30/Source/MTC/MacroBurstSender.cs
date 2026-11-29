using System;
using System.Threading.Tasks;

namespace MTC;

internal static class MacroBurstSender
{
    private const int MaxRepeatsPerBurst = 1000;
    private const int MaxBytesPerBurst = 1024 * 1024;

    internal static async Task<string?> SendAsync(byte[] payload, int count, Action<byte[]> send, Func<bool> isConnected)
    {
        if (count < 1)
            return "Enter a positive number of macro plays.";
        if (payload.Length == 0)
            return null;

        int repeatsPerBurst = Math.Min(MaxRepeatsPerBurst, Math.Max(1, MaxBytesPerBurst / payload.Length));
        byte[]? fullBurst = null;
        int remaining = count;
        while (remaining > 0)
        {
            if (!isConnected())
                return "Macro playback stopped because the game connection closed.";

            int repeats = Math.Min(remaining, repeatsPerBurst);
            byte[] burst;
            if (repeats == 1)
            {
                burst = payload;
            }
            else if (repeats == repeatsPerBurst && fullBurst != null)
            {
                burst = fullBurst;
            }
            else
            {
                burst = new byte[checked(payload.Length * repeats)];
                for (int offset = 0; offset < burst.Length; offset += payload.Length)
                    Buffer.BlockCopy(payload, 0, burst, offset, payload.Length);
                if (repeats == repeatsPerBurst)
                    fullBurst = burst;
            }

            send(burst);
            remaining -= repeats;
            if (remaining > 0)
                await Task.Yield();
        }

        return null;
    }
}
