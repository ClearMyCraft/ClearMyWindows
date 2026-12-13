using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClearMyWindows.Core.Demo;
using ClearMyWindows.Core.Diagnostics;
using ClearMyWindows.Core.Hygiene;
using ClearMyWindows.Core.Integration;
using ClearMyWindows.Core.Localization;
using ClearMyWindows.Core.Media;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Updater;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Tests;

public sealed class Wave3CapabilitiesTests
{
    [Fact]
    public async Task WingetUpdaterManager_IsStrictlyOfflineOptOutByDefault_AndParsesRealisticUpgradeTables()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        string settingsFile = Path.Combine(sandbox.RootPath, "winget-updater.json");

        int executorInvocations = 0;
        List<string> lastCapturedArgs = [];

        const string sampleWingetStdout =
            "\r   - \r   \\ \r   | \r   / \r" +
            "  ████████████████████▒▒▒▒▒▒▒▒▒▒  1024 KB / 2048 KB\r\n" +
            "Name                                    Id                                Version         Available       Source\r\n" +
            "----------------------------------------------------------------------------------------------------------------\r\n" +
            "Microsoft Visual Studio Code            Microsoft.VisualStudioCode        1.95.3          1.96.2          winget\r\n" +
            "Legacy Capture Utility                  Contoso.CaptureUtility            < 1.0           1.4.2           winget\r\n" +
            "OBS Studio (64-bit)                     OBSProject.OBSStudio              < 31.0.0        31.0.2          winget\r\n" +
            "7-Zip 24.08 (x64)                       7zip.7zip                         Unknown         24.09           winget\r\n" +
            "Windows Terminal                        9N0DX20HK701                      1.20.11781.0    1.21.3231.0     msstore\r\n" +
            "5 upgrades available.\r\n";

        WingetUpdaterManager updater = new(
            paths: paths,
            settingsFilePath: settingsFile,
            processExecutorOverride: (args, _) =>
            {
                executorInvocations++;
                lastCapturedArgs = args.ToList();
                return Task.FromResult((0, sampleWingetStdout, string.Empty));
            });

        // 1. Strictly disabled by default: refuses both Check and Upgrade without ever invoking winget
        Assert.False(updater.IsOptInEnabled);

        WingetCheckResult blockedCheck = await updater.CheckWithoutInstallingAsync();
        Assert.False(blockedCheck.Succeeded);
        Assert.True(blockedCheck.RefusedBecauseOptOut);
        Assert.Empty(blockedCheck.Candidates);
        Assert.Equal(0, executorInvocations);

        WingetUpgradeResult blockedUpgrade = await updater.UpgradeSelectedAsync(
        [
            new WingetUpdateCandidate
            {
                Name = "Git",
                PackageId = "Git.Git",
                CurrentVersion = "2.47.0",
                AvailableVersion = "2.47.1",
                Source = "winget",
                SafetyReason = "Official vendor package."
            }
        ]);
        Assert.False(blockedUpgrade.Succeeded);
        Assert.True(blockedUpgrade.RefusedBecauseOptOut);
        Assert.Equal(0, executorInvocations);

        // 2. Enabling opt-in persists to disk and allows non-destructive "Check Without Installing"
        updater.SetOptInEnabled(true);
        Assert.True(updater.IsOptInEnabled);

        WingetUpdaterManager reloadedUpdater = new(paths: paths, settingsFilePath: settingsFile);
        Assert.True(reloadedUpdater.IsOptInEnabled);

        WingetCheckResult checkRes = await updater.CheckWithoutInstallingAsync();
        Assert.True(checkRes.Succeeded);
        Assert.False(checkRes.RefusedBecauseOptOut);
        Assert.Equal(1, executorInvocations);
        Assert.Equal(
            ["upgrade", "--include-unknown", "--accept-source-agreements", "--disable-interactivity"],
            lastCapturedArgs);

        Assert.Equal(5, checkRes.Candidates.Count);

        WingetUpdateCandidate vscode = Assert.Single(checkRes.Candidates, c => c.PackageId == "Microsoft.VisualStudioCode");
        Assert.Equal("Microsoft Visual Studio Code", vscode.Name);
        Assert.Equal("1.95.3", vscode.CurrentVersion);
        Assert.Equal("1.96.2", vscode.AvailableVersion);
        Assert.Equal("winget", vscode.Source);
        Assert.Contains("--id Microsoft.VisualStudioCode --exact --silent", vscode.UpgradeCommand, StringComparison.Ordinal);

