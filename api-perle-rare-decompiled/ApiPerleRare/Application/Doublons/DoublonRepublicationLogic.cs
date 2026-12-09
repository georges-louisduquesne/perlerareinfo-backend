using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MySqlConnector;

namespace ApiPerleRare.Application.Doublons;

/// <summary>
/// Une republication (nouveau crawl, prix modifié) du même texte à la même adresse
/// rejoint le groupe déjà dédoublonné. Un refus « pas doublon » empêche le lien.
/// Deux fiches encore seules ne sont pas fusionnées : ça reste la file Admin.
/// </summary>
internal static class DoublonRepublicationLogic
{
	internal const int MinDescriptionChars = 80;

	internal const double SurfaceWindowMeters = 1.0;

	internal const int MaxLinksPerRun = 3000;

	internal const string SelectOpenSql = @"
SELECT P_PropertyId, IFNULL(P_DoublonPropertyId, ''), IFNULL(P_Cp, ''), IFNULL(P_AdresseNum, ''),
       IFNULL(P_AdresseRue, ''), P_Surface, MD5(P_Description), IFNULL(P_TypeTransaction, '')
FROM property
WHERE P_State = 1
  AND (P_DateFin IS NULL OR P_DateFin < '1000-01-01')
  AND IFNULL(P_EstRattrapage, 0) <> 4
  AND CHAR_LENGTH(P_Description) >= 80
  AND P_AdresseNum IS NOT NULL AND TRIM(P_AdresseNum) <> ''
  AND P_AdresseRue IS NOT NULL AND TRIM(P_AdresseRue) <> ''
  AND P_Surface > 0";

	internal const string SelectCohortSql = @"
SELECT P_PropertyId, IFNULL(P_DoublonPropertyId, ''), IFNULL(P_Cp, ''), IFNULL(P_AdresseNum, ''),
       IFNULL(P_AdresseRue, ''), P_Surface, MD5(P_Description), IFNULL(P_TypeTransaction, '')
FROM property
WHERE P_State = 1
  AND (P_DateFin IS NULL OR P_DateFin < '1000-01-01')
  AND IFNULL(P_EstRattrapage, 0) <> 4
  AND CHAR_LENGTH(P_Description) >= 80
  AND P_Surface > 0
  AND TRIM(P_Cp) = @cp
  AND TRIM(P_AdresseNum) = @num
  AND TRIM(P_AdresseRue) = @rue";

	internal const string SelectAnchorSql = @"
SELECT P_PropertyId, IFNULL(P_DoublonPropertyId, ''), IFNULL(P_Cp, ''), IFNULL(P_AdresseNum, ''),
       IFNULL(P_AdresseRue, ''), P_Surface, MD5(P_Description), IFNULL(P_TypeTransaction, '')
FROM property
WHERE P_PropertyId = @id
  AND P_State = 1
  AND (P_DateFin IS NULL OR P_DateFin < '1000-01-01')
  AND IFNULL(P_EstRattrapage, 0) <> 4";

	internal const string LinkSql = @"
UPDATE property
SET P_DoublonPropertyId = @master
WHERE P_PropertyId = @id
  AND P_State = 1
  AND (P_DateFin IS NULL OR P_DateFin < '1000-01-01')
  AND IFNULL(P_EstRattrapage, 0) <> 4
  AND (P_DoublonPropertyId IS NULL OR P_DoublonPropertyId = '')";

	internal sealed record Row(
		string Id,
		string ParentId,
		string Cp,
		string Num,
		string Rue,
		double Surface,
		string TextKey,
		string Transaction);

	internal readonly record struct Link(string Id, string MasterId);

