using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SPI_Data_Comp_Tool
{
    /// <summary>
    /// Updating and downgrading are two separate pipelines (design UD1, Krishna, 2 Dec 2026): the Update tab lists
    /// only versions newer than the running one, the Downgrade tab only older ones, and each has its own three
    /// filters. Every word the two tabs show about their lists lives here, so the rules can be checked without a window.
    /// </summary>
    internal static class VersionWindows
    {
        /// <summary>Update tab filters, in the order they are shown. Keep the names exactly.</summary>
        internal static readonly string[] UpdateFilters = { "All", "New Release", "Beta Updates" };

        /// <summary>Downgrade tab filters, in the order they are shown. Keep the names exactly.</summary>
        internal static readonly string[] DowngradeFilters = { "All Older Version", "Old Beta Version", "Old Release Version" };

        internal const int All = 0;

        internal static string[] Filters(bool older) { return older ? DowngradeFilters : UpdateFilters; }

        /// <summary>
        /// The versions one tab may show, newest first: newer than <paramref name="current"/> for Update, older for
        /// Downgrade. A build whose version cannot be read lists every version in Update and none in Downgrade.
        /// </summary>
        internal static List<UpdateRelease> Side(IEnumerable<UpdateRelease> releases, UpdateVersion current, bool older)
        {
            return (releases ?? Enumerable.Empty<UpdateRelease>())
                .Where(r => r != null && r.Version != null)
                .Where(r => current == null ? !older : older ? r.Version.CompareTo(current) < 0 : r.Version.CompareTo(current) > 0)
                .OrderByDescending(r => r.Version, Comparer<UpdateVersion>.Create((a, b) => a.CompareTo(b)))
                .ToList();
        }

        /// <summary>The lines a filter shows. Update: All, New Release (releases), Beta Updates (betas).
        /// Downgrade: All Older Version, Old Beta Version (betas), Old Release Version (releases).</summary>
        internal static List<UpdateRelease> Apply(IEnumerable<UpdateRelease> side, bool older, int filter)
        {
            var list = (side ?? Enumerable.Empty<UpdateRelease>()).ToList();
            bool betas = older ? filter == 1 : filter == 2;
            bool releases = older ? filter == 2 : filter == 1;
            if (betas) return list.Where(r => r.Version.IsBeta).ToList();
            if (releases) return list.Where(r => !r.Version.IsBeta).ToList();
            return list;
        }

        /// <summary>
        /// The line selected when a list is shown: the one with <paramref name="keepTag"/> when it is still there,
        /// otherwise the newest full release, otherwise the newest line.
        /// </summary>
        internal static UpdateRelease Preselect(IList<UpdateRelease> shown, string keepTag = null)
        {
            if (shown == null || shown.Count == 0) return null;
            if (keepTag != null)
            {
                var kept = shown.FirstOrDefault(r => string.Equals(r.Tag, keepTag, StringComparison.Ordinal));
                if (kept != null) return kept;
            }
            return shown.FirstOrDefault(r => !r.Version.IsBeta) ?? shown[0];
        }

        /// <summary>A release update installs straight away; a beta update asks once; every downgrade asks.</summary>
        internal static bool Asks(UpdateRelease release, bool older)
        {
            return older || (release != null && release.Version != null && release.Version.IsBeta);
        }

        /// <summary>The Update tab remembers its filter in the old channel setting: Normal = New Release,
        /// Beta = Beta Updates, All = All.</summary>
        internal static int FilterFromChannel(UpdateChannel channel)
        {
            return channel == UpdateChannel.Normal ? 1 : channel == UpdateChannel.Beta ? 2 : All;
        }

        internal static UpdateChannel ChannelFromFilter(int filter)
        {
            return filter == 1 ? UpdateChannel.Normal : filter == 2 ? UpdateChannel.Beta : UpdateChannel.All;
        }

        internal static string CheckText(bool older) { return older ? "Check for older versions" : "Check for updates"; }

        internal static string InstallText(bool older) { return older ? "Downgrade && restart" : "Install && restart"; }

        internal static string Hint(bool older)
        {
            return older
                ? "Select Check for older versions. Nothing is downloaded or installed until you choose a version."
                : "Select Check for updates. Nothing is downloaded or installed until you choose a version.";
        }

        /// <summary>What an empty list says, by tab and filter.</summary>
        internal static string Empty(bool older, int filter, bool currentKnown)
        {
            if (older && !currentKnown) return "This build's version is not a published one, so there is no older version to list.";
            if (older)
                return filter == 1 ? "There is no older beta version to go back to."
                    : filter == 2 ? "There is no older release to go back to."
                    : "There is no older version to go back to.";
            return filter == 1 ? "There is no newer release."
                : filter == 2 ? "There is no newer beta version."
                : "SPI Data Comp Tool is up to date. There is no newer version.";
        }

        /// <summary>The line under a filled list, naming the line that is selected (after a check, the one chosen for you).</summary>
        internal static string Status(bool older, int count, UpdateRelease selected)
        {
            string listed = count.ToString(CultureInfo.InvariantCulture) + (older ? " older" : " newer") +
                (count == 1 ? " version" : " versions") + " listed. ";
            string action = older ? "Downgrade & restart" : "Install & restart";
            return selected == null || selected.Version == null
                ? listed + "Choose one, download it, then select " + action + "."
                : listed + "v" + selected.Version + " is selected: download it, then select " + action + ".";
        }
    }
}
