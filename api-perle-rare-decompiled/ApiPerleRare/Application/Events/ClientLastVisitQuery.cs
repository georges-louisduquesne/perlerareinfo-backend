using System;
using System.Collections.Generic;
using System.Linq;
using ApiPerleRare.Application.Catalog;
using ApiPerleRare.Models;

namespace ApiPerleRare.Application.Events;

/// <summary>
/// Accueil « dernières visites » : la page demande <c>orderby=eDate desc&amp;take=10</c>
/// et ignore <c>total</c> (elle affiche <c>items.length</c>).
/// L'index (E_TypeEvenement, E_Statut, E_Date) ne sert que si le ORDER BY / LIMIT
/// ne joint pas encore les contacts : le join force un filesort de l'historique.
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
	/// Fenêtre lue d'un coup sur l'index, avant de filtrer le statut du contact.
	/// 4 fois la page : les visites récentes sont presque toutes CLIENT ACTIF / MORT.
	/// </summary>
	public static int CandidateWindow(int take)
	{
		if (take <= 0)
		{
			return 0;
		}
		int window = take * 4;
		return window < 40 ? 40 : window;
	}

	/// <summary>Plafond par type. Au-delà, la page affiche ce qui a déjà matché.</summary>
	public static int MaxCandidatesPerType(int take)
	{
		int window = CandidateWindow(take);
		if (window <= 0)
		{
			return 0;
		}
		return window * 8;
	}

	/// <summary>
	/// Même règle que le filtre historique : client actif ou mort, et négociateur
	/// seulement quand l'accueil est filtré. La comparaison de login suit la
	/// collation MariaDB (insensible à la casse).
	/// </summary>
	public static bool AcceptsHomeContact(
		string statut,
		bool applyNegociateurFilter,
		string userLogin,
		string negociateur,
		string negociateur2,
		string conseiller,
		string conseiller2,
		string apporteur,
		string apporteur2)
	{
		if (statut != "CLIENT ACTIF" && statut != "CLIENT MORT")
		{
			return false;
		}
		if (!applyNegociateurFilter || string.IsNullOrEmpty(userLogin))
		{
			return true;
		}
		return SameLogin(negociateur, userLogin)
			|| SameLogin(negociateur2, userLogin)
			|| SameLogin(conseiller, userLogin)
			|| SameLogin(conseiller2, userLogin)
			|| SameLogin(apporteur, userLogin)
			|| SameLogin(apporteur2, userLogin);
	}

	/// <summary>
	/// Les 10 dates les plus récentes sont dans l'union des 10 plus récentes de chaque type.
	/// <paramref name="datedActive"/> ne doit joindre ni le contact ni le bien :
	/// égalité type + statut, puis E_Date desc, pour que l'index s'arrête au LIMIT.
	/// </summary>
	public static IQueryable<Evenements> TopOfType(IQueryable<Evenements> datedActive, string typeEvenement, int take, int skip = 0)
	{
		IQueryable<Evenements> query = datedActive
			.Where((Evenements e) => e.ETypeEvenement == typeEvenement)
			.OrderByDescending((Evenements e) => e.EDate);
		if (skip > 0)
		{
			query = query.Skip(skip);
		}
		return query.Take(take);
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

	private static bool SameLogin(string role, string userLogin)
	{
		return !string.IsNullOrEmpty(role)
			&& string.Equals(role, userLogin, StringComparison.OrdinalIgnoreCase);
	}
}
