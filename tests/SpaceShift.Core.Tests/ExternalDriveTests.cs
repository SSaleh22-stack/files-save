using System.Buffers.Binary;
using System.Text;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using SpaceShift.Core.UserFolders;

namespace SpaceShift.Core.Tests;

/// <summary>No test here formats anything: the formatter is always a fake.</summary>
public class ExternalDriveTests : IDisposable
{
    private readonly EngineFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static ExternalDrive Drive(string identity = "stick-1", bool writeProtected = false, long total = 64L << 30, string? format = "FAT32") => new()
    {
        Root = @"Q:\", VolumeGuid = @"\\?\Volume{11111111-2222-3333-4444-555555555555}\", Connection = DriveConnection.Usb, IsReadable = true,
        Format = format, TotalBytes = total, DeviceBytes = total, FreeBytes = total / 2, IsWriteProtected = writeProtected, Identity = identity,
    };

    // ---- which drives count as external

    [Theory]
    [InlineData(7, true, DriveConnection.Usb)]
    [InlineData(7, false, DriveConnection.Usb)] // A USB hard disk says it isn't removable.
    [InlineData(4, false, DriveConnection.FireWire)]
    [InlineData(12, true, DriveConnection.MemoryCard)]
    [InlineData(13, true, DriveConnection.MemoryCard)]
    [InlineData(13, false, null)] // Built-in eMMC storage.
    [InlineData(11, false, null)] // SATA.
    [InlineData(11, true, null)]
    [InlineData(17, false, null)] // NVMe.
    [InlineData(15, false, null)] // Virtual disk.
    [InlineData(0, true, null)]
    public void Only_connections_outside_the_pc_count(int bus, bool removable, DriveConnection? expected) =>
        Assert.Equal(expected, ExternalDriveFinder.ConnectionOf(bus, removable));

