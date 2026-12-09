using System.Text.Json;
using G3MLib.DataFile;
using G3MLib.DataFile.Models;
using G3MLib.Modding.Internal;

namespace G3MToolCLI.Commands;

/// <summary>
/// Prints what <c>info</c> shows for a data file, a cached snapshot, a patch or an xdelta file.
/// This file is shared by the CLI and the GUI project (linked), so the window shows the same text as the command.
/// </summary>
internal static class InfoPrinter
{
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        WriteIndented = true
    };

    // Label in the text table, key in the resource counts.
    private static readonly (string Label, string Key)[] s_resourceRows =
    [
        ("Sprites", "Sprites"), ("Sounds", "Sounds"), ("Code", "Code"), ("GameObjects", "GameObjects"), ("Rooms", "Rooms"),
        ("Backgrounds", "Backgrounds"), ("Fonts", "Fonts"), ("Scripts", "Scripts"), ("Shaders", "Shaders"), ("Paths", "Paths"),
        ("Timelines", "Timelines"), ("Extensions", "Extensions"), ("Variables", "Variables"), ("Functions", "Functions"),
        ("Strings", "Strings"), ("AudioGroups", "AudioGroups"), ("EmbTextures", "EmbeddedTextures"), ("TexPageItems", "TexturePageItems"),
        ("TexGroupInfo", "TextureGroupInfo"), ("Tilesets", "Tilesets")
    ];

    public static void PrintDataFile(string path, GameMakerData data, bool verbose, bool jsonOutput, TextWriter output)
    {
        var generalInfo = data.GeneralInfo;
        var counts = CountResources(data);
        var size = new FileInfo(path).Length;
        var game = generalInfo?.DisplayName?.Content ?? "Unknown";
        var version = GeneralInfoUtil.GetVersionDisplay(generalInfo);
        if (jsonOutput)
        {
            output.WriteLine(JsonSerializer.Serialize(new
            {
                File = Path.GetFileName(path),
                Size = size,
                Game = game,
                BytecodeVersion = generalInfo?.BytecodeVersion ?? 0,
                Version = version,
                GeneralInfo = GeneralInfoUtil.ExtractGeneralInfo(data),
                Resources = counts
            }, s_jsonOptions));
            return;
        }
        PrintHeader(output, Path.GetFileName(path), size, game, generalInfo?.BytecodeVersion ?? 0, version);
        PrintResourceTable(output, key => counts[key]);
        if (generalInfo != null)
        {
            output.WriteLine();
            PrintGeneralInfo(output, generalInfo, verbose);
        }
        if (verbose)
        {
            InfoResourceListing.Print(data, output);
            return;
        }
        PrintVariablesByInstanceType(output, data);
        PrintFunctionRange(output, data);
        PrintCodeEntryCounts(output, data);
        PrintAudioGroups(output, data);
        PrintExtensions(output, data);
        PrintRoomOrder(output, generalInfo);
    }

    public static void PrintSnapshot(G3MDataInfoSnapshot info, bool jsonOutput, TextWriter output)
    {
        if (jsonOutput)
        {
            output.WriteLine(JsonSerializer.Serialize(info, s_jsonOptions));
            return;
        }
        PrintHeader(output, info.File, info.Size, info.Game, info.BytecodeVersion, info.Version);
        PrintResourceTable(output, info.ResourceCounts.GetValueOrDefault);
        PrintGeneralInfoSnapshot(output, info.GeneralInfo);
        PrintSnapshotLists(output, info);
    }

    public static void PrintPatch(string path, G3MPatchManifest manifest, bool verbose, bool jsonOutput, TextWriter output)
    {
        if (jsonOutput)
        {
            output.WriteLine(JsonSerializer.Serialize(manifest, s_jsonOptions));
            return;
        }
        output.WriteLine("G3M Patch: " + Path.GetFileName(path));
        output.WriteLine("Created: " + manifest.CreatedAt);
        output.WriteLine("Tool: " + manifest.Tool?.Name + " v" + manifest.Tool?.Version);
        output.WriteLine();
        output.WriteLine("Original:");
        output.WriteLine("  File: " + manifest.Original?.Filename);
        output.WriteLine($"  Size: {manifest.Original?.Size:N0} bytes");
        output.WriteLine("  GMS: " + manifest.Original?.GmsVersion);
        output.WriteLine();
        output.WriteLine("Statistics:");
        output.WriteLine($"  Changed: {manifest.Statistics?.TotalChanged ?? 0}");
        output.WriteLine($"  New: {manifest.Statistics?.TotalNew ?? 0}");
        output.WriteLine($"  Deleted: {manifest.Statistics?.TotalDeleted ?? 0}");
        if (verbose && manifest.Resources != null)
        {
            PrintResourcesByType(output, manifest.Resources);
        }
    }

    // An xdelta file holds byte changes for one exact file and no resource list, so its size is all there is to show.
    public static void PrintXDelta(string path, bool jsonOutput, TextWriter output)
    {
        var size = new FileInfo(path).Length;
        if (jsonOutput)
        {
            output.WriteLine(JsonSerializer.Serialize(new { File = Path.GetFileName(path), Size = size, Format = "xdelta" }, s_jsonOptions));
            return;
        }
        output.WriteLine("XDelta Patch: " + Path.GetFileName(path));
        output.WriteLine($"Size: {size:N0} bytes");
        output.WriteLine("An XDelta patch stores byte changes for one exact original file and lists no resources.");
        output.WriteLine("Apply it to that original to inspect the patched data file.");
    }

    private static void PrintResourcesByType(TextWriter output, Dictionary<string, ResourceTypeChanges> resources)
    {
        output.WriteLine();
        output.WriteLine("Resources by type:");
        foreach (var (type, changes) in resources)
        {
            var changed = changes.Changed?.Count ?? 0;
            var newRes = changes.New?.Count ?? 0;
            var deleted = changes.Deleted?.Count ?? 0;
            if (changed + newRes + deleted > 0)
            {
                output.WriteLine($"  {type}: {changed} changed, {newRes} new, {deleted} deleted");
            }
        }
    }

    private static Dictionary<string, int> CountResources(GameMakerData data) => new()
    {
        ["Sprites"] = data.Sprites?.Count ?? 0,
        ["Sounds"] = data.Sounds?.Count ?? 0,
        ["Code"] = data.Code?.Count ?? 0,
        ["GameObjects"] = data.GameObjects?.Count ?? 0,
        ["Rooms"] = data.Rooms?.Count ?? 0,
        ["Backgrounds"] = data.Backgrounds?.Count ?? 0,
        ["Fonts"] = data.Fonts?.Count ?? 0,
        ["Scripts"] = data.Scripts?.Count ?? 0,
        ["Shaders"] = data.Shaders?.Count ?? 0,
        ["Paths"] = data.Paths?.Count ?? 0,
        ["Timelines"] = data.Timelines?.Count ?? 0,
        ["Extensions"] = data.Extensions?.Count ?? 0,
        ["Variables"] = data.Variables?.Count ?? 0,
        ["Functions"] = data.Functions?.Count ?? 0,
        ["Strings"] = data.Strings?.Count ?? 0,
        ["AudioGroups"] = data.AudioGroups?.Count ?? 0,
        ["EmbeddedTextures"] = data.EmbeddedTextures?.Count ?? 0,
        ["TexturePageItems"] = data.TexturePageItems?.Count ?? 0,
        ["TextureGroupInfo"] = data.TextureGroupInfo?.Count ?? 0,
        ["Tilesets"] = data.Backgrounds?.Count ?? 0
    };

    private static void PrintHeader(TextWriter output, string file, long size, string game, int bytecodeVersion, string? version)
    {
        output.WriteLine("Data File: " + file);
        output.WriteLine($"Size: {size:N0} bytes");
        output.WriteLine("Game: " + game);
        output.WriteLine($"Bytecode: {bytecodeVersion}");
        output.WriteLine("Version: " + version);
        output.WriteLine();
        output.WriteLine("Resources:");
    }

    private static void PrintResourceTable(TextWriter output, Func<string, int> count)
    {
        foreach (var (label, key) in s_resourceRows)
        {
            output.WriteLine($"  {label + ":",-14}{count(key),6}");
        }
    }

    private static void PrintGeneralInfo(TextWriter output, GameMakerGeneralInfo gi, bool showBranchSource)
    {
        output.WriteLine();
        output.WriteLine("General Info (detailed):");
        output.WriteLine("  Display Name: " + (gi.DisplayName?.Content ?? "N/A"));
        output.WriteLine("  Internal Name: " + (gi.Name?.Content ?? "N/A"));
        output.WriteLine("  File Name: " + (gi.FileName?.Content ?? "N/A"));
        output.WriteLine("  Config: " + (gi.Config?.Content ?? "N/A"));
        output.WriteLine($"  Game ID: {gi.GameID}");
        output.WriteLine($"  DirectPlay GUID: {gi.DirectPlayGuid}");
        output.WriteLine();
        output.WriteLine("Version:");
        output.WriteLine($"  Major: {gi.Major}");
        output.WriteLine($"  Minor: {gi.Minor}");
        output.WriteLine($"  Release: {gi.Release}");
        output.WriteLine($"  Build: {gi.Build}");
        output.WriteLine($"  Bytecode Version: {gi.BytecodeVersion}");
        output.WriteLine($"  Branch: {gi.Branch}" + (!showBranchSource || string.IsNullOrEmpty(gi.BranchSource) ? string.Empty : $" (detected from the {gi.BranchSource} chunk)"));
        output.WriteLine();
        output.WriteLine("Window:");
        output.WriteLine($"  Default Width: {gi.DefaultWindowWidth}");
        output.WriteLine($"  Default Height: {gi.DefaultWindowHeight}");
        output.WriteLine();
        output.WriteLine("Flags:");
        PrintInfoFlags(output, gi.Info);
        output.WriteLine();
        output.WriteLine("Other:");
        output.WriteLine($"  Steam App ID: {gi.SteamAppID}");
        output.WriteLine($"  Timestamp: {gi.Timestamp}");
        output.WriteLine($"  License CRC32: {gi.LicenseCRC32}");
        output.WriteLine($"  Active Targets: {gi.ActiveTargets}");
        output.WriteLine($"  Room Order Count: {gi.RoomOrder?.Count ?? 0}");
        if (gi.BytecodeVersion >= 14)
        {
            output.WriteLine($"  Debugger Port: {gi.DebuggerPort}");
            output.WriteLine($"  Debugger Disabled: {gi.IsDebuggerDisabled}");
        }
        if (gi.Major >= 2)
        {
            output.WriteLine($"  GMS2 FPS: {gi.GMS2FPS}");
            output.WriteLine($"  GMS2 Allow Statistics: {gi.GMS2AllowStatistics}");
        }
    }

    private static void PrintInfoFlags(TextWriter output, GameMakerGeneralInfo.InfoFlags flags)
    {
        output.WriteLine($"  Fullscreen: {flags.HasFlag(GameMakerGeneralInfo.InfoFlags.Fullscreen)}");
        output.WriteLine($"  Interpolate: {flags.HasFlag(GameMakerGeneralInfo.InfoFlags.Interpolate)}");
        output.WriteLine($"  Scale: {flags.HasFlag(GameMakerGeneralInfo.InfoFlags.Scale)}");
        output.WriteLine($"  Show Cursor: {flags.HasFlag(GameMakerGeneralInfo.InfoFlags.ShowCursor)}");
        output.WriteLine($"  Sizeable: {flags.HasFlag(GameMakerGeneralInfo.InfoFlags.Sizeable)}");
        output.WriteLine($"  Steam Enabled: {flags.HasFlag(GameMakerGeneralInfo.InfoFlags.SteamEnabled)}");
        output.WriteLine($"  Borderless Window: {flags.HasFlag(GameMakerGeneralInfo.InfoFlags.BorderlessWindow)}");
        output.WriteLine($"  Use AppData Save Location: {flags.HasFlag(GameMakerGeneralInfo.InfoFlags.UseAppDataSaveLocation)}");
    }

    private static void PrintVariablesByInstanceType(TextWriter output, GameMakerData data)
    {
        if (data.Variables is not { Count: > 0 }) return;
        output.WriteLine();
        output.WriteLine("Variables by InstanceType:");
        foreach (var g in data.Variables.GroupBy(v => v.InstanceType).OrderByDescending(source => source.Count()))
        {
            output.WriteLine($"  {g.Key,-12} {g.Count(),6}");
        }
    }

    private static void PrintFunctionRange(TextWriter output, GameMakerData data)
    {
        if (data.Functions is not { Count: > 0 }) return;
        output.WriteLine();
        output.WriteLine("Functions (first/last):");
        output.WriteLine("  [0]    " + data.Functions[0]?.Name?.Content);
        output.WriteLine($"  [{data.Functions.Count - 1}] {data.Functions[data.Functions.Count - 1]?.Name?.Content}");
    }

    private static void PrintCodeEntryCounts(TextWriter output, GameMakerData data)
    {
        if (data.Code is not { Count: > 0 }) return;
        var topLevel = data.Code.Count(c => c.ParentEntry == null);
        output.WriteLine();
        output.WriteLine($"Code entries: {topLevel} top-level, {data.Code.Count - topLevel} child");
    }

    private static void PrintAudioGroups(TextWriter output, GameMakerData data)
    {
        if (data.AudioGroups is not { Count: > 0 }) return;
        output.WriteLine();
        output.WriteLine("AudioGroups:");
        for (var i = 0; i < data.AudioGroups.Count; i++)
        {
            output.WriteLine($"  [{i}] {data.AudioGroups[i]?.Name?.Content}");
        }
    }

    private static void PrintExtensions(TextWriter output, GameMakerData data)
    {
        if (data.Extensions is not { Count: > 0 }) return;
        output.WriteLine();
        output.WriteLine("Extensions:");
        foreach (var extension in data.Extensions)
        {
            output.WriteLine("  " + extension?.Name?.Content);
        }
    }

    private static void PrintRoomOrder(TextWriter output, GameMakerGeneralInfo? generalInfo)
    {
        if (generalInfo?.RoomOrder is not { Count: > 0 } roomOrder) return;
        output.WriteLine();
        output.WriteLine($"Room order ({roomOrder.Count} rooms):");
        for (var i = 0; i < Math.Min(10, roomOrder.Count); i++)
        {
            output.WriteLine($"  [{i}] {roomOrder[i]?.Resource?.Name?.Content ?? "?"}");
        }
        if (roomOrder.Count > 10)
        {
            output.WriteLine($"  ... and {roomOrder.Count - 10} more");
        }
    }

    private static void PrintGeneralInfoSnapshot(TextWriter output, GeneralInfoData? generalInfo)
    {
        if (generalInfo == null) return;
        output.WriteLine();
        output.WriteLine("GeneralInfo:");
        output.WriteLine("  DisplayName: " + generalInfo.DisplayName);
        output.WriteLine("  Name:        " + generalInfo.Name);
        output.WriteLine("  FileName:    " + generalInfo.FileName);
        output.WriteLine("  Config:      " + generalInfo.Config);
        output.WriteLine($"  GameID:      {generalInfo.GameID}");
        output.WriteLine($"  Version:     {generalInfo.Major}.{generalInfo.Minor}.{generalInfo.Release}.{generalInfo.Build}");
    }

    private static void PrintSnapshotLists(TextWriter output, G3MDataInfoSnapshot info)
    {
        var functionCount = info.ResourceCounts.GetValueOrDefault("Functions");
        if (info.VariablesByInstanceType.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Variables by InstanceType:");
            foreach (var (key, count) in info.VariablesByInstanceType.OrderByDescending(kvp => kvp.Value))
            {
                output.WriteLine($"  {key,-12} {count,6}");
            }
        }
        if (info.FirstFunction != null || info.LastFunction != null)
        {
            output.WriteLine();
            output.WriteLine("Functions (first/last):");
            output.WriteLine("  [0]    " + info.FirstFunction);
            output.WriteLine($"  [{Math.Max(functionCount - 1, 0)}] {info.LastFunction}");
        }
        if (info.ResourceCounts.GetValueOrDefault("Code") > 0)
        {
            output.WriteLine();
            output.WriteLine($"Code entries: {info.TopLevelCodeCount} top-level, {info.ChildCodeCount} child");
        }
        PrintSnapshotNames(output, "AudioGroups:", info.AudioGroups);
        PrintSnapshotNames(output, "Extensions:", info.Extensions, indexed: false);
        if (info.RoomOrderCount > 0)
        {
            output.WriteLine();
            output.WriteLine($"Room order ({info.RoomOrderCount} rooms):");
            for (var i = 0; i < info.RoomOrderPreview.Count; i++)
            {
                output.WriteLine($"  [{i}] {info.RoomOrderPreview[i]}");
            }
            if (info.RoomOrderCount > info.RoomOrderPreview.Count)
            {
                output.WriteLine($"  ... and {info.RoomOrderCount - info.RoomOrderPreview.Count} more");
            }
        }
    }

    private static void PrintSnapshotNames(TextWriter output, string title, List<string> names, bool indexed = true)
    {
        if (names.Count == 0) return;
        output.WriteLine();
        output.WriteLine(title);
        for (var i = 0; i < names.Count; i++)
        {
            output.WriteLine(indexed ? $"  [{i}] {names[i]}" : "  " + names[i]);
        }
    }
}