        WingetUpdateCandidate lt1 = Assert.Single(checkRes.Candidates, c => c.PackageId == "Contoso.CaptureUtility");
        Assert.Equal("Legacy Capture Utility", lt1.Name);
        Assert.Equal("< 1.0", lt1.CurrentVersion);
        Assert.Equal("1.4.2", lt1.AvailableVersion);

        WingetUpdateCandidate unknownVer = Assert.Single(checkRes.Candidates, c => c.PackageId == "7zip.7zip");
        Assert.Equal("Unknown", unknownVer.CurrentVersion);
        Assert.Equal("24.09", unknownVer.AvailableVersion);

        WingetUpdateCandidate storePkg = Assert.Single(checkRes.Candidates, c => c.PackageId == "9N0DX20HK701");
        Assert.Equal("msstore", storePkg.Source);

        // 3. Localized UTF-8 headers (Japanese & German) + UTF-8 box-drawing separator lines
        const string utf8LocalizedTable = """
            名前                                  ID                          バージョン    利用可能      ソース
            ────────────────────────────────────────────────────────────────────────────────────────────────
            PowerToys (Preview)…                  Microsoft.PowerToys         0.86.0        0.87.1        winget
            Git for Windows                       Git.Git                     < 2.47.0      2.47.1        winget
            2 件のアップグレードを利用できます。
            """;

