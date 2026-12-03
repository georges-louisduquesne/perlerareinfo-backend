using System;
using System.Collections.Generic;
using System.Linq;
using ApiPerleRare.Application.Catalog;
using ApiPerleRare.Models;

namespace ApiPerleRare.Application.Events;

/// <summary>
/// Accueil « dernières visites » : la page demande <c>orderby=eDate desc&amp;take=10</c>
/// et ignore <c>total</c> (elle affiche <c>items.length</c>).
/// Compter tout l'historique (~27k RV VISITE) relance le même parcours et domine le chargement.
/// </summary>
internal static class ClientLastVisitQuery
{
	public static bool SkipsFullHistoryCount(EntityQuery query)
	{
		if (query == null || query.Take <= 0 || query.Skip > 0)
		{
			return false;
		}
		if (!string.IsNullOrWhiteSpace(query.Where) || !string.IsNullOrWhiteSpace(query.Select))
		{
			return false;
		}
		return string.Equals((query.OrderBy ?? "").Trim(), "eDate desc", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Les 10 dates les plus récentes sont dans l'union des 10 plus récentes de chaque type.
	/// Une égalité par type permet à l'index (E_TypeEvenement, E_Statut, E_Date) de s'arrêter
	/// sans trier tout l'historique. Un <c>IN</c> sur les deux types force encore un filesort.
	/// </summary>
	public static IQueryable<Evenements> TopOfType(IQueryable<Evenements> filtered, string typeEvenement, int take)
	{
		return filtered
			.Where((Evenements e) => e.ETypeEvenement == typeEvenement)
			.OrderByDescending((Evenements e) => e.EDate)
			.Take(take);
	}

	public static int[] MergeTopIds(IEnumerable<(int Id, DateTime Date)> rows, int take)
	{
		if (take <= 0 || rows == null)
		{
			return Array.Empty<int>();
		}
		return rows
			.OrderByDescending((row) => row.Date)
			.ThenByDescending((row) => row.Id)
			.Take(take)
			.Select((row) => row.Id)
			.ToArray();
	}
}
