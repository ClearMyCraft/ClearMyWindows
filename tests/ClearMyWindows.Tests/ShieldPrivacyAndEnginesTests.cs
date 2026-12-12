using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using ClearMyWindows.Core.Hygiene;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Privacy;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Utilities;
using ClearMyWindows.Core.VirtualDisks;

namespace ClearMyWindows.Tests;

public sealed class ShieldPrivacyAndEnginesTests
{
    [Fact]
    public void BrowserPushScanner_ParsesChromiumPreferences_ScoresScareware_BacksUp_AndBlocksSelected()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        string chromeDefaultPrefs = Path.Combine(
            paths.LocalAppData,
            "Google",
            "Chrome",
            "User Data",
            "Default",
            "Preferences");

        Directory.CreateDirectory(Path.GetDirectoryName(chromeDefaultPrefs)!);

        const string samplePreferencesJson = """
            {
              "browser": { "check_default_browser": false },
              "profile": {
                "name": "Person 1",
                "content_settings": {
                  "exceptions": {
                    "notifications": {
                      "https://virus-detected-security-warning.xyz:443,*": {
                        "last_modified": "13370000000000000",
                        "setting": 1
                      },
                      "https://verify-human-captcha-check.top:443,*": {
                        "setting": 1
                      },
                      "https://calendar.google.com:443,*": {
                        "setting": 1
                      },
                      "https://already-blocked.click:443,*": {
                        "setting": 2
                      }
                    }
                  }
                }
              }
            }
            """;
        File.WriteAllText(chromeDefaultPrefs, samplePreferencesJson);

        bool browserRunning = true;
        string backupDir = Path.Combine(sandbox.RootPath, "Backups", "Push");
        BrowserPushScanner scanner = new(
            paths,
            backupDirectory: backupDir,
            isProcessRunningOverride: _ => browserRunning);

        BrowserPushScanReport report = scanner.Scan();
        Assert.Equal(3, report.Grants.Count); // setting == 2 is excluded

