using System;
using System.Collections.Generic;
using System.Globalization;
using ApiPerleRare.Application.Doublons;
using ApiPerleRare.ScheduledTasks;
using MySqlConnector;

namespace ApiPerleRare.Services;

/// <summary>
/// Construit et lit la file <c>property_doublon_candidat</c>. Deux créneaux par jour de Paris (8 h et 18 h).
/// </summary>
internal static class DoublonCandidateStore
{
	private static readonly object Gate = new object();

	internal sealed class QueueRow
	{
		public string GroupKey { get; set; }

		public string PropertyIdsRaw { get; set; }

		public int PairCount { get; set; }

		public int MemberCount { get; set; }

		public string Cp { get; set; }

		public int Prix { get; set; }

		public double SurfaceMin { get; set; }

		public double SurfaceMax { get; set; }

		public List<string> PropertyIds { get; set; }
	}

	internal sealed class QueueSnapshot
	{
		public bool TableReady { get; set; } = true;

		public int Pending { get; set; }

		public int Confirmed { get; set; }

		public int Rejected { get; set; }

		public int CurrentIndex { get; set; }

		public QueueRow Current { get; set; }
	}

	internal static QueueSnapshot Read(MySqlConnection conn, int skip, bool rebuildIfDue)
	{
		if (rebuildIfDue)
		{
			try
			{
				EnsureFresh(conn);
			}
			catch (MySqlException ex) when (ex.Number == 1146)
			{
				return new QueueSnapshot { TableReady = false };
			}
		}

		QueueSnapshot snap = new QueueSnapshot();
		try
		{
			using (MySqlCommand countCmd = conn.CreateCommand())
			{
				countCmd.CommandText = @"
SELECT PDC_Status, COUNT(*)
FROM property_doublon_candidat
GROUP BY PDC_Status";
				using MySqlDataReader reader = countCmd.ExecuteReader();
				while (reader.Read())
				{
					string status = reader.IsDBNull(0) ? "" : reader.GetString(0);
					int n = reader.GetInt32(1);
					if (status == "pending")
					{
						snap.Pending = n;
					}
					else if (status == DoublonReviewLogic.DecisionConfirmed)
					{
						snap.Confirmed = n;
					}
					else if (status == DoublonReviewLogic.DecisionRejected)
					{
						snap.Rejected = n;
					}
				}
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			snap.TableReady = false;
			return snap;
		}

		if (snap.Pending == 0)
		{
			return snap;
		}

		int index = ((skip % snap.Pending) + snap.Pending) % snap.Pending;
		snap.CurrentIndex = index;
		using MySqlCommand rowCmd = conn.CreateCommand();
		rowCmd.CommandText = @"
SELECT PDC_GroupKey, PDC_PropertyIds, PDC_PairCount, PDC_MemberCount, PDC_Cp, PDC_Prix, PDC_SurfaceMin, PDC_SurfaceMax
FROM property_doublon_candidat
WHERE PDC_Status = 'pending'
ORDER BY PDC_PairCount DESC, PDC_Cp, PDC_Prix, PDC_GroupKey
LIMIT 1 OFFSET @skip";
		rowCmd.Parameters.AddWithValue("@skip", index);
		using MySqlDataReader row = rowCmd.ExecuteReader();
		if (row.Read())
		{
			string raw = row.IsDBNull(1) ? "" : row.GetString(1);
			snap.Current = new QueueRow
			{
				GroupKey = row.GetString(0),
				PropertyIdsRaw = raw,
				PairCount = row.GetInt32(2),
				MemberCount = row.GetInt32(3),
				Cp = row.IsDBNull(4) ? "" : row.GetString(4),
				Prix = row.GetInt32(5),
				SurfaceMin = row.GetDouble(6),
				SurfaceMax = row.GetDouble(7),
				PropertyIds = SplitIds(raw),
			};
		}
		return snap;
	}

	internal static QueueRow FindPending(MySqlConnection conn, string groupKey)
	{
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.CommandText = @"
SELECT PDC_GroupKey, PDC_PropertyIds, PDC_PairCount, PDC_MemberCount, PDC_Cp, PDC_Prix, PDC_SurfaceMin, PDC_SurfaceMax
FROM property_doublon_candidat
WHERE PDC_GroupKey = @key AND PDC_Status = 'pending'";
		cmd.Parameters.AddWithValue("@key", groupKey ?? "");
		using MySqlDataReader row = cmd.ExecuteReader();
		if (!row.Read())
		{
			return null;
		}
		string raw = row.IsDBNull(1) ? "" : row.GetString(1);
		return new QueueRow
		{
			GroupKey = row.GetString(0),
			PropertyIdsRaw = raw,
			PairCount = row.GetInt32(2),
			MemberCount = row.GetInt32(3),
			Cp = row.IsDBNull(4) ? "" : row.GetString(4),
			Prix = row.GetInt32(5),
			SurfaceMin = row.GetDouble(6),
			SurfaceMax = row.GetDouble(7),
			PropertyIds = SplitIds(raw),
		};
	}

	internal static void MarkDecided(MySqlConnection conn, MySqlTransaction tx, string groupKey, string decision, string reviewedBy, DateTime reviewedAt)
	{
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.Transaction = tx;
		cmd.CommandText = @"
UPDATE property_doublon_candidat
SET PDC_Status = @status, PDC_ReviewedAt = @at, PDC_ReviewedBy = @by
WHERE PDC_GroupKey = @key AND PDC_Status = 'pending'";
		cmd.Parameters.AddWithValue("@status", decision);
		cmd.Parameters.AddWithValue("@at", reviewedAt);
		cmd.Parameters.AddWithValue("@by", (object)reviewedBy ?? DBNull.Value);
		cmd.Parameters.AddWithValue("@key", groupKey);
		cmd.ExecuteNonQuery();
	}

	internal static void InsertPendingRemainder(
		MySqlConnection conn,
		MySqlTransaction tx,
		QueueRow source,
		IReadOnlyList<string> remaining,
		DateTime builtAt)
	{
		if (source == null || remaining == null || remaining.Count < DoublonCandidateLogic.MinGroupSize)
		{
			return;
		}
		string key = DoublonCandidateLogic.GroupKeyFor(remaining);
		if (string.IsNullOrEmpty(key) || string.Equals(key, source.GroupKey, StringComparison.Ordinal))
		{
			return;
		}
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.Transaction = tx;
		cmd.CommandText = @"
INSERT INTO property_doublon_candidat
  (PDC_GroupKey, PDC_PropertyIds, PDC_PairCount, PDC_MemberCount, PDC_Cp, PDC_Prix, PDC_SurfaceMin, PDC_SurfaceMax, PDC_Status, PDC_BuiltAt)
VALUES
  (@key, @ids, @pairs, @members, @cp, @prix, @smin, @smax, 'pending', @built)
ON DUPLICATE KEY UPDATE
  PDC_PropertyIds = VALUES(PDC_PropertyIds),
  PDC_PairCount = VALUES(PDC_PairCount),
  PDC_MemberCount = VALUES(PDC_MemberCount),
  PDC_Status = 'pending',
  PDC_ReviewedAt = NULL,
  PDC_ReviewedBy = NULL,
  PDC_BuiltAt = VALUES(PDC_BuiltAt)";
		cmd.Parameters.AddWithValue("@key", key);
		cmd.Parameters.AddWithValue("@ids", string.Join("|", remaining));
		cmd.Parameters.AddWithValue("@pairs", DoublonCandidateLogic.PairCountOf(remaining.Count));
		cmd.Parameters.AddWithValue("@members", remaining.Count);
		cmd.Parameters.AddWithValue("@cp", source.Cp ?? "");
		cmd.Parameters.AddWithValue("@prix", source.Prix);
		cmd.Parameters.AddWithValue("@smin", source.SurfaceMin);
		cmd.Parameters.AddWithValue("@smax", source.SurfaceMax);
		cmd.Parameters.AddWithValue("@built", builtAt);
		cmd.ExecuteNonQuery();
	}

	internal static int EnsureFresh(MySqlConnection conn)
	{
		lock (Gate)
		{
			DateTime paris = YanportGhostCleanup.ToParisTime(DateTime.UtcNow);
			int? last = ReadCursor(conn);
			if (!DoublonCandidateLogic.ShouldRebuild(last, paris))
			{
				return -1;
			}
			return Rebuild(conn, paris);
		}
	}

	internal static int Rebuild(MySqlConnection conn, DateTime paris)
	{
		List<DoublonCandidateLogic.Listing> listings = LoadListings(conn);
		HashSet<string> rejected = LoadRejectedPairs(conn);
		List<DoublonCandidateLogic.CandidateGroup> groups = DoublonCandidateLogic.BuildGroups(listings, rejected);

		using MySqlTransaction tx = conn.BeginTransaction();
		try
		{
			using (MySqlCommand deleteCmd = conn.CreateCommand())
			{
				deleteCmd.Transaction = tx;
				deleteCmd.CommandText = "DELETE FROM property_doublon_candidat WHERE PDC_Status = 'pending'";
				deleteCmd.ExecuteNonQuery();
			}

			using (MySqlCommand insertCmd = conn.CreateCommand())
			{
				insertCmd.Transaction = tx;
				insertCmd.CommandText = @"
INSERT IGNORE INTO property_doublon_candidat
  (PDC_GroupKey, PDC_PropertyIds, PDC_PairCount, PDC_MemberCount, PDC_Cp, PDC_Prix, PDC_SurfaceMin, PDC_SurfaceMax, PDC_Status, PDC_BuiltAt)
VALUES
  (@key, @ids, @pairs, @members, @cp, @prix, @smin, @smax, 'pending', @built)";
				MySqlParameter pKey = insertCmd.Parameters.Add("@key", MySqlDbType.VarChar, 64);
				MySqlParameter pIds = insertCmd.Parameters.Add("@ids", MySqlDbType.Text);
				MySqlParameter pPairs = insertCmd.Parameters.Add("@pairs", MySqlDbType.Int32);
				MySqlParameter pMembers = insertCmd.Parameters.Add("@members", MySqlDbType.Int32);
				MySqlParameter pCp = insertCmd.Parameters.Add("@cp", MySqlDbType.VarChar, 10);
				MySqlParameter pPrix = insertCmd.Parameters.Add("@prix", MySqlDbType.Int32);
				MySqlParameter pMin = insertCmd.Parameters.Add("@smin", MySqlDbType.Double);
				MySqlParameter pMax = insertCmd.Parameters.Add("@smax", MySqlDbType.Double);
				MySqlParameter pBuilt = insertCmd.Parameters.Add("@built", MySqlDbType.DateTime);
				pBuilt.Value = paris;

				foreach (DoublonCandidateLogic.CandidateGroup group in groups)
				{
					pKey.Value = group.GroupKey;
					pIds.Value = string.Join("|", group.PropertyIds);
					pPairs.Value = group.PairCount;
					pMembers.Value = group.PropertyIds.Count;
					pCp.Value = group.Cp;
					pPrix.Value = group.Prix;
					pMin.Value = group.SurfaceMin;
					pMax.Value = group.SurfaceMax;
					insertCmd.ExecuteNonQuery();
				}
			}

			using (MySqlCommand cursorCmd = conn.CreateCommand())
			{
				cursorCmd.Transaction = tx;
				cursorCmd.CommandText = @"
INSERT INTO admin_versions (AV_ParamName, AV_Version)
VALUES (@name, @version)
ON DUPLICATE KEY UPDATE AV_Version = @version";
				cursorCmd.Parameters.AddWithValue("@name", DoublonCandidateLogic.CursorParam);
				cursorCmd.Parameters.AddWithValue("@version", DoublonCandidateLogic.CursorAfterBuild(paris));
				cursorCmd.ExecuteNonQuery();
			}

			tx.Commit();
		}
		catch
		{
			tx.Rollback();
			throw;
		}

		return groups.Count;
	}

	private static int? ReadCursor(MySqlConnection conn)
	{
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.CommandText = "SELECT AV_Version FROM admin_versions WHERE AV_ParamName = @name";
		cmd.Parameters.AddWithValue("@name", DoublonCandidateLogic.CursorParam);
		object value = cmd.ExecuteScalar();
		if (value == null || value == DBNull.Value)
		{
			return null;
		}
		return Convert.ToInt32(value, CultureInfo.InvariantCulture);
	}

	private static List<DoublonCandidateLogic.Listing> LoadListings(MySqlConnection conn)
	{
		List<DoublonCandidateLogic.Listing> listings = new List<DoublonCandidateLogic.Listing>();
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.CommandText = DoublonCandidateLogic.SelectEligibleSql;
		cmd.CommandTimeout = 60;
		using MySqlDataReader reader = cmd.ExecuteReader();
		while (reader.Read())
		{
			string id = reader.IsDBNull(0) ? null : reader.GetString(0)?.Trim();
			if (string.IsNullOrEmpty(id))
			{
				continue;
			}
			listings.Add(new DoublonCandidateLogic.Listing(
				id,
				reader.IsDBNull(1) ? "" : reader.GetString(1),
				reader.IsDBNull(2) ? 0 : Convert.ToDouble(reader.GetValue(2), CultureInfo.InvariantCulture),
				reader.IsDBNull(3) ? 0 : Convert.ToDouble(reader.GetValue(3), CultureInfo.InvariantCulture),
				reader.IsDBNull(4) ? null : SafeDate(reader, 4),
				reader.IsDBNull(5) ? null : SafeDate(reader, 5)));
		}
		return listings;
	}

	private static HashSet<string> LoadRejectedPairs(MySqlConnection conn)
	{
		HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
		try
		{
			using MySqlCommand cmd = conn.CreateCommand();
			cmd.CommandText = DoublonReviewLogic.SelectRejectedReviewsSql;
			using MySqlDataReader reader = cmd.ExecuteReader();
			while (reader.Read())
			{
				string a = reader.IsDBNull(0) ? null : reader.GetString(0);
				string b = reader.IsDBNull(1) ? null : reader.GetString(1);
				string key = DoublonReviewLogic.CanonicalPairKey(a, b);
				if (!string.IsNullOrEmpty(key))
				{
					keys.Add(key);
				}
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return keys;
		}
		return keys;
	}

	private static DateTime? SafeDate(MySqlDataReader reader, int ordinal)
	{
		try
		{
			DateTime dt = reader.GetDateTime(ordinal);
			return dt.Year >= 1000 ? dt : null;
		}
		catch
		{
			return null;
		}
	}

	internal static List<string> SplitIds(string raw)
	{
		List<string> ids = new List<string>();
		foreach (string part in (raw ?? "").Split('|'))
		{
			string id = part.Trim();
			if (id.Length > 0)
			{
				ids.Add(id);
			}
		}
		return ids;
	}
}