        IReadOnlyList<WingetUpdateCandidate> utf8Parsed = WingetUpdaterManager.ParseWingetUpgradeOutput(utf8LocalizedTable);
        Assert.Equal(2, utf8Parsed.Count);
        Assert.Contains(utf8Parsed, c => c.PackageId == "Microsoft.PowerToys" && c.Name == "PowerToys (Preview)…");
        Assert.Contains(utf8Parsed, c => c.PackageId == "Git.Git" && c.CurrentVersion == "< 2.47.0" && c.AvailableVersion == "2.47.1");
    }

    [Fact]
    public async Task PhotoSimilarityScanner_Computes2DLaplacianSharpness_FlagsBlurryPhotosUnchecked_AndKeepsSharpestBurstShot()
    {
        using TempTestSandbox sandbox = new();
        string photosDir = Path.Combine(sandbox.RootPath, "CameraRoll");
        Directory.CreateDirectory(photosDir);

        // 1. Crisp high-contrast checkerboard image -> very high 2D Laplacian variance
        string sharpCheckerPath = Path.Combine(photosDir, "sharp_checkerboard.png");
        WriteSyntheticRgbPng(sharpCheckerPath, 40, 40, (x, y, _, _) =>
        {
            byte v = ((x + y) % 2 == 0) ? (byte)245 : (byte)15;
            return (v, v, v);
        });

        // 2. Uniform / out-of-focus blurry image -> near-zero 2D Laplacian variance
        string blurryUniformPath = Path.Combine(photosDir, "blurry_out_of_focus.png");
        WriteSyntheticRgbPng(blurryUniformPath, 40, 40, (x, y, w, _) =>
        {
            // Very gentle low-contrast wash (120..126 across 40px -> step <= 1)
            byte v = (byte)(120 + (x * 6 / w));
            return (v, v, v);
        });

        double sharpScore = PhotoSimilarityScanner.ComputeLaplacianSharpness(sharpCheckerPath);
        double blurryScore = PhotoSimilarityScanner.ComputeLaplacianSharpness(blurryUniformPath);

        Assert.True(sharpScore > 100_000.0, $"Expected sharp checkerboard variance > 100,000, got {sharpScore}");
        Assert.True(blurryScore < 10.0, $"Expected uniform blurry variance < 10, got {blurryScore}");

        PhotoSimilarityScanner scanner = new(maxHammingDistance: 6);
        IReadOnlyList<BlurryPhotoEntry> blurryEntries = await scanner.ScanBlurryPhotosAsync(
            [photosDir],
            blurVarianceThreshold: 85.0);

        BlurryPhotoEntry flaggedBlurry = Assert.Single(blurryEntries);
        Assert.Equal(blurryUniformPath, flaggedBlurry.FilePath);

        // Blurry scan items must NEVER be pre-selected without user review
        IReadOnlyList<ScanItem> blurryItems = scanner.BuildBlurryScanItems(blurryEntries);
        ScanItem blurryScanItem = Assert.Single(blurryItems);
        Assert.False(blurryScanItem.IsSelectedByDefault);
        Assert.Equal(CleanupSafetyLevel.OptIn, blurryScanItem.SafetyLevel);

        // 3. Burst cluster test: two same-resolution burst shots with matching 9x8 macro horizontal gradient
        //    where one shot has sharp fine texture and the other is motion-blurred -> sharpest must be BestKeepPhoto!
        string burstDir = Path.Combine(sandbox.RootPath, "BurstPair");
        Directory.CreateDirectory(burstDir);

        string blurryBurst = Path.Combine(burstDir, "IMG_0001_soft_first.png");
        WriteSyntheticRgbPng(blurryBurst, 54, 54, (x, _, w, _) =>
        {
            byte baseGrad = (byte)(30 + (x * 180 / w));
            return (baseGrad, baseGrad, baseGrad);
        });

        string sharpBurst = Path.Combine(burstDir, "IMG_0002_crisp_second.png");
        WriteSyntheticRgbPng(sharpBurst, 54, 54, (x, y, w, _) =>
        {
            int baseGrad = 30 + (x * 180 / w);
            int detail = ((x + y) % 2 == 0) ? 8 : -8;
            byte v = (byte)Math.Clamp(baseGrad + detail, 0, 255);
            return (v, v, v);
        });

        IReadOnlyList<SimilarPhotoCluster> burstClusters = scanner.ScanDirectories([burstDir]);
        SimilarPhotoCluster burstCluster = Assert.Single(burstClusters);
        Assert.Equal(sharpBurst, burstCluster.BestKeepPhoto.FilePath);
        Assert.True(burstCluster.BestKeepPhoto.LaplacianSharpness > burstCluster.SimilarPhotos[0].Photo.LaplacianSharpness);

        IReadOnlyList<ScanItem> clusterItems = scanner.BuildScanItems(burstClusters);
        Assert.All(clusterItems, item => Assert.False(item.IsSelectedByDefault));
        Assert.Contains(clusterItems, item => item.Path == sharpBurst && item.WarningBadge == "Best Shot · Keep");
    }

    [Fact]
    public async Task PersistenceAuditor_FlagsProxyPacAndIfeoHijacks_AndUninstallLeftoverSnapshotTracker_DetectsDiffs()
    {
        // 1. PersistenceAuditor: WinINet Proxy / AutoConfigURL PAC & IFEO Debugger hijacks
        InMemoryUserRegistryBackend hkcu = new();
        InMemoryUserRegistryBackend hklm = new();

        PersistenceAuditor cleanAuditor = new(hkcu, hklm);
        Assert.Empty(await cleanAuditor.AuditAsync());

        // Disabled manual proxy (ProxyEnable = 0) should NOT be flagged even if stale ProxyServer string remains
        hkcu.SetDword(PersistenceAuditor.InternetSettingsSubKeyPath, "ProxyEnable", 0);
        hkcu.SetString(PersistenceAuditor.InternetSettingsSubKeyPath, "ProxyServer", "10.0.0.10:8080");
        Assert.Empty(await cleanAuditor.AuditAsync());

        // Active PAC AutoConfigURL + active loopback ProxyServer + IFEO Debugger hijack
        hkcu.SetString(PersistenceAuditor.InternetSettingsSubKeyPath, "AutoConfigURL", "http://198.51.100.77/hijack.pac");
        hkcu.SetDword(PersistenceAuditor.InternetSettingsSubKeyPath, "ProxyEnable", 1);
        hkcu.SetString(PersistenceAuditor.InternetSettingsSubKeyPath, "ProxyServer", "127.0.0.1:8899");

        hklm.SetString(
            $@"{PersistenceAuditor.IfeoSubKeyPath}\taskmgr.exe",
            "Debugger",
            @"powershell.exe -WindowStyle Hidden -File C:\Users\Alex\AppData\Roaming\Hook\replace.ps1");

        IReadOnlyList<PersistenceFinding> findings = await cleanAuditor.AuditAsync();
        Assert.Equal(3, findings.Count);

        PersistenceFinding pacFinding = Assert.Single(findings, f => f.Id == "persist-proxy:autoconfigurl");
        Assert.Equal("Proxy / PAC", pacFinding.SourceKind);
        Assert.Contains("AutoConfigURL", pacFinding.FlagReason, StringComparison.OrdinalIgnoreCase);

        PersistenceFinding proxyFinding = Assert.Single(findings, f => f.Id == "persist-proxy:proxyserver");
        Assert.Contains("127.0.0.1", proxyFinding.FlagReason, StringComparison.OrdinalIgnoreCase);

        PersistenceFinding ifeoFinding = Assert.Single(findings, f => f.SourceKind == "IFEO Debugger");
        Assert.Contains("taskmgr.exe", ifeoFinding.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AppData", ifeoFinding.FlagReason, StringComparison.OrdinalIgnoreCase);

        // 2. UninstallLeftoverSnapshotTracker: baseline capture + diff detection of newly uninstalled apps
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        ExclusionStore exclusions = new(Path.Combine(sandbox.RootPath, "excl.json"), paths);
        string snapPath = Path.Combine(sandbox.RootPath, "uninstall-snap.json");

        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Roaming\AlphaEditor\settings.json", 4096);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Roaming\BetaMessenger\chat-cache.bin", 16_384);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\GammaRenderer\shaders.pak", 32_768);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\Microsoft\Windows\keep.dat", 2048);

        UninstallLeftoverSnapshotTracker tracker = new(paths, snapPath, exclusions);

        // First scan saves baseline snapshot and reports HasPreviousSnapshot == false
        UninstallSnapshotDiffResult baseline = tracker.CompareAndUpdateSnapshot(
            ["Alpha Editor 2026", "Beta Messenger", "Gamma Renderer"]);
        Assert.False(baseline.HasPreviousSnapshot);
        Assert.Empty(baseline.NewlyUninstalledDisplayNames);
        Assert.Empty(baseline.NewlyUninstalledLeftovers);

        // Next scan: Beta Messenger and Gamma Renderer were uninstalled, leaving AppData folders behind!
        UninstallSnapshotDiffResult diff = tracker.CompareAndUpdateSnapshot(["Alpha Editor 2026"]);
        Assert.True(diff.HasPreviousSnapshot);
        Assert.Equal(["Beta Messenger", "Gamma Renderer"], diff.NewlyUninstalledDisplayNames);
        Assert.Equal(2, diff.NewlyUninstalledLeftovers.Count);

        Assert.Contains(diff.NewlyUninstalledLeftovers, f =>
            f.UninstalledDisplayName == "Beta Messenger" &&
            f.FolderName == "BetaMessenger" &&
            f.Scope == "Roaming" &&
            f.SizeBytes == 16_384);

        Assert.Contains(diff.NewlyUninstalledLeftovers, f =>
            f.UninstalledDisplayName == "Gamma Renderer" &&
            f.FolderName == "GammaRenderer" &&
            f.Scope == "Local" &&
            f.SizeBytes == 32_768);

        // Still-installed AlphaEditor and protected Microsoft folder must NEVER be flagged
        Assert.DoesNotContain(diff.NewlyUninstalledLeftovers, f => f.FolderName == "AlphaEditor");
        Assert.DoesNotContain(diff.NewlyUninstalledLeftovers, f => f.FolderName == "Microsoft");
    }

    [Fact]
    public void AppLocalizer_CoversAllSixLocalesCompletely_AutoDetectsCulture_PersistsOverride_AndFiresPropertyChanged()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        string locSettingsFile = Path.Combine(sandbox.RootPath, "localization.json");

        // 1. Culture auto-detection on first run
        Assert.Equal("es", AppLocalizer.ResolveSupportedLanguageCode(new CultureInfo("es-MX")));
        Assert.Equal("de", AppLocalizer.ResolveSupportedLanguageCode(new CultureInfo("de-DE")));
        Assert.Equal("fr", AppLocalizer.ResolveSupportedLanguageCode(new CultureInfo("fr-CA")));
        Assert.Equal("ja", AppLocalizer.ResolveSupportedLanguageCode(new CultureInfo("ja-JP")));
        Assert.Equal("zh-Hans", AppLocalizer.ResolveSupportedLanguageCode(new CultureInfo("zh-CN")));
        Assert.Equal("en", AppLocalizer.ResolveSupportedLanguageCode(new CultureInfo("it-IT")));

        AppLocalizer localizer = new(
            paths: paths,
            settingsFilePath: locSettingsFile,
            detectedCultureOverride: new CultureInfo("en-US"));

        Assert.Equal("en", localizer.CurrentLanguage);
        Assert.False(localizer.HasExplicitUserOverride);
        Assert.Equal("OFFLINE BY DEFAULT · OPT-IN NETWORK", localizer["Badge_OfflineOptIn"]);
        Assert.Equal("Opt-In App Updater (uses network via winget only when you click Check)", localizer["Updater_OptInSwitch"]);

        // 2. Completeness across all 6 required locales: en, es, de, fr, ja, zh-Hans
        string[] expectedLocales = ["en", "es", "de", "fr", "ja", "zh-Hans"];
        Assert.Equal(expectedLocales, AppLocalizer.SupportedLanguages.Select(l => l.Code).ToArray());
        Assert.NotEmpty(localizer.AllKeys);

        foreach (string locale in expectedLocales)
        {
            foreach (string key in localizer.AllKeys)
            {
                string translated = AppLocalizer.Translate(key, locale);
                Assert.False(string.IsNullOrWhiteSpace(translated), $"Missing translation for key '{key}' in locale '{locale}'.");
                Assert.NotEqual(key, translated);
            }
        }

        // Verify non-English locales actually return localized strings (not identical English copy)
        foreach (string nonEnLocale in expectedLocales.Where(c => c != "en"))
        {
            Assert.NotEqual(
                AppLocalizer.Translate("Btn_Clean", "en"),
                AppLocalizer.Translate("Btn_Clean", nonEnLocale));
            Assert.NotEqual(
                AppLocalizer.Translate("Scanning_Title", "en"),
                AppLocalizer.Translate("Scanning_Title", nonEnLocale));
        }

        // 3. Live switching fires INotifyPropertyChanged (CurrentLanguage + Item[] indexer) and persists override
        List<string?> raisedProps = [];
        localizer.PropertyChanged += (_, e) => raisedProps.Add(e.PropertyName);

        localizer.CurrentLanguage = "ja";
        Assert.Equal("ja", localizer.CurrentLanguage);
        Assert.True(localizer.HasExplicitUserOverride);
        Assert.Contains(nameof(AppLocalizer.CurrentLanguage), raisedProps);
        Assert.Contains("Item[]", raisedProps);
        Assert.Equal("クリーンアップ", localizer["Btn_Clean"]);

        // Reloading from disk preserves explicit user override even if OS culture is French
        AppLocalizer reloaded = new(
            paths: paths,
            settingsFilePath: locSettingsFile,
            detectedCultureOverride: new CultureInfo("fr-FR"));
        Assert.Equal("ja", reloaded.CurrentLanguage);
        Assert.True(reloaded.HasExplicitUserOverride);
    }

    [Fact]
    public void WholeAppLocalization_EnforcesSixLanguageKeyParity_ProseDifferentiation_DynamicCoreLocalization_AndXamlBindingAudit()
    {
        string[] locales = ["en", "es", "de", "fr", "ja", "zh-Hans"];
        HashSet<string> allowedSingleWordCognates = new(StringComparer.Ordinal)
        {
            "Badge_Demo",
            "Nav_Applications",
            "Nav_Exclusions"
        };

        Regex placeholderRegex = new(@"\{(\d+)(?:[^}]*)\}", RegexOptions.CultureInvariant);

        IReadOnlyCollection<string> enKeys = AppLocalizer.GetKeysForLocale("en");
        Assert.True(enKeys.Count >= 400, $"Expected >= 400 localized keys in catalog, found {enKeys.Count}.");

        // 1. Verify strict 100% key parity, non-empty values, format-placeholder parity, and prose differentiation
        foreach (string locale in locales)
        {
            IReadOnlyCollection<string> localeKeys = AppLocalizer.GetKeysForLocale(locale);
            Assert.Equal(enKeys.Count, localeKeys.Count);
            Assert.Empty(enKeys.Except(localeKeys, StringComparer.Ordinal));
            Assert.Empty(localeKeys.Except(enKeys, StringComparer.Ordinal));

            foreach (string key in enKeys)
            {
                Assert.True(
                    AppLocalizer.HasKeyInLocale(key, locale),
                    $"Locale '{locale}' is missing non-empty translation for key '{key}'.");

                string enVal = AppLocalizer.Translate(key, "en");
                string locVal = AppLocalizer.Translate(key, locale);
                Assert.False(string.IsNullOrWhiteSpace(locVal));

                HashSet<string> enPlaceholders = placeholderRegex.Matches(enVal).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
                HashSet<string> locPlaceholders = placeholderRegex.Matches(locVal).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
                Assert.True(
                    enPlaceholders.SetEquals(locPlaceholders),
                    $"Format placeholder mismatch for key '{key}' in locale '{locale}'.");

                if (locale != "en" && !allowedSingleWordCognates.Contains(key))
                {
                    Assert.False(
                        string.Equals(enVal, locVal, StringComparison.Ordinal),
                        $"Non-English locale '{locale}' must differ from English for prose key '{key}' ('{locVal}').");
                }
            }
        }

        // 2. Automated XAML audit: verify every Path=[KeyName] in every .xaml file exists in all 6 locales
        //    and zero hardcoded English UI attributes remain outside brand/shortcut literals
        string repoRoot = LocateRepositoryRoot();
        string appDir = Path.Combine(repoRoot, "src", "ClearMyWindows.App");
        string[] xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories);
        Assert.True(xamlFiles.Length >= 4, $"Expected at least 4 XAML files under '{appDir}'.");

        Regex xamlKeyBindingRegex = new(@"Path=\[([A-Za-z0-9_]+)\]", RegexOptions.CultureInvariant);
        HashSet<string> discoveredXamlKeys = new(StringComparer.Ordinal);
        HashSet<string> allowedLiteralValues = new(StringComparer.Ordinal)
        {
            "ClearMyWindows",
            "Ctrl+,"
        };
        string[] auditedAttributes = ["Text", "Content", "Header", "ToolTip"];

        foreach (string xamlFile in xamlFiles)
        {
            string rawXaml = File.ReadAllText(xamlFile);
            XDocument parsedXml = XDocument.Load(xamlFile);
            Assert.NotNull(parsedXml.Root);

            foreach (Match match in xamlKeyBindingRegex.Matches(rawXaml))
            {
                string keyName = match.Groups[1].Value;
                discoveredXamlKeys.Add(keyName);

                foreach (string locale in locales)
                {
                    Assert.True(
                        AppLocalizer.HasKeyInLocale(keyName, locale),
                        $"XAML file '{Path.GetFileName(xamlFile)}' references missing AppLocalizer key '[{keyName}]' for locale '{locale}'.");
                }
            }

            foreach (XElement element in parsedXml.Descendants())
            {
                foreach (string attrName in auditedAttributes)
                {
                    string? val = element.Attribute(attrName)?.Value;
                    if (string.IsNullOrWhiteSpace(val))
                    {
                        continue;
                    }

                    string trimmed = val.Trim();
                    if (trimmed.StartsWith('{') || allowedLiteralValues.Contains(trimmed))
                    {
                        continue;
                    }

                    bool hasAsciiLetters = trimmed.Any(ch => (ch is >= 'A' and <= 'Z') || (ch is >= 'a' and <= 'z'));
                    Assert.False(
                        hasAsciiLetters,
                        $"Hardcoded English UI string '{trimmed}' found in {Path.GetFileName(xamlFile)} (<{element.Name.LocalName} {attrName}=\"...\">).");
                }
            }
        }

        Assert.True(discoveredXamlKeys.Count >= 40, $"Expected >= 40 distinct localized XAML keys, found {discoveredXamlKeys.Count}.");

        // 3. Verify live dynamic re-localization of Debloat rules, SystemDataExplainer buckets/bugs, and ScanCategoryGroups
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        AppLocalizer sandboxLocalizer = new(
            paths: paths,
            settingsFilePath: Path.Combine(sandbox.RootPath, "loc-dynamic.json"),
            detectedCultureOverride: new CultureInfo("en-US"));

        IReadOnlyList<DebloatRuleStatus> enDebloat = DemoData.GetDebloatDemoStatuses()
            .Select(r => WindowsDebloatManager.LocalizeRuleStatus(r, sandboxLocalizer))
            .ToList();
        SystemDataExplanationReport enSys = SystemDataExplainer.LocalizeReport(
            DemoData.GetSystemExplanationDemoReport(),
            sandboxLocalizer);
        List<ScanCategoryGroup> allDemoGroups =
        [
            .. DemoData.GetSmartCareReport().Groups,
            .. DemoData.GetAIToolsReport().Groups,
            .. DemoData.GetMyClutterReport().Groups
        ];

        foreach (string nonEnLocale in locales.Where(l => l != "en"))
        {
            Assert.True(sandboxLocalizer.SetLanguage(nonEnLocale, persistOverride: false));

            foreach (DebloatRuleStatus rawRule in DemoData.GetDebloatDemoStatuses())
            {
                DebloatRuleStatus localizedRule = WindowsDebloatManager.LocalizeRuleStatus(rawRule, sandboxLocalizer);
                DebloatRuleStatus englishRule = enDebloat.First(r => r.Id == rawRule.Id);
                Assert.NotEqual(englishRule.Title, localizedRule.Title);
                Assert.NotEqual(englishRule.Description, localizedRule.Description);
                Assert.NotEqual(englishRule.SafetyReason, localizedRule.SafetyReason);
            }

            SystemDataExplanationReport localizedSys = SystemDataExplainer.LocalizeReport(
                DemoData.GetSystemExplanationDemoReport(),
                sandboxLocalizer);
            for (int i = 0; i < enSys.Parts.Count; i++)
            {
                Assert.NotEqual(enSys.Parts[i].Title, localizedSys.Parts[i].Title);
                Assert.NotEqual(enSys.Parts[i].PlainEnglishExplanation, localizedSys.Parts[i].PlainEnglishExplanation);
                Assert.NotEqual(enSys.Parts[i].RecommendedAction, localizedSys.Parts[i].RecommendedAction);
            }

            Assert.Contains("KB5095093", localizedSys.KnownBugs[0].SafeRemediationAdvice, StringComparison.OrdinalIgnoreCase);
            Assert.NotEqual(enSys.KnownBugs[0].SafeRemediationAdvice, localizedSys.KnownBugs[0].SafeRemediationAdvice);

            foreach (ScanCategoryGroup group in allDemoGroups)
            {
                Assert.NotEqual(group.Title, group.GetLocalizedTitle(sandboxLocalizer));
                Assert.NotEqual(group.Description, group.GetLocalizedDescription(sandboxLocalizer));
            }
        }
    }

    private static string LocateRepositoryRoot()
    {
        string[] startCandidates = [AppContext.BaseDirectory, Directory.GetCurrentDirectory()];
        foreach (string start in startCandidates)
        {
            DirectoryInfo? cur = new(start);
            while (cur is not null)
            {
                if (File.Exists(Path.Combine(cur.FullName, "ClearMyWindows.sln")))
                {
                    return cur.FullName;
                }
                cur = cur.Parent;
            }
        }

        throw new DirectoryNotFoundException("Could not locate ClearMyWindows.sln repository root.");
    }

    private static void WriteSyntheticRgbPng(
        string filePath,
        int width,
        int height,
        Func<int, int, int, int, (byte R, byte G, byte B)> pixelFn)
    {
        using MemoryStream rawScanlines = new();
        for (int y = 0; y < height; y++)
        {
            rawScanlines.WriteByte(0); // Filter 0 (None)
            for (int x = 0; x < width; x++)
            {
                (byte r, byte g, byte b) = pixelFn(x, y, width, height);
                rawScanlines.WriteByte(r);
                rawScanlines.WriteByte(g);
                rawScanlines.WriteByte(b);
            }
        }

        byte[] compressedIdat;
        using (MemoryStream compMs = new())
        {
            using (ZLibStream zlib = new(compMs, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(rawScanlines.ToArray());
            }
            compressedIdat = compMs.ToArray();
        }

        using FileStream fs = new(filePath, FileMode.Create, FileAccess.Write);
        fs.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8; // 8-bit
        ihdr[9] = 2; // RGB
        WriteChunk(fs, "IHDR", ihdr);
        WriteChunk(fs, "IDAT", compressedIdat);
        WriteChunk(fs, "IEND", []);
    }

    private static void WriteChunk(Stream output, string asciiType, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        output.Write(len);
        output.Write(Encoding.ASCII.GetBytes(asciiType));
        output.Write(data);
        output.Write([0, 0, 0, 0]);
    }
}
