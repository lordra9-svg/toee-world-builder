using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WorldBuilder.Helpers;

namespace WorldBuilder
{
	public class PathNodeCollection
	{
		private readonly object theDoor = new object();
		private readonly Dictionary<uint, PathNode> nodes = new Dictionary<uint, PathNode>();
		private readonly Dictionary<uint, HashSet<uint>> goals = new Dictionary<uint, HashSet<uint>>();

		public PathNode this[uint id]
		{
			get { return nodes[id]; }
			private set
			{
				nodes[id] = value;
				if (!goals.ContainsKey(id))
					goals[id] = new HashSet<uint>();
				if (id > TopId) TopId = id;
			}
		}
		public PathNode this[uint x, uint y] { get { return nodes.Values.FirstOrDefault(n => n.X == x && n.Y == y); } }

		public uint TopId { get; private set; }
		public int Count { get { lock (theDoor) return nodes.Count; } }

		public bool TryGet(uint id, out PathNode node)
		{
			lock (theDoor)
				return nodes.TryGetValue(id, out node);
		}
		public IEnumerable<PathNode> SortedValues { get { lock (theDoor) return nodes.Values.OrderBy(n => n.Id).ToArray(); } }

		public IEnumerable<uint> GetSortedGoalsFor(uint nodeId)
		{
			lock (theDoor)
			{
				HashSet<uint> set;
				if (!goals.TryGetValue(nodeId, out set))
					return new uint[0];
				return set.OrderBy(key => key).ToArray();
			}
		}

		private void AddGoal(uint nodeId1, uint nodeId2)
		{
			if (nodeId1 == nodeId2) return;

			if (!goals.ContainsKey(nodeId1)) goals[nodeId1] = new HashSet<uint>();
			if (!goals.ContainsKey(nodeId2)) goals[nodeId2] = new HashSet<uint>();
			goals[nodeId1].Add(nodeId2);
			goals[nodeId2].Add(nodeId1);
		}

		private void AddAllGoalsFor(PathNode node, double vicinity)
		{
			foreach (var neighbourId in nodes.Values.Where(neighbour => neighbour.IsNear(node, vicinity)).Select(neighbour => neighbour.Id))
				AddGoal(node.Id, neighbourId);
		}

		public void RegenerateLinks(double vicinity)
		{
			lock (theDoor)
			{
				goals.Clear();
				foreach (var node in nodes.Values)
					goals[node.Id] = new HashSet<uint>();
				foreach (var node in nodes.Values)
					AddAllGoalsFor(node, vicinity);
			}
		}

		public bool Add(PathNode newNode, double vicinity)
		{
			lock (theDoor)
			{
				if (nodes.ContainsKey(newNode.Id)) return false;

				this[newNode.Id] = newNode;
				AddAllGoalsFor(newNode, vicinity);
			}
			return true;
		}

		public void Remove(PathNode node)
		{
			lock (theDoor)
			{
				HashSet<uint> nodeGoals;
				if (goals.TryGetValue(node.Id, out nodeGoals))
				{
					foreach (uint goalId in nodeGoals)
					{
						HashSet<uint> goalSet;
						if (goals.TryGetValue(goalId, out goalSet))
							goalSet.Remove(node.Id);
					}
					goals.Remove(node.Id);
				}
				nodes.Remove(node.Id);
			}
		}

		/// <summary>
		/// Generate automated path nodes
		/// </summary>
		public static PathNodeCollection AutoGenerate(int fromX, int toX, int fromY, int toY, int step, double vicinity, Action<double> onProgress)
		{
			var result = new PathNodeCollection();
			if (step <= 0 || toX < fromX || toY < fromY)
				return result;

			// Cache the per-sector blocked tile maps for the duration of the generation run
			PathNodeHelper.ClearCache();

			var spanX = toX - fromX;
			var spanY = toY - fromY;
			var progressDivisor = (double) spanX * spanY;
			if (progressDivisor <= 0)
				progressDivisor = 1;

			for (var x = fromX; x <= toX; x += step)
			{
				for (var y = fromY; y <= toY; y += step)
				{
					var tile = new[]
									{
										Tuple.Create(x    , y    ),
										Tuple.Create(x + 3, y    ),
										Tuple.Create(x    , y + 3),
										Tuple.Create(x    , y - 3),
										Tuple.Create(x - 3, y    ),
										Tuple.Create(x + 3, y + 3),
										Tuple.Create(x - 3, y - 3),
										Tuple.Create(x + 3, y - 3),
										Tuple.Create(x - 3, y + 3),
									}
						.Where(t => t.Item1 >= 0 && t.Item1 <= 0x3fff && t.Item2 >= 0 && t.Item2 <= 0x0fff)
						.Where(t => result[(uint) t.Item1, (uint) t.Item2] == null)
						.FirstOrDefault(n => PathNodeHelper.IsAvailableTile(n.Item1, n.Item2));
					if (tile != null)
					{
						result.Add(new PathNode(result.TopId + 1, (uint) tile.Item1, (uint) tile.Item2, 0f, 0f), vicinity);
						if (onProgress != null)
						{
							double progress = ((double) (x - fromX) * spanY + (y - fromY)) / progressDivisor;
							onProgress(Math.Min(1d, Math.Max(0d, progress)));
						}
					}
				}
				if (onProgress != null)
				{
					double progress = ((double) (x - fromX + 1) * spanY) / progressDivisor;
					onProgress(Math.Min(1d, Math.Max(0d, progress)));
				}
			}
			return result;
		}