    [Fact]
    public void The_windows_drive_is_never_external()
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory)!;
        Assert.Null(ExternalDriveFinder.Get(system));
        Assert.DoesNotContain(ExternalDriveFinder.List(), d => d.Root == system);
        Assert.Null(ExternalDriveFinder.Get(""));
        Assert.Null(ExternalDriveFinder.Get(@"\\server\share"));
    }

    [Fact]
    public void A_device_descriptor_is_read_and_a_damaged_one_does_no_harm()
    {
        var data = new byte[80];
        data[10] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(12), 36);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), 44);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(24), 60);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(28), 7);
        Encoding.ASCII.GetBytes("SanDisk ").CopyTo(data, 36);
        data[43] = 0;
        Encoding.ASCII.GetBytes("Ultra ").CopyTo(data, 44);
        Encoding.ASCII.GetBytes("ABC123").CopyTo(data, 60);
        Assert.Equal(new ExternalDriveFinder.Device(7, true, "SanDisk Ultra", "ABC123"), ExternalDriveFinder.ParseDescriptor(data));

        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16), 0xFFFFFFFF);
        Assert.Equal("SanDisk", ExternalDriveFinder.ParseDescriptor(data)!.Product);
        Assert.Null(ExternalDriveFinder.ParseDescriptor(new byte[10]));
    }

    // ---- reset

    private static async Task<(DriveResetResult Result, int Formats)> Reset(DriveResetOptions options, Func<int, ExternalDrive?> find,
        int exit = 0, string output = "", CancellationToken ct = default)
    {
        int formats = 0, looks = 0;
        var result = await DriveReset.RunAsync(@"Q:\", "stick-1", options, _ => find(looks++), (_, _, _, _) =>
        {
            formats++;
            return Task.FromResult((exit, output));
        }, (_, _) => true, null, ct);
        return (result, formats);
    }

    [Fact]
    public async Task The_drive_the_person_confirmed_is_formatted()
    {
        var (result, formats) = await Reset(new DriveResetOptions { Label = "My USB" }, look => look == 0 ? Drive() : Drive("new", format: "exFAT"));
        Assert.True(result.Succeeded);
        Assert.Equal(1, formats);
    }

    [Theory]
    [InlineData("نسخ احتياطي", true)]
    [InlineData("My USB", false)]
    public async Task The_name_is_set_after_formatting_and_a_missing_name_is_reported(string label, bool works)
    {
        var steps = new List<string>();
        var result = await DriveReset.RunAsync(@"Q:\", "stick-1", new DriveResetOptions { Label = label }, _ => Drive(format: "exFAT"),
            (_, _, _, _) => { steps.Add("format"); return Task.FromResult((0, "")); },
            (_, name) => { steps.Add(name); return works; }, null, CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Equal(!works, result.NameNotSet);
        Assert.Equal(["format", label], steps);
    }

    [Fact]
    public async Task A_different_unplugged_or_protected_drive_is_never_formatted()
    {
        foreach (var drive in new[] { null, Drive("another-stick"), Drive(writeProtected: true) })
        {
            var (result, formats) = await Reset(new DriveResetOptions(), _ => drive);
            Assert.Equal(DriveResetOutcome.Refused, result.Outcome);
            Assert.Equal(0, formats);
        }
    }

    [Theory]
    [InlineData("a/b", DriveFormat.ExFat)]
    [InlineData("twelve chars", DriveFormat.ExFat)]
    [InlineData("x\" /FS:NTFS", DriveFormat.Ntfs)]
    [InlineData("", DriveFormat.Fat32)] // 64 GB is too big for FAT32.
    [InlineData("", (DriveFormat)99)]
    public async Task Wrong_options_are_refused_before_anything_is_erased(string label, DriveFormat format)
    {
        var (result, formats) = await Reset(new DriveResetOptions { Label = label, Format = format }, _ => Drive());
        Assert.Equal(DriveResetOutcome.Refused, result.Outcome);
        Assert.Equal(0, formats);
    }

    [Fact]
    public async Task A_failed_format_is_never_reported_as_done()
    {
        var (failed, _) = await Reset(new DriveResetOptions(), _ => Drive(format: "exFAT"), exit: 4, output: "Working\r\nAccess is denied.\r\n");
        Assert.Equal(new DriveResetResult(DriveResetOutcome.Failed, "Access is denied."), failed);

        // The tool says it worked, but the drive still has the old format.
        var (unchanged, _) = await Reset(new DriveResetOptions(), _ => Drive(format: "FAT32"));
        Assert.Equal(DriveResetOutcome.Failed, unchanged.Outcome);
    }

    [Fact]
    public void Format_gets_the_volume_id_not_a_drive_letter()
    {
        const string volume = @"\\?\Volume{11111111-2222-3333-4444-555555555555}\";
        Assert.Equal([@"\\?\Volume{11111111-2222-3333-4444-555555555555}", "/FS:exFAT", "/Q", "/X", "/Y"],
            DriveReset.FormatArguments(volume, new DriveResetOptions { Label = "My USB" }));
        Assert.Equal([@"\\?\Volume{11111111-2222-3333-4444-555555555555}", "/FS:NTFS", "/P:0", "/X", "/Y"],
            DriveReset.FormatArguments(volume, new DriveResetOptions { Format = DriveFormat.Ntfs, EraseEverything = true }));
    }

    [Theory]
    [InlineData("\r12 percent completed.  \r13 percent completed.  ", 13)]
    [InlineData("  117.2 GB total disk space.\r\n", null)]
    [InlineData("Formatting 114.6 GB\r\n", null)]
    public void Progress_is_read_from_formats_output(string text, int? expected) => Assert.Equal(expected, DriveReset.ReadPercent(text));

    private sealed class FakeFolders(string path) : IKnownFolderApi
    {
        public string? GetPath(UserFolder folder) => path;
        public void SetPath(UserFolder folder, string p) => throw new NotSupportedException();
        public string DefaultPath(UserFolder folder) => path;
    }

    [Fact]
    public void A_drive_the_pc_depends_on_is_blocked()
    {
        var drive = Drive();
        ResetBlock Block(ExternalDrive d, string app = @"C:\App", string folders = @"C:\Users\me") =>
            DriveReset.FindBlock(d, _fx.Journal, app, new FakeFolders(folders));

        Assert.Equal(ResetBlock.None, Block(drive));
        Assert.Equal(ResetBlock.WriteProtected, Block(Drive(writeProtected: true)));
        Assert.Equal(ResetBlock.HoldsThisApp, Block(drive, app: @"Q:\SpaceShift"));
        Assert.Equal(ResetBlock.HoldsUserFolders, Block(drive, folders: @"q:\Documents"));

        // Moved there when the drive had another letter.
        var move = _fx.Journal.Create(OperationKind.Move, @"C:\Games\X", @"R:\Apps\X", new MoveOptions());
        _fx.Journal.SetDetails(move.Id, targetVolume: drive.VolumeGuid);
        _fx.Journal.Advance(move.Id, OperationState.Completed);
        Assert.Equal(ResetBlock.HoldsMovedFolders, Block(drive));
        _fx.Journal.Advance(move.Id, OperationState.BroughtBack);
        Assert.Equal(ResetBlock.None, Block(drive));
    }

    [Fact]
    public void An_interrupted_reset_is_closed_at_the_next_start()
    {
        var op = _fx.Journal.Create(OperationKind.ResetDrive, @"Q:\", "ExFat", new MoveOptions());
        Assert.Single(DriveReset.Recover(_fx.Journal));
        Assert.Equal(OperationState.NeedsAttention, _fx.Journal.Get(op.Id)!.State);
        Assert.Empty(_fx.Journal.Unfinished());
    }

    [Fact]
    public async Task The_helper_passes_on_the_confirmed_drive_and_records_the_reset()
    {
        (string Root, string Identity, DriveResetOptions Options)? asked = null;
        var policy = new HelperPolicy
        {
            ResetDrive = (root, identity, options, percent, _) =>
            {
                asked = (root, identity, options);
                percent.Report(40);
                return Task.FromResult(new DriveResetResult(DriveResetOutcome.Done, "ok"));
            },
        };
        await using var pair = await HelperPair.StartAsync(_fx.Area.P("helper", "journal.db"), policy);
        var seen = new List<int>();
        var options = new DriveResetOptions { Format = DriveFormat.Ntfs, Label = "نسخ", EraseEverything = true };

        var result = await pair.Connection.ResetDriveAsync(Drive(), options, new InlineProgress<int>(seen.Add), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal((@"Q:\", "stick-1", options), asked);
        Assert.Equal([40], seen);
        var record = Assert.Single(pair.HelperJournal.List());
        Assert.Equal((OperationKind.ResetDrive, OperationState.Completed), (record.Kind, record.State));
    }

    // ---- safety

    [Fact]
    public void Defender_output_is_read_and_doubt_is_never_clean()
    {
        const string found = """
            Scan starting...
            Scan finished.
            Scanning Q:\ found 1 threats.

            <===========================LIST OF DETECTED THREATS==========================>
            ----------------------------- Threat information ------------------------------
            Threat                  : Virus:DOS/EICAR_Test_File
            Resources               : 2 total
                file                : Q:\eicar.com
                containerfile       : Q:\a.zip
            -------------------------------------------------------------------------------
            """;
        var threats = DriveSafetyScanner.ReadDefender(2, found);
        Assert.Equal(VirusScanStatus.ThreatsFound, threats.Status);
        var threat = Assert.Single(threats.Threats);
        Assert.Equal("Virus:DOS/EICAR_Test_File", threat.Name);
        Assert.Equal([@"Q:\eicar.com", @"Q:\a.zip"], threat.Files);
        Assert.Equal(VirusScanStatus.ThreatsFound, DriveSafetyScanner.ReadDefender(0, found).Status);

        Assert.Equal(VirusScanStatus.Clean, DriveSafetyScanner.ReadDefender(0, "Scan starting...\r\nScan finished.\r\nScanning Q:\\ found no threats.\r\n").Status);
        Assert.Equal(VirusScanStatus.Failed, DriveSafetyScanner.ReadDefender(2, "Scan starting...\r\nCmdTool: Failed with hr = 0x80508023.\r\n").Status);
        Assert.Equal(VirusScanStatus.Unavailable, DriveSafetyScanner.ReadDefender(2, "CmdTool: Failed with hr = 0x800106ba.\r\n").Status);
        Assert.Equal(VirusScanStatus.Failed, DriveSafetyScanner.ReadDefender(-1, "").Status);
    }

    [Fact]
    public void Usb_tricks_are_found_and_ordinary_files_are_not()
    {
        var root = _fx.Area.P("stick");
        Directory.CreateDirectory(root);
        void Write(string path, string text, Encoding? encoding = null)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text, encoding ?? new UTF8Encoding(false));
        }
        // Ordinary.
        Write("setup.exe", "x");
        Directory.CreateDirectory(Path.Combine(root, "setup")); // Next to a visible folder of the same name: normal.
        Write(@"docs\report.v2.pdf", "x");
        Write(@"tools\app-1.2.exe", "x");
        Write("Readme.lnk", "C:\\Docs\\readme.txt", Encoding.Unicode);
        // Tricks.
        Write("autorun.inf", "[autorun]\r\nicon=a.ico\r\nopen = virus.exe\r\n", Encoding.Unicode);
        Write(@"docs\holiday.jpg.exe", "x");
        Write(@"docs\invoice.pdf          .scr", "x");
        Write("Open me.lnk", "x" + "C:\\Windows\\System32\\cmd.exe /c start", Encoding.Unicode);
        Write("Photos.lnk", "x");
        Directory.CreateDirectory(Path.Combine(root, "Photos")).Attributes |= FileAttributes.Hidden;
        Write("svc.vbs", "x");
        File.SetAttributes(Path.Combine(root, "svc.vbs"), FileAttributes.Hidden);

        var found = DriveSafetyScanner.FindSuspicions(root, out int unreadable).ToDictionary(s => Path.GetFileName(s.Path), s => s.Kind);

        Assert.Equal(0, unreadable);
        Assert.Equal(new Dictionary<string, SuspicionKind>
        {
            ["autorun.inf"] = SuspicionKind.AutoRun,
            ["holiday.jpg.exe"] = SuspicionKind.DisguisedProgram,
            ["invoice.pdf          .scr"] = SuspicionKind.DisguisedProgram,
            ["Open me.lnk"] = SuspicionKind.CommandShortcut,
            ["Photos.lnk"] = SuspicionKind.FolderImpostor,
            ["svc.vbs"] = SuspicionKind.HiddenProgram,
        }.OrderBy(p => p.Key), found.OrderBy(p => p.Key));
    }

    [Fact]
    public void An_autorun_file_that_only_sets_an_icon_is_fine()
    {
        var root = _fx.Area.P("stick");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "autorun.inf"), "[autorun]\r\nicon  = autorun.ico\r\nlabel = Ubuntu\r\n", Encoding.Unicode);
        Assert.Empty(DriveSafetyScanner.FindSuspicions(root, out _));
    }

    // ---- usage

    [Fact]
    public void Contents_are_grouped_and_links_are_not_followed()
    {
        var root = _fx.Area.P("stick");
        Directory.CreateDirectory(Path.Combine(root, "Trip", "Day 1"));
        File.WriteAllBytes(Path.Combine(root, "Trip", "Day 1", "a.JPG"), new byte[3000]);
        File.WriteAllBytes(Path.Combine(root, "Trip", "notes.txt"), new byte[200]);
        File.WriteAllBytes(Path.Combine(root, "setup.exe"), new byte[1000]);
        File.WriteAllBytes(Path.Combine(root, "unknown"), new byte[50]);
        var outside = _fx.Area.P("outside");
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "big.bin"), new byte[9000]);
        FileSystem.Junction.Create(Path.Combine(root, "link"), outside);

        var report = DriveContents.Measure(root);

        FileSystem.Junction.Delete(Path.Combine(root, "link"));
        Assert.Equal((4, 4250), (report.Files, report.Bytes));
        Assert.Equal(3000, report.ByGroup[FileGroup.Media]);
        Assert.Equal(200, report.ByGroup[FileGroup.Documents]);
        Assert.Equal(1000, report.ByGroup[FileGroup.Programs]);
        Assert.Equal(50, report.ByGroup[FileGroup.Other]);
        Assert.Equal(["Trip", "setup.exe", "unknown"], report.Items.Select(i => Path.GetFileName(i.Path)));
        Assert.Throws<DirectoryNotFoundException>(() => DriveContents.Measure(_fx.Area.P("unplugged")));
    }
}
