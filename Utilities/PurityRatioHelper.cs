using System;
using System.Collections.Generic;
using System.Linq;
using Dia_CoreAPI.DTOs.Masters;

namespace Dia_CoreAPI.Utilities
{
    /// <summary>
    /// Lookup between TabJewMetalPurityMaster's MetalPurityID and MetalPurityToPureRatio
    /// for Jewellery Stock Excel import.
    /// </summary>
    public static class PurityRatioHelper
    {
        public static string ResolvePurityByRatio(
            IEnumerable<JewMetalPurityMaster>? purities,
            string? metalType,
            double pureRatio)
        {
            if (purities == null || pureRatio <= 0)
                return string.Empty;

            var candidates = FilterByMetal(purities, metalType)
                .Where(p => !string.IsNullOrWhiteSpace(p.MetalPurityID) && p.MetalPurityToPureRatio > 0)
                .ToList();

            if (candidates.Count == 0)
                return string.Empty;

            // 1. Exact / near-exact float match (e.g. 0.752 == 0.752, 0.9166 ~= 0.9166)
            var exact = candidates
                .Select(c => new { c.MetalPurityID, Diff = Math.Abs(c.MetalPurityToPureRatio - pureRatio) })
                .Where(x => x.Diff <= 0.0001)
                .OrderBy(x => x.Diff)
                .FirstOrDefault();
            if (exact != null)
                return exact.MetalPurityID.Trim();

            // 2. 3-decimal rounded match (e.g. 0.583 matches SQL float 0.58299999999999996)
            double targetRounded3 = Math.Round(pureRatio * 1000.0, MidpointRounding.AwayFromZero);
            var rounded = candidates
                .Where(c => Math.Round(c.MetalPurityToPureRatio * 1000.0, MidpointRounding.AwayFromZero) == targetRounded3)
                .Select(c => new { c.MetalPurityID, Diff = Math.Abs(c.MetalPurityToPureRatio - pureRatio) })
                .OrderBy(x => x.Diff)
                .FirstOrDefault();
            if (rounded != null)
                return rounded.MetalPurityID.Trim();

            // 3. 3-decimal floored match (e.g. 0.916 matches 0.9166)
            double targetFloored3 = Math.Floor(pureRatio * 1000.0 + 1e-9);
            var floored = candidates
                .Where(c => Math.Floor(c.MetalPurityToPureRatio * 1000.0 + 1e-9) == targetFloored3)
                .Select(c => new { c.MetalPurityID, Diff = Math.Abs(c.MetalPurityToPureRatio - pureRatio) })
                .OrderBy(x => x.Diff)
                .FirstOrDefault();

            return floored?.MetalPurityID.Trim() ?? string.Empty;
        }

        public static (string Purity, double Ratio) ResolveRatioByPurity(
            IEnumerable<JewMetalPurityMaster>? purities,
            string? metalType,
            string? purity)
        {
            if (purities == null || string.IsNullOrWhiteSpace(purity))
                return (purity?.Trim() ?? string.Empty, 0);

            string targetPurity = purity.Trim();
            var match = FilterByMetal(purities, metalType)
                .FirstOrDefault(p => string.Equals(p.MetalPurityID?.Trim(), targetPurity, StringComparison.OrdinalIgnoreCase));

            if (match == null)
                return (targetPurity, 0);

            return (match.MetalPurityID.Trim(), match.MetalPurityToPureRatio);
        }

        private static IEnumerable<JewMetalPurityMaster> FilterByMetal(
            IEnumerable<JewMetalPurityMaster> purities,
            string? metalType)
        {
            if (string.IsNullOrWhiteSpace(metalType))
                return purities;

            string trimmedMetal = metalType.Trim();
            return purities.Where(p =>
                string.IsNullOrWhiteSpace(p.Metal) ||
                string.Equals(p.Metal.Trim(), trimmedMetal, StringComparison.OrdinalIgnoreCase));
        }
    }
}
