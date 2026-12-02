using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ApiPerleRare.Application.Doublons;

/// <summary>
/// File Admin des biens publiés encore seuls, regroupés par code postal + prix à l'euro
/// + surface dans un écart d'1 m². Seuls les groupes d'au moins 3 biens sont proposés,
/// du plus grand nombre de paires au plus petit.
/// </summary>
internal static class DoublonCandidateLogic
{
	internal const string EnvVar = "PR_DOUBLON_CANDIDATS";

	internal const string CursorParam = "DoublonCandidatSlot";

	internal const string TaskLogName = "DoublonCandidats";

	internal const string ReviewReason = "candidat-groupe";

	internal const int MinGroupSize = 3;

	internal const double SurfaceWindowMeters = 1.0;

	internal const int MorningHourParis = 8;

	internal const int EveningHourParis = 18;

	internal const string SelectEligibleSql = @"
SELECT p.P_PropertyId, p.P_Cp, p.P_Prix, p.P_Surface, p.P_DateDebut, p.P_DateCreation
FROM property p
WHERE p.P_State = 1
  AND (p.P_DateFin IS NULL OR p.P_DateFin < '1000-01-01')
  AND IFNULL(p.P_EstRattrapage, 0) <> 4
  AND (p.P_DoublonPropertyId IS NULL OR p.P_DoublonPropertyId = '')
  AND p.P_Prix > 0 AND p.P_Surface > 0
  AND p.P_Cp IS NOT NULL AND p.P_Cp <> ''
  AND NOT EXISTS (
    SELECT 1 FROM property c
    WHERE c.P_DoublonPropertyId = p.P_PropertyId
      AND c.P_State = 1
      AND (c.P_DateFin IS NULL OR c.P_DateFin < '1000-01-01')
      AND IFNULL(c.P_EstRattrapage, 0) <> 4
  )";

	internal sealed record Listing(
		string PropertyId,
		string Cp,
		double Prix,
		double Surface,
		DateTime? DateDebut,
		DateTime? DateCreation);

	internal sealed record CandidateGroup(
		string GroupKey,
		IReadOnlyList<string> PropertyIds,
		int PairCount,
		string Cp,
		int Prix,
		double SurfaceMin,
		double SurfaceMax);

	internal static bool Enabled(string value)
	{
		return string.Equals(value?.Trim(), "on", StringComparison.OrdinalIgnoreCase);
	}

	internal static int PairCountOf(int memberCount)
	{
		return memberCount < 2 ? 0 : memberCount * (memberCount - 1) / 2;
	}

	/// <summary>Créneau du jour de Paris : matin dès 8 h, soir dès 18 h. Null avant 8 h.</summary>
	internal static int? SlotKey(DateTime paris)
	{
		if (paris.Hour < MorningHourParis)
		{
			return null;
		}
		int half = paris.Hour >= EveningHourParis ? 1 : 0;
		return (paris.Year * 10000 + paris.Month * 100 + paris.Day) * 10 + half;
	}

	/// <summary>
	/// Réalimente au changement de créneau. Avant 8 h, une file jamais construite est construite une fois
	/// et conservée jusqu'au créneau du matin.
	/// </summary>
	internal static bool ShouldRebuild(int? lastSlot, DateTime paris)
	{
		int? slot = SlotKey(paris);
		if (!slot.HasValue)
		{
			return !lastSlot.HasValue;
		}
		return lastSlot != slot;
	}

	internal static int CursorAfterBuild(DateTime paris)
	{
		int? slot = SlotKey(paris);
		if (slot.HasValue)
		{
			return slot.Value;
		}
		DateTime yesterday = paris.Date.AddDays(-1);
		return (yesterday.Year * 10000 + yesterday.Month * 100 + yesterday.Day) * 10 + 1;
	}

