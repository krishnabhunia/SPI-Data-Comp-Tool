using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SPI_Data_Comp_Tool
{
    /// <summary>Offline UI checks: fake release feed and installer, no downloads, installs or preference saves.</summary>
    internal static class UpdateUiChecks
    {
        public static void Run(Action<string> passed)
        {
            // Unlike normal startup, --check-ui has not entered Application.Run. A lone
            // DoEvents loop can install and then uninstall the WinForms context, so Progress<T>
            // and incomplete awaits would otherwise resume on the thread pool. Keep one real
            // message-loop lifetime around every async UI check, just as production does.
            bool previousCrossThreadChecks = Control.CheckForIllegalCrossThreadCalls;
            SynchronizationContext previousContext = SynchronizationContext.Current;
            ExceptionDispatchInfo failure = null;
            bool ranChecks = false;
            ThreadExceptionEventHandler threadFailure = (sender, e) =>
            {
                if (failure == null) failure = ExceptionDispatchInfo.Capture(e.Exception);
            };
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.ThreadException += threadFailure;
            try
            {
                using (var loopHost = new Form { ClientSize = new Size(1, 1), ShowInTaskbar = false, Text = "Offline update UI checks" })
                {
                    loopHost.Shown += (sender, e) => loopHost.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            RequireUiContext();
                            ranChecks = true;
                            RunChecks(passed);
                        }
                        catch (Exception ex)
                        {
                            if (failure == null) failure = ExceptionDispatchInfo.Capture(ex);
                        }
                        finally { loopHost.Close(); }
                    }));
                    Application.Run(loopHost);
                }
            }
            finally
            {
                Application.ThreadException -= threadFailure;
                Control.CheckForIllegalCrossThreadCalls = previousCrossThreadChecks;
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }
            if (failure != null) failure.Throw();
            Require(ranChecks, "The update UI message loop closed before running the checks.");
        }

        private static void RunChecks(Action<string> passed)
        {
            CheckVersionWindowsRules();
            passed("Update and Downgrade rules: exact filter names, newer/older sides, the newest release selected for you, which installs ask.");
            CheckUpdateAndDowngradeTabs();
            passed("Update lists only newer and Downgrade only older compatible versions, each with its own filters; opening them stays offline.");
            CheckEarlierBetaLabels();
            passed("Historical higher-numbered betas remain selectable but are not labeled Latest beta; notes and confirmation warn about later Normal fixes.");
            CheckDownloadAndConfirmation();
            passed("Only a matching verified download can install; a release update asks nothing, a beta update and every downgrade ask; busy tools block.");
            CheckUiThreadMarshalling();
            passed("Worker-thread release results and download progress return to the UI thread; late progress after completion/disposal is ignored.");
            CheckCancellationAndDisposal();
            passed("Update check/download cancellation, stale completions and disposal cannot enable installation or overwrite newer results.");
            CheckConsolidatedUpdater();
            passed("The app has one updater implementation; build status shows the running Normal/Beta channel, not the release filter.");
            CheckShortUpdatesViewport();
            passed("Update actions remain visible in short viewports; release lists and notes yield height while their content remains scrollable.");
            CheckSettingsNavigation();
            passed("Settings > Update and Settings > Downgrade are the only entries (rail only, no Help menu), keep other settings sections and stay usable at minimum size.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void RequireUiContext()
        {
            Require(Application.MessageLoop && SynchronizationContext.Current is WindowsFormsSynchronizationContext,
                "Async updater checks must run inside the production-style WinForms message loop and synchronization context.");
        }

        private static T Find<T>(Control root, string name) where T : Control
        {
            var result = root.Controls.Find(name, true).OfType<T>().SingleOrDefault();
            if (result == null) throw new InvalidOperationException("Missing update control: " + name);
            return result;
        }

        private static void Complete(Task task)
        {
            RequireUiContext();
            var timer = Stopwatch.StartNew();
            while (!task.IsCompleted)
            {
                Application.DoEvents();
                if (timer.Elapsed > TimeSpan.FromSeconds(10)) throw new InvalidOperationException("Offline update UI check timed out.");
                Thread.Sleep(1);
            }
            task.GetAwaiter().GetResult();
            Application.DoEvents();
            RequireUiContext();
        }

        private static Form Host(UpdatesControl updates)
        {
            var host = new Form { ClientSize = new Size(860, 620), Text = "Synthetic update UI check" };
            host.Controls.Add(updates);
            host.Show();
            Application.DoEvents();
            RequireUiContext();
            return host;
        }

        private static UpdateRelease Release(string version, bool installer = true, bool portable = true, bool checksum = true)
        {
            UpdateVersion parsed;
            Require(UpdateVersion.TryParse(version, out parsed), "Synthetic version is invalid.");
            return new UpdateRelease
            {
                Version = parsed, Tag = "v" + version, Name = "Synthetic release " + version,
                PublishedAt = new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero),
                Notes = "Synthetic plain text notes.\r\n<b>This is text, not an HTML control.</b>",
                Installer = installer ? new UpdateAsset { Name = "synthetic-setup.exe" } : null,
                Portable = portable ? new UpdateAsset { Name = "synthetic-portable.zip" } : null,
                Checksums = checksum ? new UpdateAsset { Name = "SHA256SUMS.txt" } : null,
            };
        }

        private static DownloadedUpdate Package(UpdateRelease release, UpdateInstallKind kind)
        {
            return new DownloadedUpdate
            {
                Release = release, Kind = kind, FilePath = "synthetic-only-package-not-on-disk",
                Sha256 = new string('a', 64),
            };
        }

        private static void CheckVersionWindowsRules()
        {
            Require(VersionWindows.UpdateFilters.SequenceEqual(new[] { "All", "New Release", "Beta Updates" }) &&
                VersionWindows.DowngradeFilters.SequenceEqual(new[] { "All Older Version", "Old Beta Version", "Old Release Version" }),
                "The Update or Downgrade filter names changed.");
            Require(!VersionWindows.Asks(Release("3.0.0"), false) && VersionWindows.Asks(Release("3.1.0-beta001"), false) &&
                VersionWindows.Asks(Release("2.0.0"), true) && VersionWindows.Asks(Release("2.0.0-beta001"), true),
                "A release update must not ask, a beta update must ask once and every downgrade must ask.");
            Require(VersionWindows.FilterFromChannel(UpdateChannel.Normal) == 1 && VersionWindows.FilterFromChannel(UpdateChannel.Beta) == 2 &&
                VersionWindows.FilterFromChannel(UpdateChannel.All) == 0 &&
                VersionWindows.ChannelFromFilter(1) == UpdateChannel.Normal && VersionWindows.ChannelFromFilter(2) == UpdateChannel.Beta &&
                VersionWindows.ChannelFromFilter(0) == UpdateChannel.All,
                "The remembered Normal / Beta / All choice does not map to New Release / Beta Updates / All.");
            UpdateVersion current;
            Require(UpdateVersion.TryParse("3.0.0", out current), "Synthetic version is invalid.");
            var mixed = new[] { Release("2.0.0"), Release("3.0.0"), Release("3.1.0-beta001"), Release("2.5.0-beta002"), Release("4.0.0") };
            Require(VersionWindows.Side(mixed, current, false).Select(r => r.Tag).SequenceEqual(new[] { "v4.0.0", "v3.1.0-beta001" }) &&
                VersionWindows.Side(mixed, current, true).Select(r => r.Tag).SequenceEqual(new[] { "v2.5.0-beta002", "v2.0.0" }),
                "Update must list only newer versions and Downgrade only older ones, newest first, never the running one.");
            Require(VersionWindows.Side(mixed, null, true).Count == 0 && VersionWindows.Side(mixed, null, false).Count == mixed.Length,
                "A build with an unknown version must list everything in Update and nothing in Downgrade.");
            var older = VersionWindows.Side(mixed, current, true);
            Require(VersionWindows.Apply(older, true, 1).All(r => r.Version.IsBeta) && VersionWindows.Apply(older, true, 2).All(r => !r.Version.IsBeta) &&
                VersionWindows.Apply(older, true, 0).Count == 2, "Old Beta Version / Old Release Version filter the wrong lines.");
            var newer = VersionWindows.Side(mixed, current, false);
            Require(VersionWindows.Apply(newer, false, 1).Single().Tag == "v4.0.0" && VersionWindows.Apply(newer, false, 2).Single().Tag == "v3.1.0-beta001",
                "New Release / Beta Updates filter the wrong lines.");
            Require(VersionWindows.Preselect(newer).Tag == "v4.0.0" && VersionWindows.Preselect(older).Tag == "v2.0.0" &&
                VersionWindows.Preselect(older, "v2.5.0-beta002").Tag == "v2.5.0-beta002" &&
                VersionWindows.Preselect(VersionWindows.Apply(newer, false, 2)).Tag == "v3.1.0-beta001" &&
                VersionWindows.Preselect(new List<UpdateRelease>()) == null,
                "The newest release (else the newest line) is not the one selected for you, or a still-listed choice was lost.");
            Require(VersionWindows.Empty(false, 0, true).Contains("up to date") && VersionWindows.Empty(false, 1, true).Contains("no newer release") &&
                VersionWindows.Empty(false, 2, true).Contains("no newer beta") && VersionWindows.Empty(true, 0, true).Contains("no older version") &&
                VersionWindows.Empty(true, 1, true).Contains("no older beta") && VersionWindows.Empty(true, 2, true).Contains("no older release") &&
                VersionWindows.Empty(true, 0, false).Contains("not a published one"),
                "An empty Update or Downgrade list does not say why.");
        }

        private static void CheckUpdateAndDowngradeTabs()
        {
            var feed = new FakeFeed
            {
                Releases = new List<UpdateRelease>
                {
                    Release("2.9.0"), Release("2.10.0-beta001"), Release("10.0.0"), Release("2.10.0"),
                    Release("2.10.0-beta002"), Release("20.0.0", installer: false, portable: false),
                    Release("30.0.0", checksum: false),
                },
            };
            var installer = new FakeInstaller();
            var updates = new UpdatesControl(feed, installer, false, "2.9.0", true);
            using (var host = Host(updates))
            {
                var list = Find<ListView>(updates, "lv_UpdateReleases");
                Require(feed.Checks == 0 && feed.Downloads == 0 && installer.Installs == 0, "Opening Update performed external work.");
                Require(updates.Name == "updatesControl" && !updates.Older && updates.Filter == 0 && list.Items.Count == 0 &&
                    Enumerable.Range(0, 3).Select(i => Find<RadioButton>(updates, "rb_VersionFilter" + i).Text)
                        .SequenceEqual(VersionWindows.UpdateFilters) && Find<RadioButton>(updates, "rb_VersionFilter0").Checked,
                    "Update must start on All with its three filters and no assumed list.");
                Require(!Find<Button>(updates, "btn_DownloadUpdate").Enabled && !Find<Button>(updates, "btn_InstallUpdate").Enabled,
                    "Download or install was enabled before a check.");
                Complete(updates.CheckForUpdatesAsync());
                Require(list.Items.Cast<ListViewItem>().Select(item => item.Text)
                        .SequenceEqual(new[] { "v10.0.0", "v2.10.0", "v2.10.0-beta002", "v2.10.0-beta001" }),
                    "Update must list only newer compatible versions, newest first: " +
                    string.Join(", ", list.Items.Cast<ListViewItem>().Select(item => item.Text)));
                Require(list.Items[0].SubItems[3].Text.Contains("Latest release") && updates.SelectedRelease.Tag == "v10.0.0" &&
                    Find<Button>(updates, "btn_DownloadUpdate").Enabled && !Find<Button>(updates, "btn_InstallUpdate").Enabled &&
                    installer.Installs == 0 && feed.Downloads == 0,
                    "The newest release was not selected for you, or the check downloaded or installed something.");
                Require(Find<Label>(updates, "lbl_UpdateStatus").Text == "4 newer versions listed. v10.0.0 is selected: download it, then select Install & restart.",
                    "The status does not name the selected version: " + Find<Label>(updates, "lbl_UpdateStatus").Text);
                updates.SelectRelease("v2.10.0");
                updates.Filter = 1;
                Require(list.Items.Count == 2 && list.Items[0].Text == "v10.0.0" && list.Items[1].Text == "v2.10.0" &&
                    updates.SelectedRelease.Tag == "v2.10.0", "New Release lists betas or lost a choice that is still listed.");
                updates.Filter = 2;
                Require(list.Items.Count == 2 && list.Items[0].Text == "v2.10.0-beta002" && updates.SelectedRelease.Tag == "v2.10.0-beta002" &&
                    list.Items.Cast<ListViewItem>().All(item => !item.SubItems[3].Text.Contains("Latest beta")),
                    "Beta Updates lists releases, did not select its newest line or labeled a beta older than the newest release Latest beta.");
                updates.SelectRelease("v2.10.0-beta001");
                Require(Find<TextBox>(updates, "tb_UpdateReleaseNotes").Text.Contains("<b>This is text"),
                    "Release notes are not displayed as plain text.");
                Require(!Find<Button>(updates, "btn_InstallUpdate").Enabled && installer.Installs == 0,
                    "Selecting a version enabled installation before download verification.");
                host.Close();
                Require(feed.Disposals == 0, "Update disposed an injected, caller-owned feed.");
            }

            var downgrade = new UpdatesControl(feed, new FakeInstaller(), false, "2.10.0", true, older: true);
            using (var host = Host(downgrade))
            {
                var list = Find<ListView>(downgrade, "lv_UpdateReleases");
                Require(downgrade.Name == "downgradeControl" && downgrade.Older && downgrade.Filter == 0 &&
                    Enumerable.Range(0, 3).Select(i => Find<RadioButton>(downgrade, "rb_VersionFilter" + i).Text)
                        .SequenceEqual(VersionWindows.DowngradeFilters) &&
                    Find<Button>(downgrade, "btn_CheckUpdates").Text == "Check for older versions" &&
                    Find<Button>(downgrade, "btn_InstallUpdate").Text.StartsWith("Downgrade", StringComparison.Ordinal),
                    "Downgrade must start on All Older Version with its own filters and words.");
                Complete(downgrade.CheckForUpdatesAsync());
                Require(list.Items.Cast<ListViewItem>().Select(item => item.Text)
                        .SequenceEqual(new[] { "v2.10.0-beta002", "v2.10.0-beta001", "v2.9.0" }) &&
                    downgrade.SelectedRelease.Tag == "v2.9.0" &&
                    list.Items.Cast<ListViewItem>().All(item => !item.SubItems[3].Text.Contains("Latest")),
                    "Downgrade must list only older versions, select the newest older release and never call one Latest.");
                Require(Find<Label>(downgrade, "lbl_UpdateStatus").Text == "3 older versions listed. v2.9.0 is selected: download it, then select Downgrade & restart.",
                    "The Downgrade status does not name the older version: " + Find<Label>(downgrade, "lbl_UpdateStatus").Text);
                downgrade.Filter = 1;
                Require(list.Items.Count == 2 && list.Items.Cast<ListViewItem>().All(item => item.Text.Contains("-beta")),
                    "Old Beta Version lists releases.");
                downgrade.Filter = 2;
                Require(list.Items.Count == 1 && list.Items[0].Text == "v2.9.0", "Old Release Version lists betas.");
            }

            var manualFeed = new FakeFeed { Releases = new List<UpdateRelease> { Release("1.0.0") } };
            using (var manual = Host(new UpdatesControl(manualFeed, new FakeInstaller(), false, "2.9.0-dev", true, older: true)))
            {
                var manualDowngrade = manual.Controls.OfType<UpdatesControl>().Single();
                Require(Find<Label>(manual, "lbl_CurrentUpdateVersion").Text.Contains("Manual / unrecognised build") && manualFeed.Checks == 0,
                    "Unrecognised current build metadata was mislabeled as a Normal release or triggered a network check.");
                Complete(manualDowngrade.CheckForUpdatesAsync());
                Require(Find<ListView>(manualDowngrade, "lv_UpdateReleases").Items.Count == 0 &&
                    Find<Label>(manualDowngrade, "lbl_UpdateStatus").Text.Contains("not a published one"),
                    "A build with an unknown version offered an older version.");
            }

            var architectureFeed = new FakeFeed { Releases = new List<UpdateRelease> { Release("1.0.0"), Release("2.0.0", checksum: false), Release("1.5.0") } };
            using (var installed32 = Host(new UpdatesControl(architectureFeed, new FakeInstaller(), false, "1.0.0", false)))
            {
                var updates32 = installed32.Controls.OfType<UpdatesControl>().Single();
                Complete(updates32.CheckForUpdatesAsync());
                Require(Find<ListView>(updates32, "lv_UpdateReleases").Items.Count == 0,
                    "A 64-bit installer was offered to 32-bit Windows or the app silently switched installation kind.");
            }
            var portableInstaller = new FakeInstaller(UpdateInstallKind.Portable);
            using (var portable32 = Host(new UpdatesControl(architectureFeed, portableInstaller, false, "1.0.0", false)))
            {
                var updates32 = portable32.Controls.OfType<UpdatesControl>().Single();
                Complete(updates32.CheckForUpdatesAsync());
                Require(Find<ListView>(updates32, "lv_UpdateReleases").Items.Count == 1,
                    "The compatible portable build was hidden on 32-bit Windows or missing checksums were accepted.");
            }
            // From 4.6.0 the release page has only the zip: installed and MSI copies read their
            // package out of it, so a zip-only release is offered to them on 64-bit Windows.
            var zipOnlyFeed = new FakeFeed { Releases = new List<UpdateRelease> { Release("21.0.0", installer: false) } };
            foreach (UpdateInstallKind kind in new[] { UpdateInstallKind.Installed, UpdateInstallKind.Msi })
            {
                using (var zipOnly = Host(new UpdatesControl(zipOnlyFeed, new FakeInstaller(kind), false, "20.0.0", true)))
                {
                    var zipUpdates = zipOnly.Controls.OfType<UpdatesControl>().Single();
                    Complete(zipUpdates.CheckForUpdatesAsync());
                    Require(Find<ListView>(zipUpdates, "lv_UpdateReleases").Items.Count == 1, "A zip-only release was hidden from a " + kind + " copy.");
                }
                using (var zipOnly32 = Host(new UpdatesControl(zipOnlyFeed, new FakeInstaller(kind), false, "20.0.0", false)))
                {
                    var zipUpdates32 = zipOnly32.Controls.OfType<UpdatesControl>().Single();
                    Complete(zipUpdates32.CheckForUpdatesAsync());
                    Require(Find<ListView>(zipUpdates32, "lv_UpdateReleases").Items.Count == 0, "A 64-bit " + kind + " package was offered to 32-bit Windows.");
                }
            }
            // Releases before 4.6.0 have no MSI in their zip, so an MSI copy is not offered them.
            var olderFeed = new FakeFeed { Releases = new List<UpdateRelease> { Release("4.5.1"), Release("4.6.0-beta003"), Release("4.6.0-beta001"), Release("4.6.0") } };
            using (var msiCopy = Host(new UpdatesControl(olderFeed, new FakeInstaller(UpdateInstallKind.Msi), false, "4.6.0-beta003", true, older: true)))
            {
                var msiDowngrade = msiCopy.Controls.OfType<UpdatesControl>().Single();
                Complete(msiDowngrade.CheckForUpdatesAsync());
                var shown = Find<ListView>(msiDowngrade, "lv_UpdateReleases").Items.Cast<ListViewItem>().Select(item => item.Text).ToList();
                Require(shown.SequenceEqual(new[] { "v4.6.0-beta001" }), "An MSI copy was offered a release without an MSI: " + string.Join(", ", shown));
            }
            using (var beta = Host(new UpdatesControl(new FakeFeed(), new FakeInstaller(), false, "2.9.0-beta002", true)))
            {
                string label = Find<Label>(beta, "lbl_CurrentUpdateVersion").Text;
                Require(label.Contains(" |  Beta  | ") && !label.Contains("unrecognised"), "A canonical current beta lost its Beta channel label.");
            }
        }

        private static void CheckEarlierBetaLabels()
        {
            // Mirror the repository's higher-numbered, portable-only beta that predates later fixes.
            var earlier = Release("3.0.0-beta001", installer: false);
            earlier.PublishedAt = new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
            var normal = Release("2.5.8");
            normal.PublishedAt = new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
            var feed = new FakeFeed { Releases = new List<UpdateRelease> { earlier, normal } };
            var installer = new FakeInstaller(UpdateInstallKind.Portable);
            string confirmation = null;
            var updates = new UpdatesControl(feed, installer, false, "2.5.8", true, text => { confirmation = text; return false; });
            const string warning = "published before normal v2.5.8; it may lack later fixes";
            using (var host = Host(updates))
            {
                Complete(updates.CheckForUpdatesAsync());
                updates.Filter = 2;
                var list = Find<ListView>(updates, "lv_UpdateReleases");
                Require(list.Items.Count == 1 && list.Items[0].Text == "v3.0.0-beta001" &&
                    list.Items[0].SubItems[3].Text.Contains("Earlier beta") && !list.Items[0].SubItems[3].Text.Contains("Latest beta"),
                    "A historical higher-numbered beta was hidden or incorrectly recommended as Latest beta.");
                updates.SelectRelease(earlier.Tag);
                Require(Find<TextBox>(updates, "tb_UpdateReleaseNotes").Text.Contains(warning),
                    "Historical beta notes omitted the newer Normal release warning.");
                Complete(updates.DownloadSelectedAsync());
                updates.InstallSelected();
                Require(confirmation != null && confirmation.Contains(warning) && installer.Installs == 0,
                    "Historical beta confirmation omitted the warning or ignored explicit cancellation.");

                var newer = Release("2.5.9-beta001");
                newer.PublishedAt = normal.PublishedAt.AddDays(1);
                var equalPublication = Release("2.6.0-beta001");
                equalPublication.PublishedAt = normal.PublishedAt;
                feed.Releases.Add(newer);
                feed.Releases.Add(equalPublication);
                Complete(updates.CheckForUpdatesAsync());
                Require(list.Items.Count == 3 && list.Items[0].Text == "v3.0.0-beta001" && list.Items[1].Text == "v2.6.0-beta001" &&
                    list.Items[2].Text == "v2.5.9-beta001" && list.Items[2].SubItems[3].Text.Contains("Latest beta") &&
                    list.Items.Cast<ListViewItem>().Count(item => item.SubItems[3].Text.Contains("Latest beta")) == 1,
                    "Latest beta did not require both a later publication and a newer numeric version while preserving list order.");
                updates.SelectRelease(newer.Tag);
                Require(!Find<TextBox>(updates, "tb_UpdateReleaseNotes").Text.Contains(warning),
                    "A genuinely newer beta inherited the historical release warning.");
                updates.SelectRelease(equalPublication.Tag);
                string equalNotes = Find<TextBox>(updates, "tb_UpdateReleaseNotes").Text;
                Require(equalNotes.Contains("published at the same time as normal v2.5.8") && !equalNotes.Contains("published before"),
                    "A simultaneous beta was described as published before Normal.");
                Complete(updates.DownloadSelectedAsync());
                updates.InstallSelected();
                Require(confirmation.Contains("published at the same time as normal v2.5.8") && !confirmation.Contains("published before") && installer.Installs == 0,
                    "Simultaneous-beta confirmation inaccurately described its publication date or installed without approval.");
                host.Close();
            }

            // A beta of the running release, published after it, is an older version: it shows in Downgrade with its warning.
            var lowerVersion = Release("2.5.8-beta002");
            lowerVersion.PublishedAt = normal.PublishedAt.AddDays(1);
            feed.Releases.Add(lowerVersion);
            confirmation = null;
            var downgrade = new UpdatesControl(feed, installer, false, "2.5.8", true, text => { confirmation = text; return false; }, older: true);
            using (var host = Host(downgrade))
            {
                Complete(downgrade.CheckForUpdatesAsync());
                downgrade.SelectRelease(lowerVersion.Tag);
                string lowerNotes = Find<TextBox>(downgrade, "tb_UpdateReleaseNotes").Text;
                Require(lowerNotes.Contains("version is not newer than normal v2.5.8") && !lowerNotes.Contains("published before"),
                    "A later-published, lower-version beta was given a false publication-date warning.");
                Complete(downgrade.DownloadSelectedAsync());
                downgrade.InstallSelected();
                Require(confirmation != null && confirmation.Contains("version is not newer than normal v2.5.8") &&
                    !confirmation.Contains("published before") && installer.Installs == 0,
                    "Lower-version beta confirmation inaccurately described its publication date.");
                host.Close();
            }
        }

        private static void CheckDownloadAndConfirmation()
        {
            var selected = Release("2.0.0");
            var other = Release("2.5.0");
            var current = Release("3.0.0");
            var feed = new FakeFeed { Releases = new List<UpdateRelease> { selected, other, current } };
            var installer = new FakeInstaller();
            bool confirm = false;
            int prompts = 0;
            string prompt = null;
            var updates = new UpdatesControl(feed, installer, false, "3.0.0", true, text =>
            {
                prompts++;
                prompt = text;
                return confirm;
            }, older: true);
            using (var host = Host(updates))
            {
                Complete(updates.CheckForUpdatesAsync());
                updates.SelectRelease(selected.Tag);
                feed.DownloadHandler = (release, kind, progress, token) =>
                {
                    progress.Report(new UpdateDownloadProgress { BytesReceived = 20, TotalBytes = 100 });
                    var wrong = Package(release, kind);
                    wrong.Sha256 = "not-a-valid-checksum";
                    return Task.FromResult(wrong);
                };
                Complete(updates.DownloadSelectedAsync());
                Require(!Find<Button>(updates, "btn_InstallUpdate").Enabled && Find<Label>(updates, "lbl_UpdateProgress").Text.Contains("failed") &&
                    Find<ProgressBar>(updates, "pb_UpdateProgress").Value == 0,
                    "An invalid checksum enabled installation or retained in-progress/verified display state.");
                feed.DownloadHandler = (release, kind, progress, token) => Task.FromResult(Package(current, kind));
                Complete(updates.DownloadSelectedAsync());
                Require(!Find<Button>(updates, "btn_InstallUpdate").Enabled, "A different version's download enabled installation.");
                feed.DownloadHandler = null;
                Complete(updates.DownloadSelectedAsync());
                Require(Find<Button>(updates, "btn_InstallUpdate").Enabled && installer.Installs == 0,
                    "Verified download did not become installable, or installation began automatically.");
                updates.Filter = 1;
                Require(!Find<Button>(updates, "btn_InstallUpdate").Enabled &&
                    Find<Label>(updates, "lbl_UpdateStatus").Text.Contains("no older beta") &&
                    !Find<Label>(updates, "lbl_UpdateProgress").Text.Contains("SHA-256 verified"),
                    "Changing the filter retained a ready-to-install message or stale verified progress.");
                updates.Filter = 0;
                updates.SelectRelease(selected.Tag);
                Complete(updates.DownloadSelectedAsync());
                updates.SelectRelease(other.Tag);
                Require(!Find<Button>(updates, "btn_InstallUpdate").Enabled &&
                    Find<Label>(updates, "lbl_UpdateStatus").Text.StartsWith("v2.5.0 selected", StringComparison.Ordinal) &&
                    !Find<Label>(updates, "lbl_UpdateProgress").Text.Contains("SHA-256 verified"),
                    "Changing the selection retained another version's download or ready/verified text.");
                updates.SelectRelease(selected.Tag);
                Complete(updates.DownloadSelectedAsync());
                updates.InstallSelected();
                Require(prompt.Contains("DOWNGRADE") && prompt.Contains("UAC") && prompt.Contains("unsigned") && prompt.Contains("close other tools") &&
                    prompt.Contains("v2.0.0") && installer.Installs == 0,
                    "Downgrade/unsigned/unfinished-work warnings or explicit cancellation failed.");
                confirm = true;
                int promptsBeforeBlock = prompts;
                installer.Allowed = false;
                updates.InstallSelected();
                Require(installer.Installs == 0 && prompts == promptsBeforeBlock &&
                    Find<Label>(updates, "lbl_UpdateStatus").Text.Contains("Close the synthetic busy tool"),
                    "Busy tools did not block the installation handoff.");
                installer.Allowed = true;
                installer.ThrowOnInstall = true;
                updates.InstallSelected();
                Require(installer.Installs == 0 && !Find<Button>(updates, "btn_InstallUpdate").Enabled &&
                    Find<Label>(updates, "lbl_UpdateProgress").Text.Contains("download again"),
                    "A failed handoff retained an installable package or stale ready status.");
                installer.ThrowOnInstall = false;
                Complete(updates.DownloadSelectedAsync());
                updates.InstallSelected();
                updates.InstallSelected();
                Require(installer.Installs == 1 && installer.LastPackage.Release.Tag == selected.Tag &&
                    !Find<Button>(updates, "btn_InstallUpdate").Enabled,
                    "Installation did not hand off the selected version exactly once.");
                host.Close();
            }

            // Update: a release installs with no question, a beta asks once.
            var updateFeed = new FakeFeed { Releases = new List<UpdateRelease> { Release("1.0.0"), Release("2.0.0"), Release("2.1.0-beta001") } };
            var updateInstaller = new FakeInstaller();
            int updatePrompts = 0;
            bool approveBeta = false;
            var forward = new UpdatesControl(updateFeed, updateInstaller, false, "1.0.0", true, text => { updatePrompts++; return approveBeta; });
            using (var host = Host(forward))
            {
                Complete(forward.CheckForUpdatesAsync());
                Require(forward.SelectedRelease.Tag == "v2.0.0", "The newest release was not selected for you in Update.");
                Complete(forward.DownloadSelectedAsync());
                updateInstaller.Allowed = false;
                forward.InstallSelected();
                Require(updateInstaller.Installs == 0 && updatePrompts == 0 &&
                    Find<Label>(forward, "lbl_UpdateStatus").Text.Contains("Close the synthetic busy tool"),
                    "Busy tools did not block a release update.");
                updateInstaller.Allowed = true;
                forward.InstallSelected();
                Require(updateInstaller.Installs == 1 && updatePrompts == 0 && updateInstaller.LastPackage.Release.Tag == "v2.0.0",
                    "A release update asked a question or did not install the chosen version.");
                host.Close();
            }
            var betaUpdate = new UpdatesControl(updateFeed, updateInstaller, false, "1.0.0", true, text => { updatePrompts++; return approveBeta; });
            using (var host = Host(betaUpdate))
            {
                Complete(betaUpdate.CheckForUpdatesAsync());
                betaUpdate.Filter = 2;
                Require(betaUpdate.SelectedRelease.Tag == "v2.1.0-beta001", "Beta Updates did not select its newest beta.");
                Complete(betaUpdate.DownloadSelectedAsync());
                betaUpdate.InstallSelected();
                Require(updatePrompts == 1 && updateInstaller.Installs == 1, "A beta update did not ask, or installed after No.");
                approveBeta = true;
                betaUpdate.InstallSelected();
                Require(updatePrompts == 2 && updateInstaller.Installs == 2 && updateInstaller.LastPackage.Release.Tag == "v2.1.0-beta001",
                    "A confirmed beta update did not install.");
                host.Close();
            }
        }

        private static void CheckUiThreadMarshalling()
        {
            int uiThread = Thread.CurrentThread.ManagedThreadId;
            int wrongThread = 0;
            var selected = Release("2.0.0");
            var checkResult = new TaskCompletionSource<IList<UpdateRelease>>();
            var downloadResult = new TaskCompletionSource<DownloadedUpdate>();
            IProgress<UpdateDownloadProgress> reporter = null;
            var feed = new FakeFeed
            {
                CheckHandler = token => checkResult.Task,
                DownloadHandler = (release, kind, progress, token) => { reporter = progress; return downloadResult.Task; },
            };
            var installer = new FakeInstaller();
            var updates = new UpdatesControl(feed, installer, false, "1.0.0", true);
            using (var host = Host(updates))
            {
                var progressLabel = Find<Label>(updates, "lbl_UpdateProgress");
                var statusLabel = Find<Label>(updates, "lbl_UpdateStatus");
                EventHandler observeThread = (sender, e) =>
                {
                    if (Thread.CurrentThread.ManagedThreadId != uiThread) Interlocked.Exchange(ref wrongThread, 1);
                };
                progressLabel.TextChanged += observeThread;
                statusLabel.TextChanged += observeThread;

                Task checkWork = updates.CheckForUpdatesAsync();
                Complete(Task.WhenAll(checkWork, Task.Run(() => checkResult.SetResult(new List<UpdateRelease> { selected }))));
                updates.SelectRelease(selected.Tag);
                Task downloadWork = updates.DownloadSelectedAsync();
                Require(reporter != null && !downloadWork.IsCompleted, "The worker-thread download fixture did not remain pending.");
                Complete(Task.Run(() => reporter.Report(new UpdateDownloadProgress { BytesReceived = 1048576, TotalBytes = 4194304 })));
                Require(Find<ProgressBar>(updates, "pb_UpdateProgress").Value == 25 && progressLabel.Text.Contains("MB"),
                    "Worker-thread progress was not delivered to the UI while the download was pending.");
                Complete(Task.WhenAll(downloadWork, Task.Run(() => downloadResult.SetResult(Package(selected, UpdateInstallKind.Installed)))));
                Require(Find<Button>(updates, "btn_InstallUpdate").Enabled && progressLabel.Text.Contains("SHA-256 verified"),
                    "Worker-thread completion failed to publish the verified package on the UI thread.");
                Complete(Task.Run(() => reporter.Report(new UpdateDownloadProgress { BytesReceived = 1, TotalBytes = 100 })));
                Require(progressLabel.Text.Contains("SHA-256 verified") && Find<ProgressBar>(updates, "pb_UpdateProgress").Value == 100,
                    "Late worker progress overwrote the completed download state.");
                host.Close();
                Complete(Task.Run(() => reporter.Report(new UpdateDownloadProgress { BytesReceived = 2, TotalBytes = 100 })));
                Require(updates.IsDisposed && Interlocked.CompareExchange(ref wrongThread, 0, 0) == 0 && installer.Installs == 0,
                    "Progress/completion touched controls off-thread, resurrected disposed controls or installed automatically.");
            }
        }

        private static void CheckCancellationAndDisposal()
        {
            var feed = new FakeFeed();
            var installer = new FakeInstaller();
            var updates = new UpdatesControl(feed, installer, false, "1.0.0", true);
            using (var host = Host(updates))
            {
                var oldCheck = new TaskCompletionSource<IList<UpdateRelease>>();
                var newCheck = new TaskCompletionSource<IList<UpdateRelease>>();
                feed.CheckHandler = token => feed.Checks == 1 ? oldCheck.Task : newCheck.Task;
                Task oldWork = updates.CheckForUpdatesAsync();
                CancellationToken oldToken = feed.LastToken;
                Task newWork = updates.CheckForUpdatesAsync();
                Require(oldToken.IsCancellationRequested, "A refreshed check did not cancel the previous request.");
                newCheck.SetResult(new List<UpdateRelease> { Release("2.0.0") });
                Complete(newWork);
                oldCheck.SetResult(new List<UpdateRelease> { Release("9.0.0") });
                Complete(oldWork);
                var list = Find<ListView>(updates, "lv_UpdateReleases");
                Require(list.Items.Count == 1 && list.Items[0].Text == "v2.0.0", "A stale check overwrote a newer result.");
                updates.SelectRelease("v2.0.0");
                var pendingDownload = new TaskCompletionSource<DownloadedUpdate>();
                feed.DownloadHandler = (release, kind, reporter, token) => pendingDownload.Task;
                Task downloadWork = updates.DownloadSelectedAsync();
                CancellationToken downloadToken = feed.LastToken;
                Require(Find<Button>(updates, "btn_CancelUpdate").Enabled && !Find<Button>(updates, "btn_CheckUpdates").Enabled,
                    "An active download did not expose cancellation or disable conflicting actions.");
                updates.CancelOperation();
                pendingDownload.SetResult(Package(Release("2.0.0"), UpdateInstallKind.Installed));
                Complete(downloadWork);
                Require(downloadToken.IsCancellationRequested && !Find<Button>(updates, "btn_InstallUpdate").Enabled &&
                    Find<Label>(updates, "lbl_UpdateStatus").Text.Contains("cancelled") &&
                    Find<Label>(updates, "lbl_UpdateProgress").Text.Contains("cancelled") &&
                    Find<ProgressBar>(updates, "pb_UpdateProgress").Value == 0,
                    "A cancelled download became installable when its service ignored cancellation.");

                var cancelledCheck = new TaskCompletionSource<IList<UpdateRelease>>();
                feed.CheckHandler = token => cancelledCheck.Task;
                Task cancelWork = updates.CheckForUpdatesAsync();
                CancellationToken cancelToken = feed.LastToken;
                updates.CancelOperation();
                cancelledCheck.SetResult(new List<UpdateRelease> { Release("8.0.0") });
                Complete(cancelWork);
                Require(cancelToken.IsCancellationRequested && list.Items.Count == 0 &&
                    Find<Label>(updates, "lbl_UpdateStatus").Text.Contains("cancelled") &&
                    Find<Label>(updates, "lbl_UpdateProgress").Text.Contains("cancelled"),
                    "A cancelled check published releases or remained stuck in Cancelling state.");

                var immediateCancellation = new TaskCompletionSource<IList<UpdateRelease>>();
                feed.CheckHandler = token =>
                {
                    token.Register(() => immediateCancellation.TrySetCanceled());
                    return immediateCancellation.Task;
                };
                Task immediateWork = updates.CheckForUpdatesAsync();
                updates.CancelOperation();
                Complete(immediateWork);
                Require(Find<Label>(updates, "lbl_UpdateStatus").Text.Contains("cancelled") &&
                    Find<Label>(updates, "lbl_UpdateProgress").Text.Contains("cancelled") &&
                    Find<Button>(updates, "btn_CheckUpdates").Enabled,
                    "Synchronous cancellation completion was overwritten by a stale Cancelling status.");

                feed.CheckHandler = token => { throw new InvalidOperationException("Synthetic offline failure."); };
                Complete(updates.CheckForUpdatesAsync());
                Require(Find<Label>(updates, "lbl_UpdateProgress").Text.Contains("Check failed") &&
                    !Find<Button>(updates, "btn_InstallUpdate").Enabled && Find<Button>(updates, "btn_CheckUpdates").Enabled,
                    "A failed check retained Working state or did not allow retry.");

                var disposedCheck = new TaskCompletionSource<IList<UpdateRelease>>();
                feed.CheckHandler = token => disposedCheck.Task;
                Task disposedWork = updates.CheckForUpdatesAsync();
                CancellationToken disposedToken = feed.LastToken;
                host.Close();
                disposedCheck.SetResult(new List<UpdateRelease> { Release("7.0.0") });
                Complete(disposedWork);
                Require(disposedToken.IsCancellationRequested && updates.IsDisposed && installer.Installs == 0,
                    "Closing Settings failed to cancel a pending check.");
            }

            var disposeFeed = new FakeFeed { Releases = new List<UpdateRelease> { Release("2.0.0") } };
            var pending = new TaskCompletionSource<DownloadedUpdate>();
            disposeFeed.DownloadHandler = (release, kind, reporter, token) => pending.Task;
            var disposeUpdates = new UpdatesControl(disposeFeed, new FakeInstaller(), false, "1.0.0", true);
            using (var host = Host(disposeUpdates))
            {
                Complete(disposeUpdates.CheckForUpdatesAsync());
                disposeUpdates.SelectRelease("v2.0.0");
                Task work = disposeUpdates.DownloadSelectedAsync();
                CancellationToken token = disposeFeed.LastToken;
                host.Close();
                pending.SetResult(Package(Release("2.0.0"), UpdateInstallKind.Installed));
                Complete(work);
                Require(token.IsCancellationRequested && disposeUpdates.IsDisposed, "Closing Updates failed to cancel a pending download.");
            }
        }

        private static void CheckConsolidatedUpdater()
        {
            Require(MainForm.BuildVersionStatus("2.6.0") == "v2.6.0  ·  Normal" &&
                MainForm.BuildVersionStatus("2.6.0-beta006") == "v2.6.0-beta006  ·  Beta" &&
                MainForm.BuildVersionStatus("2.6.0-manual").Contains("Manual / unrecognised build") &&
                MainForm.BuildVersionStatus(null).StartsWith("Version unavailable", StringComparison.Ordinal),
                "Main window status misidentifies a normal, beta or unrecognised running build.");
            foreach (string legacyType in new[] { "UpdateDialog", "UpdateSettingsPage", "UpdateService" })
                Require(typeof(MainForm).Assembly.GetType("SPI_Data_Comp_Tool." + legacyType, false) == null,
                    "The superseded updater is still compiled: " + legacyType + ".");
        }

        private static void RequireUpdateActionsVisible(UpdatesControl updates, string context)
        {
            Rectangle viewport = updates.RectangleToScreen(updates.ClientRectangle);
            foreach (Control parent in Ancestors(updates))
                viewport = Rectangle.Intersect(viewport, parent.RectangleToScreen(parent.ClientRectangle));
            var table = Find<TableLayoutPanel>(updates, "tlp_Updates");
            foreach (string name in new[] { "btn_CheckUpdates", "btn_DownloadUpdate", "btn_CancelUpdate", "btn_InstallUpdate" })
            {
                var button = Find<Button>(updates, name);
                Rectangle bounds = button.RectangleToScreen(button.ClientRectangle);
                bool parentsContain = Ancestors(button).TakeWhile(parent => parent != updates)
                    .All(parent => parent.RectangleToScreen(parent.ClientRectangle).Contains(bounds));
                Require(button.Visible && viewport.Contains(bounds) && parentsContain,
                    context + " clips the update action " + name + ". Viewport=" + viewport + "; action=" + bounds +
                    "; table=" + table.ClientSize + "; rows=" + string.Join(",", table.GetRowHeights()) +
                    "; font=" + updates.Font.SizeInPoints + "; dpi=" + updates.DeviceDpi + ".");
            }
        }

        private static IEnumerable<Control> Ancestors(Control control)
        {
            for (Control parent = control.Parent; parent != null; parent = parent.Parent) yield return parent;
        }

        private static void CheckShortUpdatesViewport()
        {
            foreach (bool older in new[] { false, true })
            using (var updates = new UpdatesControl(new FakeFeed(), new FakeInstaller(), currentVersion: "3.0.2", older: older))
            using (var host = Host(updates))
            {
                foreach (Size size in new[] { new Size(640, 330), new Size(700, 390), new Size(860, 620) })
                {
                    host.ClientSize = size;
                    host.PerformLayout();
                    Application.DoEvents();
                    RequireUpdateActionsVisible(updates, (older ? "Downgrade" : "Update") + " viewport " + size);
                    Require(Find<ListView>(updates, "lv_UpdateReleases").Height > 24 &&
                        Find<TextBox>(updates, "tb_UpdateReleaseNotes").Height > 0,
                        "Responsive update layout discarded its release list or notes.");
                }
            }
        }

        private static void CheckSettingsNavigation()
        {
            using (var main = new MainForm())
            {
                main.Show();
                Application.DoEvents();
                Require(Find<Label>(main, "lbl_Version").Text == MainForm.BuildVersionStatus(AppVersion.Full),
                    "The main window does not show its actual build version and channel.");
                Require(main.Controls.Find("menuStrip1", true).Length == 0 && main.Controls.Find("checkForUpdatesToolStripMenuItem", true).Length == 0,
                    "A menu entry still repeats Settings > Updates.");
                // The rail's Settings entry is the only way in; reopening it reuses the same hosted page.
                Find<Button>(main, "task_settings_preferences").PerformClick();
                Application.DoEvents();
                var settings = (User_Settings)main.Shell.ActivePage;
                var log = Find<RichTextBox>(settings, "rtb_Log");
                log.Text = "Synthetic retained rules log";
                Require(ReferenceEquals(settings, main.ShowUpdatesSettings()) &&
                    main.Shell.LoadedPages.OfType<User_Settings>().Count() == 1 && !Application.OpenForms.OfType<User_Settings>().Any(form => form.TopLevel),
                    "Opening Updates created a duplicate Settings/Updates page or window.");
                var tabs = Find<TabControl>(settings, "tabs_Settings");
                Require(tabs.TabPages.Count == 5 && tabs.SelectedTab.Name == "tab_Update" && tabs.SelectedTab.Text == "Update" &&
                    settings.AcceptButton == null,
                    "Settings did not open Update or Enter can implicitly start an action.");
                Require(tabs.TabPages[3].Name == "tab_Downgrade" && tabs.TabPages[3].Text == "Downgrade" &&
                    tabs.TabPages[4].Name == "tab_About" && settings.Controls.Find("pnl_About", true).Single().Controls.OfType<AboutBox1>().Count() == 1,
                    "Downgrade is not its own tab before About, or About is not the single Settings tab that replaced the Help menu.");
                Require(tabs.TabPages.Cast<TabPage>().Count(tab => tab.Name == "tab_Update") == 1 &&
                    settings.Controls.Find("updatesControl", true).Length == 1 && settings.Controls.Find("downgradeControl", true).Length == 1 &&
                    !Find<UpdatesControl>(settings, "updatesControl").Older && Find<UpdatesControl>(settings, "downgradeControl").Older &&
                    settings.Controls.Find("cb_UpdateChannel", true).Length == 0,
                    "Settings must hold one Update and one Downgrade control, and no old channel box.");
                Require(!Find<GroupBox>(settings, "gb_Logs").Visible && Find<TableLayoutPanel>(settings, "tlp_Root").RowStyles[1].Height == 0,
                    "The unrelated log consumes the Updates workspace.");
                // A hosted page has no standalone minimum: resize the real workspace,
                // which includes navigation/header/footer space, instead of setting the page to 0x0.
                // The page is hosted in the main window's shell, so the main window sets the real minimum.
                Form owner = settings.HostWorkspace != null && settings.HostWorkspace.TopLevel ? settings.HostWorkspace : (Form)main;
                owner.Size = owner.MinimumSize;
                owner.PerformLayout();
                settings.PerformLayout();
                Application.DoEvents();
                var updates = Find<UpdatesControl>(settings, "updatesControl");
                RequireUpdateActionsVisible(updates, "Minimum Settings workspace " + owner.Size);
                settings.ShowDowngrade();
                Application.DoEvents();
                Require(tabs.SelectedTab.Name == "tab_Downgrade" && settings.AcceptButton == null && !Find<GroupBox>(settings, "gb_Logs").Visible,
                    "Downgrade did not open, or Enter / the rules log took its space.");
                RequireUpdateActionsVisible(Find<UpdatesControl>(settings, "downgradeControl"), "Minimum Settings Downgrade " + owner.Size);
                settings.ShowRules();
                Application.DoEvents();
                Require(tabs.SelectedTab.Name == "tab_Rules" && log.Text == "Synthetic retained rules log" &&
                    Find<GroupBox>(settings, "gb_Logs").Visible, "Switching back to Rules discarded its log or state.");
                settings.Close();
                main.Close();
            }
        }

        private sealed class FakeFeed : IUpdateFeed, IDisposable
        {
            public IList<UpdateRelease> Releases = new List<UpdateRelease>();
            public Func<CancellationToken, Task<IList<UpdateRelease>>> CheckHandler;
            public Func<UpdateRelease, UpdateInstallKind, IProgress<UpdateDownloadProgress>, CancellationToken, Task<DownloadedUpdate>> DownloadHandler;
            public int Checks;
            public int Downloads;
            public int Disposals;
            public CancellationToken LastToken;

            public void Dispose() { Disposals++; }

            public Task<IList<UpdateRelease>> CheckAsync(CancellationToken cancellationToken)
            {
                Checks++;
                LastToken = cancellationToken;
                return CheckHandler != null ? CheckHandler(cancellationToken) : Task.FromResult(Releases);
            }

            public Task<DownloadedUpdate> DownloadAsync(UpdateRelease release, UpdateInstallKind kind,
                IProgress<UpdateDownloadProgress> progress, CancellationToken cancellationToken)
            {
                Downloads++;
                LastToken = cancellationToken;
                return DownloadHandler != null ? DownloadHandler(release, kind, progress, cancellationToken) : Task.FromResult(Package(release, kind));
            }
        }

        private sealed class FakeInstaller : IUpdateInstaller
        {
            public UpdateInstallation Installation { get; private set; }
            public bool Allowed = true;
            public bool ThrowOnInstall;
            public int Installs;
            public DownloadedUpdate LastPackage;

            public FakeInstaller(UpdateInstallKind kind = UpdateInstallKind.Installed)
            {
                Installation = new UpdateInstallation { Kind = kind, Directory = "synthetic-only-directory" };
            }

            public bool CanInstall(out string reason)
            {
                reason = Allowed ? null : "Close the synthetic busy tool before installing.";
                return Allowed;
            }

            public void InstallAndRestart(DownloadedUpdate package, IWin32Window owner)
            {
                if (ThrowOnInstall) throw new InvalidOperationException("Synthetic handoff failure.");
                Installs++;
                LastPackage = package;
            }
        }
    }
}