	/// <summary>
	/// Fiches ouvertes sans parent, à relier au maître d’un groupe déjà constitué
	/// (même adresse, même texte, surface à 1 m², même transaction).
	/// </summary>
	internal static List<Link> TwinsToLink(IEnumerable<Row> rows, IReadOnlySet<string> rejectedPairKeys)
	{
		List<Row> list = new List<Row>();
		HashSet<string> pointed = new HashSet<string>(StringComparer.Ordinal);
		if (rows != null)
		{
			foreach (Row row in rows)
			{
				if (row == null || string.IsNullOrWhiteSpace(row.Id) || string.IsNullOrWhiteSpace(row.TextKey))
				{
					continue;
				}
				if (!(row.Surface > 0) || string.IsNullOrEmpty(AddressKey(row.Cp, row.Num, row.Rue)))
				{
					continue;
				}
				list.Add(row);
				string parent = row.ParentId?.Trim();
				if (!string.IsNullOrEmpty(parent))
				{
					pointed.Add(parent);
				}
			}
		}

		bool InGroup(Row row)
		{
			string parent = row.ParentId?.Trim();
			return !string.IsNullOrEmpty(parent) || pointed.Contains(row.Id.Trim());
		}

		string MasterOf(Row row)
		{
			string parent = row.ParentId?.Trim();
			return string.IsNullOrEmpty(parent) ? row.Id.Trim() : parent;
		}

		bool Rejected(string left, string right)
		{
			if (rejectedPairKeys == null || rejectedPairKeys.Count == 0)
			{
				return false;
			}
			string key = DoublonReviewLogic.CanonicalPairKey(left, right);
			return !string.IsNullOrEmpty(key) && rejectedPairKeys.Contains(key);
		}

		Dictionary<string, List<Row>> buckets = new Dictionary<string, List<Row>>(StringComparer.Ordinal);
		foreach (Row row in list)
		{
			string bucket = AddressKey(row.Cp, row.Num, row.Rue)
				+ "|" + (row.Transaction ?? "").Trim().ToUpperInvariant()
				+ "|" + row.TextKey.Trim();
			if (!buckets.TryGetValue(bucket, out List<Row> members))
			{
				members = new List<Row>();
				buckets[bucket] = members;
			}
			members.Add(row);
		}

		List<Link> links = new List<Link>();
		foreach (List<Row> members in buckets.Values)
		{
			List<Row> grouped = new List<Row>();
			List<Row> orphans = new List<Row>();
			foreach (Row row in members)
			{
				if (InGroup(row))
				{
					grouped.Add(row);
				}
				else
				{
					orphans.Add(row);
				}
			}
			if (grouped.Count == 0 || orphans.Count == 0)
			{
				continue;
			}

			Dictionary<string, List<Row>> byMaster = new Dictionary<string, List<Row>>(StringComparer.Ordinal);
			foreach (Row row in grouped)
			{
				string master = MasterOf(row);
				if (!byMaster.TryGetValue(master, out List<Row> ofMaster))
				{
					ofMaster = new List<Row>();
					byMaster[master] = ofMaster;
				}
				ofMaster.Add(row);
			}

			foreach (Row orphan in orphans)
			{
				List<string> candidates = new List<string>();
				foreach (KeyValuePair<string, List<Row>> pair in byMaster)
				{
					bool close = false;
					bool blocked = Rejected(orphan.Id, pair.Key);
					foreach (Row member in pair.Value)
					{
						if (Math.Abs(member.Surface - orphan.Surface) <= SurfaceWindowMeters + 0.001)
						{
							close = true;
						}
						if (Rejected(orphan.Id, member.Id))
						{
							blocked = true;
						}
					}
					if (close && !blocked && !string.Equals(pair.Key, orphan.Id.Trim(), StringComparison.Ordinal))
					{
						candidates.Add(pair.Key);
					}
				}
				if (candidates.Count == 0)
				{
					continue;
				}
				candidates.Sort(StringComparer.Ordinal);
				links.Add(new Link(orphan.Id.Trim(), candidates[0]));
			}
		}

		links.Sort((Link a, Link b) => string.CompareOrdinal(a.Id, b.Id));
		return links;
	}

	internal static string AddressKey(string cp, string num, string rue)
	{
		string post = Digits(cp);
		string number = Fold(num);
		string street = Fold(rue);
		if (post.Length != 5 || street.Length < 2 || number.Length == 0 || !number.Any(char.IsDigit))
		{
			return "";
		}
		return post + "|" + number + "|" + street;
	}

	/// <summary>
	/// Relie les republications ouvertes de toute la base. -1 si le volume dépasse le plafond.
	/// </summary>
	internal static int Repair(MySqlConnection conn)
	{
		if (conn == null)
		{
			return 0;
		}
		if (conn.State != System.Data.ConnectionState.Open)
		{
			conn.Open();
		}
		List<Row> rows = Load(conn, null, SelectOpenSql, null);
		HashSet<string> rejected = LoadRejected(conn, null);
		List<Link> links = TwinsToLink(rows, rejected);
		if (links.Count > MaxLinksPerRun)
		{
			return -1;
		}
		return Apply(conn, null, links);
	}

