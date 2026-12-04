using System;

namespace ApiPerleRare.Application.Contacts;

/// <summary>
/// Cache court de l'accueil : plusieurs ouvertures dans la même minute ne refont pas le même calcul.
/// </summary>
internal static class AccueilListCache
{
	internal static readonly TimeSpan Ttl = TimeSpan.FromSeconds(20);

	internal static string ListKey(string login, bool applyFilter, string where, string orderby, int skip, int take, int withAnnonces, int withTaches)
	{
		return string.Join("|", "list", login ?? "", applyFilter ? "1" : "0", where ?? "", orderby ?? "", skip.ToString(), take.ToString(), withAnnonces.ToString(), withTaches.ToString());
	}

	internal static string AnnoncesKey(string login, bool applyFilter, string where)
	{
		return string.Join("|", "annonces", login ?? "", applyFilter ? "1" : "0", where ?? "");
	}
}
