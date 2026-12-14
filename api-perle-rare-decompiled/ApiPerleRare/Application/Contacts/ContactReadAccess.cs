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

	/// <summary>
	/// Événement sans contact, ou filtre coupé : pas une fiche étrangère.
	/// Un contact renseigné suit <see cref="Allows(bool, string, ContactsRecherche)"/>.
	/// </summary>
	public static bool AllowsLinkedContact(bool applyFilter, string userLogin, uint? contactId, ContactsRecherche contact)
	{
		if (!applyFilter)
		{
			return true;
		}
		if (contactId == null || contactId.Value == 0)
		{
			return true;
		}
		return Allows(true, userLogin, contact);
	}

	/// <summary>Tâche : sans contact, seul l'assignataire ; avec contact, les six rôles.</summary>
	public static bool AllowsTask(bool applyFilter, string userLogin, uint contactId, string assignee, ContactsRecherche contact)
	{
		if (!applyFilter)
		{
			return true;
		}
		if (contactId == 0)
		{
			return !string.IsNullOrEmpty(userLogin)
				&& string.Equals(assignee, userLogin, StringComparison.OrdinalIgnoreCase);
		}
		return Allows(true, userLogin, contact);
	}

	/// <summary>
	/// Mail : le catalogue partagé (State = 2, sans contact) est lisible par tous.
	/// Un autre mail sans contact reste à son auteur ou son envoyeur.
	/// Avec contact, les six rôles de la fiche.
	/// </summary>
	public static bool AllowsMail(bool applyFilter, string userLogin, int userId, uint? refContact, uint? createdBy, uint? sender, ContactsRecherche contact, uint? state = null)
	{
		if (!applyFilter)
		{
			return true;
		}
		if (refContact == null || refContact.Value == 0)
		{
			if (state == 2)
			{
				return true;
			}
			if (userId <= 0)
			{
				return false;
			}
			uint me = (uint)userId;
			return createdBy == me || sender == me;
		}
		return Allows(true, userLogin, contact);
	}

	private static bool Matches(string field, string login)
	{
		return !string.IsNullOrEmpty(field)
			&& string.Equals(field, login, StringComparison.OrdinalIgnoreCase);
	}
}