        BrowserNotificationGrant scareware = Assert.Single(
            report.Grants,
            g => g.Origin.Contains("virus-detected-security-warning.xyz", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(BrowserPushRiskLevel.HighRiskScareware, scareware.RiskLevel);
        Assert.True(scareware.IsSelectedByDefault);
        Assert.True(scareware.RiskScore >= 80);

        BrowserNotificationGrant trusted = Assert.Single(
            report.Grants,
            g => g.Origin.Contains("calendar.google.com", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(BrowserPushRiskLevel.Trusted, trusted.RiskLevel);
        Assert.False(trusted.IsSelectedByDefault);

        // 1. Revocation while browser is running must safely refuse and report running browser
        BrowserPushRevokeResult blockedByRunning = scanner.RevokeGrants([scareware], allowWhileBrowserRunning: false);
        Assert.Equal(0, blockedByRunning.RevokedCount);
        Assert.Contains("Google Chrome", blockedByRunning.BlockedRunningBrowsers);

        // 2. When browser is closed, revocation creates a timestamped backup and sets setting = 2
        browserRunning = false;
        List<BrowserNotificationGrant> riskyToBlock = report.Grants.Where(g => g.IsSelectedByDefault).ToList();
        Assert.Equal(2, riskyToBlock.Count);

        BrowserPushRevokeResult revoked = scanner.RevokeGrants(riskyToBlock);
        Assert.Equal(2, revoked.RevokedCount);
        string backupFile = Assert.Single(revoked.BackupFilePaths);
        Assert.True(File.Exists(backupFile));

        // Verify JSON integrity: calendar.google.com remains 1, scareware flipped to 2, unrelated browser key preserved
        JsonNode? updatedRoot = JsonNode.Parse(File.ReadAllText(chromeDefaultPrefs));
        Assert.False(updatedRoot!["browser"]!["check_default_browser"]!.GetValue<bool>());
        JsonObject notifAfter = updatedRoot["profile"]!["content_settings"]!["exceptions"]!["notifications"]!.AsObject();
        Assert.Equal(2, notifAfter["https://virus-detected-security-warning.xyz:443,*"]!["setting"]!.GetValue<int>());
        Assert.Equal(2, notifAfter["https://verify-human-captcha-check.top:443,*"]!["setting"]!.GetValue<int>());
        Assert.Equal(1, notifAfter["https://calendar.google.com:443,*"]!["setting"]!.GetValue<int>());
    }

    [Fact]
    public void BrowserPushScanner_ParsesAndRevokesFirefoxPermissionsSqlite()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        string ffProfileDir = Path.Combine(paths.RoamingAppData, "Mozilla", "Firefox", "Profiles", "9a12b.default-release");
        Directory.CreateDirectory(ffProfileDir);
        string sqlitePath = Path.Combine(ffProfileDir, "permissions.sqlite");

        string connStr = new SqliteConnectionStringBuilder
        {
            DataSource = sqlitePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();

        using (SqliteConnection conn = new(connStr))
        {
            conn.Open();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE moz_perms (
                    id INTEGER PRIMARY KEY,
                    origin TEXT,
                    type TEXT,
                    permission INTEGER
                );
                INSERT INTO moz_perms (origin, type, permission) VALUES
                    ('https://system-infected-trojan-alert.buzz', 'desktop-notification', 1),
                    ('https://github.com', 'desktop-notification', 1),
                    ('https://example.com', 'geo', 1);
                """;
            cmd.ExecuteNonQuery();
        }

        BrowserPushScanner scanner = new(
            paths,
            backupDirectory: Path.Combine(sandbox.RootPath, "Backups", "FF"),
            isProcessRunningOverride: _ => false);

        BrowserPushScanReport report = scanner.Scan();
        Assert.Equal(2, report.Grants.Count);

        BrowserNotificationGrant scam = Assert.Single(
            report.Grants,
            g => g.Origin == "https://system-infected-trojan-alert.buzz");
        Assert.Equal(BrowserPushRiskLevel.HighRiskScareware, scam.RiskLevel);

        BrowserPushRevokeResult res = scanner.RevokeGrants([scam]);
        Assert.Equal(1, res.RevokedCount);
        Assert.Single(res.BackupFilePaths);

        // Re-scan: only github.com remains allowed (permission == 1)
        BrowserPushScanReport rescan = scanner.Scan();
        BrowserNotificationGrant remaining = Assert.Single(rescan.Grants);
        Assert.Equal("https://github.com", remaining.Origin);
    }

    [Fact]
    public void GamingJunkScanner_ParsesSteamVdfAndEpicJson_AndFindsCommonRedistAndCrashDumps()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        string primarySteam = Path.Combine(sandbox.RootPath, "SteamPrimary");
        string secondarySteamLib = Path.Combine(sandbox.RootPath, "DriveD_SteamLibrary");
        string epicGameDir = Path.Combine(sandbox.RootPath, "EpicGames", "CyberArena");

        string escapedSecondary = secondarySteamLib.Replace(@"\", @"\\");
        string vdfText = $$"""
            "libraryfolders"
            {
                "0"
                {
                    "path"      "{{primarySteam.Replace(@"\", @"\\")}}"
                    "label"     ""
                }
                "1"
                {
                    "path"      "{{escapedSecondary}}"
                    "label"     "NVMeGames"
                }
            }
            """;

        sandbox.CreateFile(
            Path.Combine("SteamPrimary", "steamapps", "libraryfolders.vdf"),
            Encoding.UTF8.GetBytes(vdfText));

        // Game redistributable installers on secondary Steam library
        sandbox.CreateSizedFile(
            Path.Combine("DriveD_SteamLibrary", "steamapps", "common", "GalaxyRacer", "_CommonRedist", "vcredist", "2022", "VC_redist.x64.exe"),
            4096);
        // Shared Steamworks folder must be skipped!
        sandbox.CreateSizedFile(
            Path.Combine("DriveD_SteamLibrary", "steamapps", "common", "Steamworks Shared", "_CommonRedist", "vcredist.exe"),
            4096);

        // Epic LauncherInstalled.dat + game Engine\Extras\Redist
        string epicManifestPath = Path.Combine(
            paths.ProgramData,
            "Epic",
            "UnrealEngineLauncher",
            "LauncherInstalled.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(epicManifestPath)!);
        string epicJson = $$"""
            {
              "InstallationList": [
                {
                  "InstallLocation": "{{epicGameDir.Replace(@"\", @"\\")}}",
                  "AppName": "CyberArena"
                }
              ]
            }
            """;
        File.WriteAllText(epicManifestPath, epicJson);
        sandbox.CreateSizedFile(
            Path.Combine("EpicGames", "CyberArena", "Engine", "Extras", "Redist", "en-us", "UEPrereqSetup_x64.exe"),
            6144);

        // Unreal Engine game crash dump under LocalAppData\<Game>\Saved\Crashes
        sandbox.CreateSizedFile(
            @"Users\TestUser\AppData\Local\GalaxyRacer\Saved\Crashes\UECC-Windows-001\CrashContext.runtime-xml",
            2048);

        GamingJunkScanner scanner = new(paths, extraSteamRoots: [primarySteam]);
        IReadOnlyList<ScanItem> items = scanner.ScanGamingJunk();

        Assert.Equal(3, items.Count);
        Assert.Equal(4096 + 6144 + 2048, items.Sum(i => i.SizeBytes));
        Assert.DoesNotContain(items, i => i.Path.Contains("Steamworks Shared", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DriverStoreScanner_ParsesPnpUtil_MeasuresSizes_AndLocksLatestAndMicrosoftPackages()
    {
        using TempTestSandbox sandbox = new();
        string repoRoot = Path.Combine(sandbox.RootPath, "FileRepository");

        DateTime oldDate = new(2026, 04, 10, 0, 0, 0, DateTimeKind.Utc);
        DateTime midDate = new(2026, 08, 15, 0, 0, 0, DateTimeKind.Utc);
        DateTime newDate = new(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc);

        sandbox.CreateSizedFile(@"FileRepository\nv_dispi.inf_amd64_1111\nvlddmkm.sys", 3000, timestampUtc: oldDate);
        sandbox.CreateSizedFile(@"FileRepository\nv_dispi.inf_amd64_2222\nvlddmkm.sys", 4000, timestampUtc: midDate);
        sandbox.CreateSizedFile(@"FileRepository\nv_dispi.inf_amd64_3333\nvlddmkm.sys", 5000, timestampUtc: newDate);
        sandbox.CreateSizedFile(@"FileRepository\ms_inbox.inf_amd64_9999\inbox.sys", 1000, timestampUtc: oldDate);

        const string samplePnpUtil = """
            Microsoft PnP Utility

            Published Name:     oem12.inf
            Original Name:      nv_dispi.inf
            Provider Name:      NVIDIA
            Class Name:         Display adapters
            Driver Version:     04/10/2026 32.0.15.5212

            Published Name:     oem29.inf
            Original Name:      nv_dispi.inf
            Provider Name:      NVIDIA
            Class Name:         Display adapters
            Driver Version:     08/15/2026 32.0.15.6081

            Published Name:     oem44.inf
            Original Name:      nv_dispi.inf
            Provider Name:      NVIDIA
            Class Name:         Display adapters
            Driver Version:     11/20/2026 32.0.15.6614

            Published Name:     oem5.inf
            Original Name:      ms_inbox.inf
            Provider Name:      Microsoft
            Class Name:         System devices
            Driver Version:     01/01/2025 10.0.26100.1
            """;

        IReadOnlyList<DriverPackageEntry> parsed = DriverStoreScanner.ParsePnpUtilOutput(samplePnpUtil, repoRoot);
        Assert.Equal(4, parsed.Count);

        DriverPackageEntry latestNvidia = Assert.Single(parsed, p => p.PublishedInfName == "oem44.inf");
        DriverPackageEntry msDriver = Assert.Single(parsed, p => p.PublishedInfName == "oem5.inf");
        DriverPackageEntry oldNvidia1 = Assert.Single(parsed, p => p.PublishedInfName == "oem12.inf");
        DriverPackageEntry oldNvidia2 = Assert.Single(parsed, p => p.PublishedInfName == "oem29.inf");

        // Latest NVIDIA & Microsoft packages MUST be hard-locked!
        Assert.True(latestNvidia.IsProtectedLatest);
        Assert.False(latestNvidia.IsSelectedByDefault);
        Assert.Equal(5000, latestNvidia.SizeBytes);

        Assert.True(msDriver.IsProtectedLatest);
        Assert.False(msDriver.IsSelectedByDefault);

        // Older superseded NVIDIA packages are selectable
        Assert.False(oldNvidia1.IsProtectedLatest);
        Assert.True(oldNvidia1.IsSelectedByDefault);
        Assert.Equal(3000, oldNvidia1.SizeBytes);

        Assert.False(oldNvidia2.IsProtectedLatest);
        Assert.True(oldNvidia2.IsSelectedByDefault);
        Assert.Equal(4000, oldNvidia2.SizeBytes);

        // Attempting to delete a protected latest driver must be refused immediately
        DriverStoreScanner scanner = new();
        (bool ok, _, string msg) = await scanner.DeleteSupersededDriverAsync(latestNvidia, isDemoMode: true);
        Assert.False(ok);
        Assert.Contains("Refused", msg);
    }

    [Fact]
    public async Task VhdxCompactor_DiscoversWslAndDockerVirtualDisks_AndRunsSafeDemoCompaction()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\Packages\Canonical.Ubuntu24.04\LocalState\ext4.vhdx", 8192);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\Docker\wsl\disk\docker_data.vhdx", 4096);

        VhdxCompactor compactor = new(paths);
        IReadOnlyList<VhdxDiskEntry> disks = compactor.DiscoverVirtualDisks();

        Assert.Equal(2, disks.Count);
        Assert.Contains(disks, d => d.SourceKind == "WSL2" && d.SizeOnDiskBytes == 8192);
        Assert.Contains(disks, d => d.SourceKind == "Docker" && d.SizeOnDiskBytes == 4096);

        VhdxCompactResult demoCompact = await compactor.CompactVirtualDiskAsync(disks[0].FilePath, isDemoMode: true);
        Assert.True(demoCompact.Succeeded);
        Assert.True(demoCompact.WasDemoNoOp);
        Assert.True(demoCompact.ReclaimedBytes > 0);
    }

    [Fact]
    public void WindowsHygieneManager_AppliesReversibleDeNagToggles_RestoresSnapshots_AndFindsContextMenuGhosts()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        InMemoryUserRegistryBackend reg = new();

        // Seed initial state: Start recommendations enabled (1), ShowSyncProviderNotifications unset
        reg.SetDword(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 1);

        // Seed one valid context-menu entry (binary exists) and one ghost entry (binary missing)
        string existingExe = sandbox.CreateSizedFile(@"Apps\ValidEditor\editor.exe", 512);
        string missingExe = Path.Combine(sandbox.RootPath, "Apps", "RemovedTool", "ghost64.exe");

        reg.SetString(@"Software\Classes\*\shell\ValidEditor", string.Empty, "Open with ValidEditor");
        reg.SetString(@"Software\Classes\*\shell\ValidEditor\command", string.Empty, $"\"{existingExe}\" \"%1\"");

        reg.SetString(@"Software\Classes\*\shell\RemovedTool", "MUIVerb", "Scan with RemovedTool");
        reg.SetString(@"Software\Classes\*\shell\RemovedTool\command", string.Empty, $"\"{missingExe}\" \"%1\"");

        string snapshotDir = Path.Combine(sandbox.RootPath, "HygieneSnapshots");
        WindowsHygieneManager manager = new(paths, reg, snapshotDir);

        // 1. Toggle De-Nag switch ON -> creates JSON backup snapshot and sets DWORD = 0
        Assert.True(manager.SetToggle("start-recommendations", enableQuietDeNag: true));
        Assert.Equal(0, reg.GetDword(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations"));

        // 2. Restore snapshot -> reverts DWORD back to original 1!
        (bool restored, _) = manager.RestoreLatestSnapshot();
        Assert.True(restored);
        Assert.Equal(1, reg.GetDword(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations"));

        // 3. Context-menu ghost detection finds ONLY the missing binary handler
        IReadOnlyList<ContextMenuGhostEntry> ghosts = manager.ScanContextMenuGhosts();
        ContextMenuGhostEntry ghost = Assert.Single(ghosts);
        Assert.Equal("Scan with RemovedTool", ghost.MenuLabel);
        Assert.Equal(missingExe, ghost.MissingBinaryPath);

        // 4. Removing ghost cleans the orphaned subkey while keeping ValidEditor intact
        int removed = manager.RemoveContextMenuGhosts([ghost]);
        Assert.Equal(1, removed);
        Assert.Empty(manager.ScanContextMenuGhosts());
        Assert.NotNull(reg.GetDefaultString(@"Software\Classes\*\shell\ValidEditor\command"));
    }

    [Fact]
    public void PrivacyScrubber_StripsJpegExifApp1AndComments_WhilePreservingIccAndPixelScanData()
    {
        using TempTestSandbox sandbox = new();

        // Construct a valid synthetic JPEG byte stream:
        // SOI (FF D8) + APP0 JFIF (FF E0) + APP1 EXIF/GPS (FF E1) + APP2 ICC (FF E2) + COM (FF FE) + DQT (FF DB) + SOS (FF DA) + scan data + EOI (FF D9)
        using MemoryStream ms = new();
        ms.Write([0xFF, 0xD8]); // SOI
        WriteJpegSegment(ms, 0xE0, Encoding.ASCII.GetBytes("JFIF\0\x01\x02")); // Keep APP0
        WriteJpegSegment(ms, 0xE1, Encoding.ASCII.GetBytes("Exif\0\0GPS-LAT-37.7749-LON-122.4194")); // Strip APP1
        WriteJpegSegment(ms, 0xE2, Encoding.ASCII.GetBytes("ICC_PROFILE\0sRGB")); // Keep APP2 ICC
        WriteJpegSegment(ms, 0xFE, Encoding.ASCII.GetBytes("Shot by Alex iPhone Serial 99812")); // Strip COM
        WriteJpegSegment(ms, 0xDB, [0x00, 0x10, 0x08, 0x08]); // Keep DQT

        // SOS header (length 8 -> 6 payload bytes) + compressed scan bytes + EOI
        byte[] sosHeaderPayload = [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00];
        WriteJpegSegment(ms, 0xDA, sosHeaderPayload);
        byte[] entropyPixelData = [0xA5, 0x5A, 0xFF, 0x00, 0x42, 0x99];
        ms.Write(entropyPixelData);
        ms.Write([0xFF, 0xD9]); // EOI

        string jpgPath = sandbox.CreateFile("photo.jpg", ms.ToArray());
        PrivacyScrubber scrubber = new();
        MetadataScrubFileResult res = scrubber.ScrubFile(jpgPath);

        Assert.True(res.Succeeded);
        Assert.Equal(2, res.StrippedFieldsCount); // APP1 + COM stripped
        Assert.True(File.Exists(res.OutputPath));

        string cleanAscii = Encoding.ASCII.GetString(File.ReadAllBytes(res.OutputPath));
        Assert.DoesNotContain("GPS-LAT", cleanAscii, StringComparison.Ordinal);
        Assert.DoesNotContain("Serial 99812", cleanAscii, StringComparison.Ordinal);
        Assert.Contains("JFIF", cleanAscii, StringComparison.Ordinal);
        Assert.Contains("ICC_PROFILE", cleanAscii, StringComparison.Ordinal);

        byte[] cleanBytes = File.ReadAllBytes(res.OutputPath);
        Assert.Equal(0xFF, cleanBytes[^2]);
        Assert.Equal(0xD9, cleanBytes[^1]);
    }

    [Fact]
    public void PrivacyScrubber_ScrubsDocxOpenXmlAuthorCompanyAndRevision_PreservingDocumentBody()
    {
        using TempTestSandbox sandbox = new();
        string docxPath = Path.Combine(sandbox.RootPath, "proposal.docx");

        using (FileStream fs = new(docxPath, FileMode.Create, FileAccess.ReadWrite))
        using (ZipArchive zip = new(fs, ZipArchiveMode.Create))
        {
            WriteZipText(zip, "word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:t>Hello Contract</w:t></w:p></w:body></w:document>");
            WriteZipText(zip, "docProps/core.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties"
                                   xmlns:dc="http://purl.org/dc/elements/1.1/">
                  <dc:title>Q4 Architecture</dc:title>
                  <dc:creator>Alex Confidential</dc:creator>
                  <cp:lastModifiedBy>Alex Home Laptop</cp:lastModifiedBy>
                  <cp:revision>47</cp:revision>
                </cp:coreProperties>
                """);
            WriteZipText(zip, "docProps/app.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties">
                  <Application>Microsoft Office Word</Application>
                  <Company>Stealth Venture Labs</Company>
                  <Manager>Jane Doe</Manager>
                </Properties>
                """);
        }

        PrivacyScrubber scrubber = new();
        MetadataScrubFileResult res = scrubber.ScrubFile(docxPath);

        Assert.True(res.Succeeded);
        Assert.Equal(5, res.StrippedFieldsCount); // creator, lastModifiedBy, revision, Company, Manager

        using ZipArchive cleanZip = ZipFile.OpenRead(res.OutputPath);
        string bodyXml = ReadZipText(cleanZip, "word/document.xml");
        Assert.Contains("Hello Contract", bodyXml, StringComparison.Ordinal);

        XDocument coreDoc = XDocument.Parse(ReadZipText(cleanZip, "docProps/core.xml"));
        Assert.DoesNotContain("Alex Confidential", coreDoc.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Alex Home Laptop", coreDoc.ToString(), StringComparison.Ordinal);
        Assert.Contains(">1<", coreDoc.ToString(), StringComparison.Ordinal);

        XDocument appDoc = XDocument.Parse(ReadZipText(cleanZip, "docProps/app.xml"));
        Assert.DoesNotContain("Stealth Venture Labs", appDoc.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Jane Doe", appDoc.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ClipboardSanitizer_StripsTrackingParameters_WhilePreservingFunctionalParamsAndAnchors()
    {
        const string messyText =
            "Check this video https://www.youtube.com/watch?v=dQw4w9WgXcQ&si=9xK2L1pQ&utm_source=newsletter&t=42s#comments " +
            "and article https://example.org/blog/post?id=77&fbclid=IwAR12345&gclid=Cj0KCQ&_hsenc=p2ANqtz&mkt_tok=eyJpIjoi.";

        ClipboardSanitizeResult result = ClipboardSanitizer.SanitizeText(messyText);

        Assert.True(result.WasModified);
        Assert.Equal(2, result.UrlsCleanedCount);
        Assert.Equal(6, result.ParametersStrippedCount);
        Assert.Contains(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=42s#comments",
            result.SanitizedText,
            StringComparison.Ordinal);
        Assert.Contains(
            "https://example.org/blog/post?id=77.",
            result.SanitizedText,
            StringComparison.Ordinal);
        Assert.DoesNotContain("fbclid", result.SanitizedText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("utm_source", result.SanitizedText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("gclid", result.SanitizedText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PrivacyScrubber_StripsPngExifTextChunks_AndWebpExifRiffChunk()
    {
        // 1. PNG: Signature + IHDR + eXIf + tEXt + IDAT + IEND
        using MemoryStream pngMs = new();
        pngMs.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WritePngChunk(pngMs, "IHDR", new byte[13]);
        WritePngChunk(pngMs, "eXIf", Encoding.ASCII.GetBytes("MM\0*CameraSerial"));
        WritePngChunk(pngMs, "tEXt", Encoding.ASCII.GetBytes("Author\0SecretName"));
        WritePngChunk(pngMs, "IDAT", [0x78, 0x9C, 0x01, 0x02]);
        WritePngChunk(pngMs, "IEND", []);

        (byte[] cleanPng, int strippedPng) = PrivacyScrubber.ScrubPngBytes(pngMs.ToArray());
        Assert.Equal(2, strippedPng);
        string pngText = Encoding.ASCII.GetString(cleanPng);
        Assert.DoesNotContain("CameraSerial", pngText, StringComparison.Ordinal);
        Assert.DoesNotContain("SecretName", pngText, StringComparison.Ordinal);
        Assert.Contains("IDAT", pngText, StringComparison.Ordinal);

        // 2. WebP: RIFF + size + WEBP + VP8X (with EXIF 0x08 & XMP 0x04 flags set) + VP8  + EXIF
        using MemoryStream webpBody = new();
        byte[] vp8xPayload = new byte[10];
        vp8xPayload[0] = 0x08 | 0x04; // EXIF + XMP flags set
        WriteRiffChunk(webpBody, "VP8X", vp8xPayload);
        WriteRiffChunk(webpBody, "VP8 ", [0x11, 0x22, 0x33, 0x44]);
        WriteRiffChunk(webpBody, "EXIF", Encoding.ASCII.GetBytes("Exif\0\0GPSCoords"));

        using MemoryStream webpFull = new();
        webpFull.Write(Encoding.ASCII.GetBytes("RIFF"));
        Span<byte> riffLen = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(riffLen, (uint)(4 + webpBody.Length));
        webpFull.Write(riffLen);
        webpFull.Write(Encoding.ASCII.GetBytes("WEBP"));
        webpFull.Write(webpBody.ToArray());

        (byte[] cleanWebp, int strippedWebp) = PrivacyScrubber.ScrubWebpBytes(webpFull.ToArray());
        Assert.Equal(1, strippedWebp);
        Assert.DoesNotContain("GPSCoords", Encoding.ASCII.GetString(cleanWebp), StringComparison.Ordinal);
        // VP8X flags byte at offset 20 (12 RIFF header + 8 VP8X chunk header) must have EXIF & XMP flags cleared
        Assert.Equal(0, cleanWebp[20] & (0x08 | 0x04));
    }

    private static void WritePngChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        stream.Write(len);
        stream.Write(Encoding.ASCII.GetBytes(type));
        stream.Write(data);
        stream.Write([0x00, 0x00, 0x00, 0x00]); // Dummy CRC
    }

    private static void WriteRiffChunk(Stream stream, string fourCc, ReadOnlySpan<byte> data)
    {
        stream.Write(Encoding.ASCII.GetBytes(fourCc));
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(len, (uint)data.Length);
        stream.Write(len);
        stream.Write(data);
        if ((data.Length & 1) == 1)
        {
            stream.WriteByte(0);
        }
    }

    private static void WriteJpegSegment(Stream stream, byte marker, ReadOnlySpan<byte> payload)
    {
        stream.WriteByte(0xFF);
        stream.WriteByte(marker);
        Span<byte> lenBuf = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(lenBuf, checked((ushort)(payload.Length + 2)));
        stream.Write(lenBuf);
        stream.Write(payload);
    }

    private static void WriteZipText(ZipArchive archive, string entryName, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(entryName);
        using StreamWriter writer = new(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string ReadZipText(ZipArchive archive, string entryName)
    {
        using StreamReader reader = new(archive.GetEntry(entryName)!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