	internal static string GroupKeyFor(IEnumerable<string> propertyIds)
	{
		string joined = string.Join("|", (propertyIds ?? Array.Empty<string>())
			.Select((string id) => id?.Trim())
			.Where((string id) => !string.IsNullOrEmpty(id))
			.OrderBy((string id) => id, StringComparer.Ordinal));
		if (joined.Length == 0)
		{
			return string.Empty;
		}
		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(joined));
		return Convert.ToHexString(hash).ToLowerInvariant();
	}

	internal static List<CandidateGroup> BuildGroups(
		IEnumerable<Listing> listings,
		IReadOnlySet<string> rejectedPairKeys)
	{
		Dictionary<string, List<Listing>> buckets = new Dictionary<string, List<Listing>>(StringComparer.Ordinal);
		foreach (Listing item in listings ?? Array.Empty<Listing>())
		{
			if (item == null || string.IsNullOrWhiteSpace(item.PropertyId))
			{
				continue;
			}
			string cp = item.Cp?.Trim();
			if (string.IsNullOrEmpty(cp) || item.Prix <= 0 || item.Surface <= 0)
			{
				continue;
			}
			string bucket = cp + "|" + Math.Round(item.Prix).ToString(CultureInfo.InvariantCulture);
			if (!buckets.TryGetValue(bucket, out List<Listing> list))
			{
				list = new List<Listing>();
				buckets[bucket] = list;
			}
			list.Add(item);
		}

		List<CandidateGroup> groups = new List<CandidateGroup>();
		foreach (List<Listing> list in buckets.Values)
		{
			list.Sort(CompareSurfaceThenId);
			int i = 0;
			while (i < list.Count)
			{
				double origin = list[i].Surface;
				int j = i + 1;
				while (j < list.Count && list[j].Surface - origin <= SurfaceWindowMeters + 0.001)
				{
					j++;
				}
				AddWindow(list, i, j, rejectedPairKeys, groups);
				i = j;
			}
		}

		groups.Sort((CandidateGroup a, CandidateGroup b) =>
		{
			int cmp = b.PairCount.CompareTo(a.PairCount);
			if (cmp != 0)
			{
				return cmp;
			}
			cmp = string.CompareOrdinal(a.Cp, b.Cp);
			if (cmp != 0)
			{
				return cmp;
			}
			cmp = a.Prix.CompareTo(b.Prix);
			return cmp != 0 ? cmp : string.CompareOrdinal(a.GroupKey, b.GroupKey);
		});
		return groups;
	}

	private static void AddWindow(
		List<Listing> list,
		int start,
		int end,
		IReadOnlySet<string> rejectedPairKeys,
		List<CandidateGroup> groups)
	{
		int n = end - start;
		if (n < MinGroupSize)
		{
			return;
		}

		int[] parent = new int[n];
		for (int i = 0; i < n; i++)
		{
			parent[i] = i;
		}

		for (int a = 0; a < n; a++)
		{
			for (int b = a + 1; b < n; b++)
			{
				string pair = DoublonReviewLogic.CanonicalPairKey(list[start + a].PropertyId, list[start + b].PropertyId);
				if (string.IsNullOrEmpty(pair) || (rejectedPairKeys != null && rejectedPairKeys.Contains(pair)))
				{
					continue;
				}
				Union(parent, a, b);
			}
		}

		Dictionary<int, List<Listing>> components = new Dictionary<int, List<Listing>>();
		for (int i = 0; i < n; i++)
		{
			int root = Find(parent, i);
			if (!components.TryGetValue(root, out List<Listing> members))
			{
				members = new List<Listing>();
				components[root] = members;
			}
			members.Add(list[start + i]);
		}

		foreach (List<Listing> members in components.Values)
		{
			if (members.Count >= MinGroupSize)
			{
				groups.Add(ToGroup(members));
			}
		}
	}

	private static CandidateGroup ToGroup(List<Listing> members)
	{
		members.Sort(CompareMaster);
		string master = members[0].PropertyId.Trim();
		List<string> ordered = new List<string> { master };
		ordered.AddRange(members.Skip(1).Select((Listing m) => m.PropertyId.Trim()).OrderBy((string id) => id, StringComparer.Ordinal));
		double min = members.Min((Listing m) => m.Surface);
		double max = members.Max((Listing m) => m.Surface);
		return new CandidateGroup(
			GroupKeyFor(ordered),
			ordered,
			PairCountOf(ordered.Count),
			members[0].Cp.Trim(),
			(int)Math.Round(members[0].Prix),
			min,
			max);
	}

	private static int CompareSurfaceThenId(Listing a, Listing b)
	{
		int cmp = a.Surface.CompareTo(b.Surface);
		return cmp != 0 ? cmp : string.CompareOrdinal(a.PropertyId, b.PropertyId);
	}

	private static int CompareMaster(Listing a, Listing b)
	{
		int cmp = CompareNullableValidDate(a.DateDebut, b.DateDebut);
		if (cmp != 0)
		{
			return cmp;
		}
		cmp = CompareNullableValidDate(a.DateCreation, b.DateCreation);
		if (cmp != 0)
		{
			return cmp;
		}
		return string.CompareOrdinal(a.PropertyId, b.PropertyId);
	}

	private static int CompareNullableValidDate(DateTime? a, DateTime? b)
	{
		bool aValid = a.HasValue && a.Value.Year >= 1000;
		bool bValid = b.HasValue && b.Value.Year >= 1000;
		if (aValid && bValid)
		{
			return DateTime.Compare(a.Value, b.Value);
		}
		if (aValid)
		{
			return -1;
		}
		if (bValid)
		{
			return 1;
		}
		return 0;
	}

	private static int Find(int[] parent, int x)
	{
		while (parent[x] != x)
		{
			parent[x] = parent[parent[x]];
			x = parent[x];
		}
		return x;
	}

	private static void Union(int[] parent, int a, int b)
	{
		int pa = Find(parent, a);
		int pb = Find(parent, b);
		if (pa != pb)
		{
			parent[pb] = pa;
		}
	}
}
