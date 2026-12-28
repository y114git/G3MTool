using System;
using System.IO;
using System.Linq;
using G3MLib.DataFile;
using G3MLib.DataFile.Models;
using G3MLib.Modding.Resources;

EnsureDataLoaded();

if (string.IsNullOrEmpty(InputDir))
    throw new Exception("InputDir is not set.");
if (!Directory.Exists(InputDir))
    throw new Exception($"Input directory does not exist: {InputDir}");

var rooms = Data.Rooms.ToHashSet();
var order = Data.GeneralInfo?.RoomOrder?.ToList();

ResourceImportService.Import("Rooms", Data, InputDir);

// The library takes the room order of a whole patch, which lacks the rooms only this game has: keep the game's and add the new rooms.
if (order != null)
{
    Data.GeneralInfo.RoomOrder.Clear();
    foreach (var room in order.Concat(Data.Rooms.Where(room => !rooms.Contains(room)).Select(room => new GameMakerResourceById<GameMakerRoom, GameMakerChunkROOM> { Resource = room })))
        Data.GeneralInfo.RoomOrder.Add(room);
}