	/// <summary>
	/// Relie les republications de la même adresse qu’une fiche qui vient d’être confirmée ou importée.
	/// </summary>
	internal static int LinkAround(MySqlConnection conn, MySqlTransaction tx, string propertyId)
	{
		if (conn == null || string.IsNullOrWhiteSpace(propertyId))
		{
			return 0;
		}
		Row anchor = Load(conn, tx, SelectAnchorSql, command =>
		{
			command.Parameters.AddWithValue("@id", propertyId.Trim());
		}).FirstOrDefault();
		if (anchor == null || string.IsNullOrEmpty(AddressKey(anchor.Cp, anchor.Num, anchor.Rue)))
		{
			return 0;
		}
		List<Row> cohort = Load(conn, tx, SelectCohortSql, command =>
		{
			command.Parameters.AddWithValue("@cp", (anchor.Cp ?? "").Trim());
			command.Parameters.AddWithValue("@num", (anchor.Num ?? "").Trim());
			command.Parameters.AddWithValue("@rue", (anchor.Rue ?? "").Trim());
		});
		HashSet<string> rejected = LoadRejected(conn, tx);
		List<Link> links = TwinsToLink(cohort, rejected);
		if (links.Count > MaxLinksPerRun)
		{
			return -1;
		}
		return Apply(conn, tx, links);
	}

	private static List<Row> Load(MySqlConnection conn, MySqlTransaction tx, string sql, Action<MySqlCommand> bind)
	{
		List<Row> rows = new List<Row>();
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.Transaction = tx;
		cmd.CommandTimeout = 120;
		cmd.CommandText = sql;
		bind?.Invoke(cmd);
		using MySqlDataReader reader = cmd.ExecuteReader();
		while (reader.Read())
		{
			string id = reader.IsDBNull(0) ? "" : reader.GetString(0);
			if (string.IsNullOrWhiteSpace(id))
			{
				continue;
			}
			double surface = 0;
			if (!reader.IsDBNull(5))
			{
				surface = Convert.ToDouble(reader.GetValue(5), CultureInfo.InvariantCulture);
			}
			rows.Add(new Row(
				id.Trim(),
				reader.IsDBNull(1) ? "" : reader.GetString(1),
				reader.IsDBNull(2) ? "" : reader.GetString(2),
				reader.IsDBNull(3) ? "" : reader.GetString(3),
				reader.IsDBNull(4) ? "" : reader.GetString(4),
				surface,
				reader.IsDBNull(6) ? "" : reader.GetString(6),
				reader.IsDBNull(7) ? "" : reader.GetString(7)));
		}
		return rows;
	}

	private static HashSet<string> LoadRejected(MySqlConnection conn, MySqlTransaction tx)
	{
		HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
		try
		{
			using MySqlCommand cmd = conn.CreateCommand();
			cmd.Transaction = tx;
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

	private static int Apply(MySqlConnection conn, MySqlTransaction tx, IReadOnlyList<Link> links)
	{
		if (links == null || links.Count == 0)
		{
			return 0;
		}
		int updated = 0;
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.Transaction = tx;
		cmd.CommandText = LinkSql;
		MySqlParameter pMaster = cmd.Parameters.Add("@master", MySqlDbType.VarChar, 40);
		MySqlParameter pId = cmd.Parameters.Add("@id", MySqlDbType.VarChar, 40);
		foreach (Link link in links)
		{
			pMaster.Value = link.MasterId;
			pId.Value = link.Id;
			updated += cmd.ExecuteNonQuery();
		}
		return updated;
	}

	private static string Digits(string raw)
	{
		if (string.IsNullOrEmpty(raw))
		{
			return "";
		}
		StringBuilder sb = new StringBuilder();
		foreach (char c in raw)
		{
			if (char.IsDigit(c))
			{
				sb.Append(c);
			}
		}
		return sb.ToString();
	}

	private static string Fold(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return "";
		}
		string form = raw.Trim().Normalize(NormalizationForm.FormD);
		StringBuilder sb = new StringBuilder();
		foreach (char c in form)
		{
			UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
			if (category == UnicodeCategory.NonSpacingMark)
			{
				continue;
			}
			if (char.IsLetterOrDigit(c))
			{
				sb.Append(char.ToLowerInvariant(c));
			}
		}
		return sb.ToString();
	}
}
