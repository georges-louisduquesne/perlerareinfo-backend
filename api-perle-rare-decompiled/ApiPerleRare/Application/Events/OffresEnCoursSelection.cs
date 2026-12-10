using System;
using System.Collections.Generic;
using System.Linq;

namespace ApiPerleRare.Application.Events;

/// <summary>
/// Offres encore affichées à l'accueil. Le tri se fait sur les dernières dates par type,
/// pas en relisant toute la fiche contact.
/// </summary>
internal static class OffresEnCoursSelection
{
	internal const string Offre = "OFFRE";

	internal const string Acceptee = "OFFRE ACCEPTEE";

	internal const string Refus = "OFFRE REFUSEE";

	internal static readonly string[] OfferTypes = { Offre, Refus, Acceptee };

	/// <summary>Au-delà, la liste d'identifiants redevient plus lourde que la jointure.</summary>
	internal const int MaxContactIdFilter = 400;

	internal const string ActiveClientCacheKey = "OffresEnCours.ClientActifIds";

	/// <summary>
	/// Les identifiants de clients actifs changent peu. Les offres elles-mêmes ne sont pas mises en cache.
	/// </summary>
	internal static readonly TimeSpan ActiveClientTtl = TimeSpan.FromSeconds(60);

	internal const string ActiveClientSql = "SELECT C_RefContact FROM contacts_recherche WHERE C_Statut='CLIENT ACTIF'";

	internal readonly record struct Slice(string Type, uint Bien, uint Contact, uint Conseiller, int MaxId, DateTime LastDate);

	internal static bool FilterByContactIds(int count)
	{
		return count > 0 && count <= MaxContactIdFilter;
	}

	internal static string QuoteType(string type)
	{
		return "'" + (type ?? "").Replace("'", "''") + "'";
	}

	/// <summary>
	/// Agrège les événements des clients déjà connus, sans joindre la fiche contact (ligne large).
	/// Les identifiants sont des entiers lus en base : les écrire en clair garde le plan mesuré
	/// (intersection d'index), que des paramètres feraient rater.
	/// </summary>
	internal static string AggregateSql(IReadOnlyList<string> types, IReadOnlyList<uint> contactIds, uint conseiller)
	{
		if (types == null || types.Count == 0)
		{
			throw new ArgumentException("Au moins un type d'événement est requis.", nameof(types));
		}
		if (contactIds == null || !FilterByContactIds(contactIds.Count))
		{
			throw new ArgumentOutOfRangeException(nameof(contactIds));
		}
		string inTypes = string.Join(", ", types.Select(QuoteType));
		string contacts = string.Join(", ", contactIds);
		string conseillerSql = conseiller != 0 ? " AND E_RefConseiller=" + conseiller : "";
		return "SELECT E_TypeEvenement, E_RefBien, E_RefContact, MAX(E_Date) AS Lastdate, MAX(E_RefEvenement) AS MaxId, E_RefConseiller\n"
			+ "FROM evenements\n"
			+ "WHERE E_TypeEvenement IN (" + inTypes + ") AND E_Statut=1 AND E_RefBien IS NOT NULL\n"
			+ "AND E_RefContact IN (" + contacts + ")" + conseillerSql + "\n"
			+ "GROUP BY E_TypeEvenement, E_RefBien, E_RefContact, E_RefConseiller";
	}

	internal static int[] GoodEventIds(IReadOnlyList<Slice> rows, DateTime today)
	{
		var groups = new Dictionary<(uint Bien, uint Contact, uint Conseiller), List<Slice>>();
		var order = new List<(uint Bien, uint Contact, uint Conseiller)>();
		if (rows != null)
		{
			foreach (Slice row in rows)
			{
				(uint, uint, uint) key = (row.Bien, row.Contact, row.Conseiller);
				if (!groups.TryGetValue(key, out List<Slice> list))
				{
					list = new List<Slice>();
					groups[key] = list;
					order.Add(key);
				}
				list.Add(row);
			}
		}
		var ids = new List<int>();
		foreach ((uint Bien, uint Contact, uint Conseiller) key in order)
		{
			int? id = Pick(groups[key], today);
			if (id.HasValue)
			{
				ids.Add(id.Value);
			}
		}
		return ids.ToArray();
	}

	/// <summary>
	/// Même règle qu'avant : l'offre la plus récente l'emporte, l'acceptée seulement sans suite agence,
	/// le refus seulement s'il tombe exactement aujourd'hui (minuit, pas une heure dans la journée).
	/// </summary>
	internal static int? Pick(IReadOnlyList<Slice> rows, DateTime today)
	{
		Slice? offre = null;
		Slice? acceptee = null;
		Slice? refus = null;
		bool hasAgence = false;
		if (rows != null)
		{
			foreach (Slice row in rows)
			{
				if (row.Type == Offre)
				{
					offre = row;
				}
				else if (row.Type == Acceptee)
				{
					acceptee = row;
				}
				else if (row.Type == Refus)
				{
					refus = row;
				}
				else
				{
					hasAgence = true;
				}
			}
		}
		if (offre.HasValue && (!refus.HasValue || refus.Value.LastDate < offre.Value.LastDate) && (!acceptee.HasValue || acceptee.Value.LastDate < offre.Value.LastDate))
		{
			return offre.Value.MaxId;
		}
		if (acceptee.HasValue && (!refus.HasValue || refus.Value.LastDate < acceptee.Value.LastDate) && !hasAgence)
		{
			return acceptee.Value.MaxId;
		}
		if (refus.HasValue && refus.Value.LastDate == today)
		{
			return refus.Value.MaxId;
		}
		return null;
	}
}
