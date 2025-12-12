using System;
using System.Collections.Generic;

// SixelRenderer stub: the Sixel feature is currently paused; this stub keeps the symbol available.
static class SixelRenderer
{
    public static bool TryRender(List<ParkingReservationSystem.ParkingSpot> spots, string area, string type)
    {
        try
        {
            // Look in the data/sixel folder next to the application's data directory.
            var baseDir = ParkingReservationSystem.FileHelper.DataDirectory;
            var sixelDir = Path.Combine(baseDir, "sixel");
            if (!Directory.Exists(sixelDir)) return false;

            // Build candidate filenames (case-insensitive search).
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(area) && !string.IsNullOrWhiteSpace(type))
            {
                candidates.Add($"{area}_{type}.sixel");
                candidates.Add($"{area}-{type}.sixel");
                candidates.Add($"{type}_{area}.sixel");
            }
            if (!string.IsNullOrWhiteSpace(area)) candidates.Add($"{area}.sixel");
            if (!string.IsNullOrWhiteSpace(type)) candidates.Add($"{type}.sixel");
            candidates.Add("map.sixel");

            // Normalize candidate and search the directory for case-insensitive match
            var files = Directory.GetFiles(sixelDir);
            string? match = null;
            foreach (var cand in candidates)
            {
                match = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), cand, StringComparison.OrdinalIgnoreCase));
                if (match != null) break;
            }

            // If no exact candidate matched, try fuzzy area name match
            if (match == null && !string.IsNullOrWhiteSpace(area))
            {
                match = files.FirstOrDefault(f => Path.GetFileName(f).IndexOf(area, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            if (match == null) return false;

            // Read bytes and write directly to stdout (raw) so terminal receives sixel data unchanged.
            byte[] data = File.ReadAllBytes(match);
            using var stdout = Console.OpenStandardOutput();
            stdout.Write(data, 0, data.Length);
            stdout.Flush();

            return true;
        }
        catch
        {
            return false;
        }
    }
}
