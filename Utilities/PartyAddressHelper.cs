using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;

namespace Dia_CoreAPI.Utilities
{
    /// <summary>
    /// Enriches party Bill To / Ship To address lines for print views and email PDFs
    /// by appending City, State, ZipCode, and Country from TabAccGrpMaster when not
    /// already present in AddressLine1/2/3.
    /// </summary>
    public static class PartyAddressHelper
    {
        private sealed class PartyLocationRow
        {
            public string? CityCode { get; set; }
            public string? StateCode { get; set; }
            public string? ZipCode { get; set; }
            public string? CountryCode { get; set; }
        }

        private static bool IsPlaceholder(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return true;
            var v = value.Trim();
            if (v == "0" || v == "-1" || v == "-") return true;
            var lower = v.ToLowerInvariant();
            return lower == "null"
                || lower == "none"
                || lower == "n/a"
                || lower.StartsWith("select ")
                || lower == "billingcountry"
                || lower == "billingstate"
                || lower == "billingcity";
        }

        private static bool AlreadyContains(string existingCombined, string? token)
        {
            if (string.IsNullOrWhiteSpace(existingCombined) || string.IsNullOrWhiteSpace(token))
                return false;
            var cleanToken = token.Trim();
            if (cleanToken.Length <= 1) return false;
            var pattern = $@"(?<![A-Za-z0-9]){Regex.Escape(cleanToken)}(?![A-Za-z0-9])";
            return Regex.IsMatch(existingCombined, pattern, RegexOptions.IgnoreCase);
        }

        private static async Task<string?> ResolveIfNumericIdAsync(
            ISqlDataAccess sqlDataAccess,
            string companyId,
            string? rawValue,
            string tableName,
            string nameColumn)
        {
            if (IsPlaceholder(rawValue)) return null;
            var trimmed = rawValue!.Trim();

            if (!long.TryParse(trimmed, out long id) || id <= 0)
                return trimmed;

            try
            {
                var resolved = await sqlDataAccess.ExecuteQuerySingle<string>(
                    $"SELECT TOP 1 {nameColumn} FROM {tableName} WHERE ID = @Id",
                    new { Id = id },
                    companyId);

                return IsPlaceholder(resolved) ? null : resolved!.Trim();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Returns an enriched AddressLine3 (appending City, State Zip, Country from TabAccGrpMaster
        /// if missing from AddressLine1/2/3). Safe fallback: returns original addr3 on any error.
        /// </summary>
        public static async Task<string?> EnrichAddressLine3Async(
            ISqlDataAccess sqlDataAccess,
            string companyId,
            string? partyName,
            string? partyCodeText,
            string? addr1,
            string? addr2,
            string? addr3)
        {
            if (sqlDataAccess == null || string.IsNullOrWhiteSpace(companyId))
                return addr3;

            try
            {
                PartyLocationRow? loc = null;

                if (long.TryParse(partyCodeText?.Trim(), out long partyCode) && partyCode > 0)
                {
                    loc = await sqlDataAccess.ExecuteQuerySingle<PartyLocationRow>(
                        "SELECT TOP 1 CityCode, StateCode, ZipCode, CountryCode FROM TabAccGrpMaster WHERE AccGrpCode = @Code",
                        new { Code = partyCode },
                        companyId);
                }

                if (loc == null && !string.IsNullOrWhiteSpace(partyName))
                {
                    loc = await sqlDataAccess.ExecuteQuerySingle<PartyLocationRow>(
                        "SELECT TOP 1 CityCode, StateCode, ZipCode, CountryCode FROM TabAccGrpMaster WHERE AccGrpName = @Name AND ISNULL(DeleteFlag, 0) <> 1",
                        new { Name = partyName.Trim() },
                        companyId);
                }

                if (loc == null)
                    return addr3;

                var city = await ResolveIfNumericIdAsync(sqlDataAccess, companyId, loc.CityCode, "TabCityMaster", "CityName");
                var state = await ResolveIfNumericIdAsync(sqlDataAccess, companyId, loc.StateCode, "TabStateMaster", "StateName");
                var zip = IsPlaceholder(loc.ZipCode) ? null : loc.ZipCode!.Trim();
                var country = await ResolveIfNumericIdAsync(sqlDataAccess, companyId, loc.CountryCode, "TabCountryMaster", "CountryName");

                var existing = string.Join(" ", new[] { addr1, addr2, addr3 }.Where(s => !string.IsNullOrWhiteSpace(s)));

                if (AlreadyContains(existing, city)) city = null;
                if (AlreadyContains(existing, state)) state = null;
                if (AlreadyContains(existing, zip)) zip = null;
                if (AlreadyContains(existing, country)) country = null;

                // Format like: "New York, NY 10036, USA"
                var stateZip = string.Join(" ", new[] { state, zip }.Where(s => !string.IsNullOrWhiteSpace(s)));
                var parts = new[] { city, stateZip, country }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();

                if (parts.Count == 0)
                    return addr3;

                var cityLine = string.Join(", ", parts);

                if (string.IsNullOrWhiteSpace(addr3))
                    return cityLine;

                return $"{addr3.Trim()}\n{cityLine}";
            }
            catch
            {
                return addr3;
            }
        }
    }
}

