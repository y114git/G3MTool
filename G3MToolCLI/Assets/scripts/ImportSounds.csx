using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Collections.Generic;
using G3MLib.DataFile;
using G3MLib.DataFile.Models;
using static G3MLib.DataFile.Models.GameMakerSound;
using static G3MLib.DataFile.GameMakerData;




void PrintLine(string s) { if (Verbose) Console.WriteLine(s); }

string GetInputDirectory()
{
    string inputDir = InputDir;
    if (string.IsNullOrEmpty(inputDir))
        throw new Exception("InputDir is not set.");
    if (!Directory.Exists(inputDir))
        throw new Exception($"Input directory does not exist: {inputDir}");
    return inputDir;
}




EnsureDataLoaded();

string soundsIn = GetInputDirectory();
PrintLine($"[ImportSounds] Importing from: {soundsIn}");

int imported = 0;
int created = 0;
int skipped = 0;
int metadataApplied = 0;

SyncBinding("AudioGroups, EmbeddedAudio, Sounds, Strings", true);


var soundDirs = new List<string>();
foreach (var dir in Directory.GetDirectories(soundsIn).Order(StringComparer.OrdinalIgnoreCase))
{
    soundDirs.Add(Path.GetFileName(dir));
}

PrintLine($"[ImportSounds] Found {soundDirs.Count} sound(s) to process");

foreach (string soundName in soundDirs)
{
    string soundDir = Path.Combine(soundsIn, soundName);
    string oggFile = Path.Combine(soundDir, soundName + ".ogg");
    string wavFile = Path.Combine(soundDir, soundName + ".wav");
    string metaFile = Path.Combine(soundDir, soundName + ".json");


    string audioFile = null;
    bool isOGG = false;
    bool isWAV = false;

    if (File.Exists(oggFile))
    {
        audioFile = oggFile;
        isOGG = true;
    }
    else if (File.Exists(wavFile))
    {
        audioFile = wavFile;
        isWAV = true;
    }


    if (audioFile == null && !File.Exists(metaFile))
    {
        skipped++;
        continue;
    }


    if (audioFile == null && File.Exists(metaFile))
    {
        var existingSound = Data.Sounds.ByName(soundName);
        if (existingSound == null)
        {
            PrintLine($"[ImportSounds] Skipping {soundName}: no audio file and sound doesn't exist");
            skipped++;
            continue;
        }

        try
        {
            ApplyMetadata(existingSound, metaFile);
            metadataApplied++;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ImportSounds] Failed to apply metadata for {soundName}: {ex.Message}");
        }
        continue;
    }

    try
    {
        byte[] audioData = File.ReadAllBytes(audioFile);
        if (audioData == null || audioData.Length == 0)
        {
            Console.WriteLine($"[ImportSounds] Failed to read {soundName}: empty file");
            skipped++;
            continue;
        }

        GameMakerSound sound = Data.Sounds.ByName(soundName);
        bool isNew = false;

        if (sound == null)
        {

            sound = new GameMakerSound();
            sound.Name = Data.Strings.MakeString(soundName);
            sound.File = Data.Strings.MakeString(soundName + (isOGG ? ".ogg" : ".wav"));
            sound.Type = isOGG ? Data.Strings.MakeString(".ogg") : Data.Strings.MakeString(".wav");
            sound.Volume = 1.0f;
            sound.Pitch = 1.0f;
            sound.Preload = true;
            sound.Flags = AudioEntryFlags.IsEmbedded;
            if (isOGG)
            {
                sound.Flags |= AudioEntryFlags.IsCompressed;
            }


            sound.AudioFile = new GameMakerEmbeddedAudio();
            sound.AudioFile.Data = audioData;


            Data.EmbeddedAudio.Add(sound.AudioFile);
            sound.AudioID = Data.EmbeddedAudio.Count - 1;


            if (Data.AudioGroups != null && Data.AudioGroups.Count > 0)
            {
                sound.AudioGroup = Data.AudioGroups[0];
                sound.GroupID = 0;
            }

            isNew = true;
            created++;
            PrintLine($"[ImportSounds] Creating NEW sound: {soundName}");
        }
        else
        {

            if (sound.AudioFile == null)
            {
                sound.AudioFile = new GameMakerEmbeddedAudio();
                Data.EmbeddedAudio.Add(sound.AudioFile);
                sound.AudioID = Data.EmbeddedAudio.Count - 1;
            }
            sound.AudioFile.Data = audioData;


            sound.Flags |= AudioEntryFlags.IsEmbedded;
            if (isOGG)
            {
                sound.Flags |= AudioEntryFlags.IsCompressed;
            }
            else
            {
                sound.Flags &= ~AudioEntryFlags.IsCompressed;
            }
        }


        if (File.Exists(metaFile))
        {
            try
            {
                ApplyMetadata(sound, metaFile);
                metadataApplied++;
            }
            catch (Exception metaEx)
            {
                Console.WriteLine($"[ImportSounds] Warning: Failed to apply metadata for {soundName}: {metaEx.Message}");
            }
        }

        if (isNew)
        {
            Data.Sounds.Add(sound);
        }

        imported++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[ImportSounds] Failed to import {soundName}: {ex.Message}");
        skipped++;
    }
}

PrintLine($"[ImportSounds] Summary: {imported} imported ({created} new, {metadataApplied} with metadata), {skipped} skipped");

void ApplyMetadata(GameMakerSound sound, string metaFile)
{
    string jsonContent = File.ReadAllText(metaFile, Encoding.UTF8);
    JsonDocument jsonDoc = JsonDocument.Parse(jsonContent);
    JsonElement root = jsonDoc.RootElement;

    if (root.TryGetProperty("volume", out JsonElement volumeElm))
    {
        sound.Volume = (float)volumeElm.GetDouble();
    }

    if (root.TryGetProperty("pitch", out JsonElement pitchElm))
    {
        sound.Pitch = (float)pitchElm.GetDouble();
    }

    if (root.TryGetProperty("preload", out JsonElement preloadElm))
    {
        sound.Preload = preloadElm.GetBoolean();
    }

    if (root.TryGetProperty("effects", out JsonElement effectsElm))
    {
        sound.Effects = (uint)effectsElm.GetInt32();
    }

    if (root.TryGetProperty("flags", out JsonElement flagsElm))
    {
        uint flagsValue = (uint)flagsElm.GetInt32();
        sound.Flags = (AudioEntryFlags)flagsValue;
    }

    if (root.TryGetProperty("audioGroupName", out JsonElement audioGroupNameElm))
    {
        string audioGroupName = audioGroupNameElm.GetString();
        if (!string.IsNullOrEmpty(audioGroupName) && Data.AudioGroups != null)
        {
            var audioGroup = Data.AudioGroups.ByName(audioGroupName);
            if (audioGroup != null)
            {
                sound.AudioGroup = audioGroup;
                sound.GroupID = Data.AudioGroups.IndexOf(audioGroup);
            }
        }
    }

    if (root.TryGetProperty("audioLength", out JsonElement audioLengthElm) && Data.IsVersionAtLeast(2024, 6))
    {
        sound.AudioLength = (float)audioLengthElm.GetDouble();
    }

    jsonDoc.Dispose();
}
