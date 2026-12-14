using System;
using ApiPerleRare.Models;

namespace ApiPerleRare.Application.Contacts;

/// <summary>
/// Même périmètre que la liste et la recherche : avec le filtre actif,
/// la fiche n'est lisible que si le login est apporteur, négociateur ou conseiller.
/// </summary>
public static class ContactReadAccess
{
	public static bool Allows(bool applyFilter, string userLogin, ContactsRecherche contact)
	{
		if (contact == null)
		{
			return false;
		}
		return Allows(
			applyFilter,
			userLogin,
			contact.CApporteur,
			contact.C2emeApporteur,
			contact.CNegociateur,
			contact.C2emeNegociateur,
			contact.CNomFamilleConseiller,
			contact.C2emeConseiller);
	}

	public static bool Allows(
		bool applyFilter,
		string userLogin,
		string apporteur,
		string secondApporteur,
		string negociateur,
		string secondNegociateur,
		string conseiller,
		string secondConseiller)
	{
		if (!applyFilter)
		{
			return true;
		}
		if (string.IsNullOrEmpty(userLogin))
		{
			return false;
		}
		return Matches(apporteur, userLogin)
			|| Matches(secondApporteur, userLogin)
			|| Matches(negociateur, userLogin)
			|| Matches(secondNegociateur, userLogin)
			|| Matches(conseiller, userLogin)
			|| Matches(secondConseiller, userLogin);
	}

	private static bool Matches(string field, string login)
	{
		return !string.IsNullOrEmpty(field)
			&& string.Equals(field, login, StringComparison.OrdinalIgnoreCase);
	}
}
