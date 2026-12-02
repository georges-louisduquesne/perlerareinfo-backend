using System;
using System.Collections.Generic;
using MySqlConnector;

namespace ApiPerleRare.Application.Doublons;

/// <summary>
/// Un bien regroupé (<c>P_DoublonPropertyId</c>) qui a une fin de publication ferme
/// les autres biens encore publiés du même groupe, à la date de fin la plus ancienne.
/// </summary>
internal static class DoublonPublicationEnd
{
	internal const string PropagateOpenSiblingsSql = @"
UPDATE property s
INNER JOIN (
  SELECT COALESCE(NULLIF(c.P_DoublonPropertyId, ''), c.P_PropertyId) AS grp,
         MIN(c.P_DateFin) AS dateFin
  FROM property c
  WHERE c.P_DateFin IS NOT NULL
    AND c.P_DateFin >= '1000-01-01'
    AND (
      (c.P_DoublonPropertyId IS NOT NULL AND c.P_DoublonPropertyId <> '')
      OR EXISTS (
        SELECT 1 FROM property ch
        WHERE ch.P_DoublonPropertyId = c.P_PropertyId
      )
    )
  GROUP BY COALESCE(NULLIF(c.P_DoublonPropertyId, ''), c.P_PropertyId)
) g ON COALESCE(NULLIF(s.P_DoublonPropertyId, ''), s.P_PropertyId) = g.grp
SET s.P_State = 0,
    s.P_DateFin = g.dateFin
WHERE s.P_State = 1
  AND (s.P_DateFin IS NULL OR s.P_DateFin < '1000-01-01')
  AND IFNULL(s.P_EstRattrapage, 0) <> 4";

	internal const string SelectSiblingEndSql = @"
SELECT MIN(P_DateFin)
FROM property
WHERE P_DateFin IS NOT NULL
  AND P_DateFin >= '1000-01-01'
  AND P_PropertyId <> @id
  AND (P_PropertyId = @key OR P_DoublonPropertyId = @key)";

	internal sealed record Member(string Id, string ParentId, bool Open, DateTime? End);

	internal static DateTime? ValidEnd(DateTime? value)
	{
		if (!value.HasValue || value.Value.Year < 1000)
		{
			return null;
		}
		return value;
	}

	internal static DateTime? EarliestEnd(DateTime? left, DateTime? right)
	{
		DateTime? a = ValidEnd(left);
		DateTime? b = ValidEnd(right);
		if (!a.HasValue)
		{
			return b;
		}
		if (!b.HasValue)
		{
			return a;
		}
		return a.Value <= b.Value ? a : b;
	}

	internal static string GroupKey(string propertyId, string doublonPropertyId)
	{
		string parent = doublonPropertyId?.Trim();
		if (!string.IsNullOrEmpty(parent))
		{
			return parent;
		}
		return propertyId?.Trim() ?? "";
	}

	/// <summary>
	/// Biens encore ouverts dont un autre membre du même groupe a déjà une fin de publication.
	/// Un bien seul (personne ne pointe vers lui et il ne pointe vers personne) n'est pas concerné.
	/// </summary>
	internal static List<(string Id, DateTime End)> OpenMembersToClose(IEnumerable<Member> rows)
	{
		List<Member> list = new List<Member>();
		HashSet<string> parents = new HashSet<string>(StringComparer.Ordinal);
		if (rows != null)
		{
			foreach (Member row in rows)
			{
				if (row == null || string.IsNullOrWhiteSpace(row.Id))
				{
					continue;
				}
				list.Add(row);
				string parent = row.ParentId?.Trim();
				if (!string.IsNullOrEmpty(parent))
				{
					parents.Add(parent);
				}
			}
		}

		Dictionary<string, DateTime> endByGroup = new Dictionary<string, DateTime>(StringComparer.Ordinal);
		foreach (Member row in list)
		{
			if (!parents.Contains(GroupKey(row.Id, row.ParentId)) && string.IsNullOrWhiteSpace(row.ParentId))
			{
				continue;
			}
			DateTime? end = ValidEnd(row.End);
			if (!end.HasValue)
			{
				continue;
			}
			string key = GroupKey(row.Id, row.ParentId);
			if (!endByGroup.TryGetValue(key, out DateTime current) || end.Value < current)
			{
				endByGroup[key] = end.Value;
			}
		}

		List<(string Id, DateTime End)> result = new List<(string, DateTime)>();
		foreach (Member row in list)
		{
			if (!row.Open)
			{
				continue;
			}
			string key = GroupKey(row.Id, row.ParentId);
			if (!endByGroup.TryGetValue(key, out DateTime end))
			{
				continue;
			}
			if (!parents.Contains(key))
			{
				continue;
			}
			result.Add((row.Id.Trim(), end));
		}
		result.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
		return result;
	}

	internal static int Propagate(MySqlConnection conn)
	{
		if (conn.State != System.Data.ConnectionState.Open)
		{
			conn.Open();
		}
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.CommandTimeout = 60;
		cmd.CommandText = PropagateOpenSiblingsSql;
		return cmd.ExecuteNonQuery();
	}

	internal static DateTime? ReadSiblingEnd(MySqlConnection conn, string propertyId, string doublonPropertyId)
	{
		if (conn == null || string.IsNullOrWhiteSpace(propertyId))
		{
			return null;
		}
		if (conn.State != System.Data.ConnectionState.Open)
		{
			conn.Open();
		}
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.CommandText = SelectSiblingEndSql;
		cmd.Parameters.AddWithValue("@id", propertyId.Trim());
		cmd.Parameters.AddWithValue("@key", GroupKey(propertyId, doublonPropertyId));
		object value = cmd.ExecuteScalar();
		if (value == null || value == DBNull.Value)
		{
			return null;
		}
		return ValidEnd(Convert.ToDateTime(value));
	}
}
