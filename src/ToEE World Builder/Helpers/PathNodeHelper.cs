using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Forms;

namespace WorldBuilder.Helpers
{
	/// <summary>
	///     Path node helper class. Contains auxiliary functions to work with PND files.
	/// </summary>
	public static class PathNodeHelper
	{
		private static readonly string SectorsPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Sectors");
		private static readonly Dictionary<string, bool[]> BlockedTileCache = new Dictionary<string, bool[]>();
		private static readonly object CacheLock = new object();
		private static bool truncatedSectorData = false;

		public static bool HasTruncatedSectorData
		{
			get { lock (CacheLock) return truncatedSectorData; }
		}

		public static void ClearCache()
		{
			lock (CacheLock)
			{
				BlockedTileCache.Clear();
				truncatedSectorData = false;
			}
		}

		public static PathNode ReadPathNode(this BinaryReader reader)
		{
			return new PathNode(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadSingle(), reader.ReadSingle());
		}

		public static void WritePathNode(this BinaryWriter writer, PathNode node)
		{
			writer.Write(node.Id);
			writer.Write(node.X);
			writer.Write(node.Y);
			writer.Write(node.OffsetX);
			writer.Write(node.OffsetY);
		}

		public static bool IsAvailableTile(int x, int y)
		{
			if (x < 0 || x > 0x3fff || y < 0 || y > 0x0fff)
				return false;

			//todo: nasty mix of responsibility
			string sector = SecHelper.GetSectorCorrespondence(x, y).ToString();
			string sectfile = Path.Combine(SectorsPath, sector + ".sec");
			if (!File.Exists(sectfile)) return false; // check if this sector tile is taken first

			int maxX, maxY, minX, minY;
			SecHelper.GetMinMax(sector, out minY, out maxY, out minX, out maxX);
			int distX = x - minX;
			int distY = y - minY;
			if (distX < 0 || distX > 63 || distY < 0 || distY > 63)
				return false;

			bool[] blocked = GetBlockedTileMap(sectfile);
			return !blocked[distY * 64 + distX];
		}

		private static bool[] GetBlockedTileMap(string sectfile)
		{
			lock (CacheLock)
			{
				bool[] cached;
				if (BlockedTileCache.TryGetValue(sectfile, out cached))
					return cached;
			}

			bool[] blocked = LoadBlockedTileMap(sectfile);
			lock (CacheLock)
				BlockedTileCache[sectfile] = blocked;
			return blocked;
		}

		// Reads a sector file once and returns one flag per tile (true when the tile is blocked).
		// Truncated files fall back to marking the missing tail blocked; other I/O failures propagate.
		private static bool[] LoadBlockedTileMap(string sectfile)
		{
			bool[] blocked = new bool[4096];
			int tile_index = 0;
			bool truncated = false;

			try
			{
				using (var stream = new FileStream(sectfile, FileMode.Open, FileAccess.Read, FileShare.Read))
				using (var reader = new BinaryReader(stream))
				{
					long fileLength = stream.Length;
					if (fileLength < 4)
					{
						truncated = true;
					}
					else
					{
						uint lightsCount = reader.ReadUInt32();
						for (uint i = 0; i < lightsCount; i++)
							LightEditorEx.LoadLightFromSEC(reader);

						for (; tile_index < 4096; tile_index++)
						{
							if (stream.Position + 16 > fileLength)
							{
								truncated = true;
								break;
							}

							blocked[tile_index] = reader.ReadUInt64() > 32;
							reader.ReadUInt64();
						}
					}
				}
			}
			catch (EndOfStreamException)
			{
				// Treat tiles beyond a truncated/corrupt tail as blocked; operational
				// read failures propagate so callers can report an incomplete run.
				truncated = true;
			}

			if (truncated)
			{
				lock (CacheLock)
					truncatedSectorData = true;
				for (; tile_index < 4096; tile_index++)
					blocked[tile_index] = true;
			}

			return blocked;
		}
	}
}