		public static PathNodeCollection Read(string filename)
		{
			var result = new PathNodeCollection();
			using (var reader = new BinaryReader(new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read)))
			{
				long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
				if (remaining < 4)
					throw new InvalidDataException("The path node file is truncated or corrupt.");

				uint nodeCount = reader.ReadUInt32();
				if ((long) nodeCount * 24 > remaining - 4)
					throw new InvalidDataException("The path node file has an invalid node count.");

				var pendingGoals = new Dictionary<uint, HashSet<uint>>();
				for (int i = 0; i < nodeCount; i++)
				{
					PathNode node = reader.ReadPathNode();
					result[node.Id] = node;
					remaining = reader.BaseStream.Length - reader.BaseStream.Position;
					if (remaining < 4)
						throw new InvalidDataException("The path node file is truncated or corrupt.");

					uint goalsCount = reader.ReadUInt32();
					if ((long) goalsCount * 4 > remaining - 4)
						throw new InvalidDataException("The path node file has an invalid goal count.");

					for (int j = 0; j < goalsCount; j++)
					{
						uint goalId = reader.ReadUInt32();
						if (goalId == node.Id) continue;
						HashSet<uint> pending;
						if (!pendingGoals.TryGetValue(node.Id, out pending))
						{
							pending = new HashSet<uint>();
							pendingGoals[node.Id] = pending;
						}
						pending.Add(goalId);
					}
				}

				foreach (var pair in pendingGoals)
				{
					if (!result.nodes.ContainsKey(pair.Key))
						continue;
					foreach (var goalId in pair.Value)
					{
						if (result.nodes.ContainsKey(goalId))
							result.AddGoal(pair.Key, goalId);
					}
				}
			}
			return result;
		}

		public void Save(string filename)
		{
			lock (theDoor)
			{
				string temp_file = Helper.GetSiblingTempPath(filename, ".tmp");
				string backup_file = Helper.GetSiblingTempPath(filename, ".bak");
				bool targetExisted = File.Exists(filename);
				bool replaceAttempted = false;
				try
				{
					using (var writer = new BinaryWriter(new FileStream(temp_file, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
					{
						writer.Write((uint) Count);
						foreach (var id in nodes.Keys.OrderByDescending(key => key))
						{
							writer.WritePathNode(nodes[id]);
							HashSet<uint> nodeGoals;
							if (!goals.TryGetValue(id, out nodeGoals))
								nodeGoals = new HashSet<uint>();
							writer.Write((uint) nodeGoals.Count);
							foreach (var goal in nodeGoals.OrderByDescending(key => key))
								writer.Write(goal);
						}
						writer.Flush();
					}

					if (targetExisted)
					{
						replaceAttempted = true;
						File.Replace(temp_file, filename, backup_file);
						try
						{
							if (File.Exists(backup_file))
								File.Delete(backup_file);
						}
						catch (Exception)
						{
						}
					}
					else
					{
						replaceAttempted = true;
						File.Move(temp_file, filename);
					}
				}
				catch (Exception)
				{
					if (targetExisted)
					{
						try
						{
							if (!File.Exists(filename))
							{
								if (File.Exists(backup_file))
									File.Move(backup_file, filename);
							}
							else if (File.Exists(backup_file))
							{
								File.Delete(backup_file);
							}
						}
						catch (Exception)
						{
						}
					}
					try
					{
						// Keep the staged copy when a failed replace left the destination
						// missing and no backup could be restored.
						if (File.Exists(temp_file) && (!replaceAttempted || File.Exists(filename)))
							File.Delete(temp_file);
					}
					catch (Exception)
					{
					}
					throw;
				}
			}
		}
	}
}