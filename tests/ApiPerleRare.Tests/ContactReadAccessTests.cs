using ApiPerleRare.Application.Contacts;
using ApiPerleRare.Models;
using Xunit;

namespace ApiPerleRare.Tests;

public class ContactReadAccessTests
{
	[Fact]
	public void Un_conseiller_ne_lit_pas_la_fiche_d_un_autre()
	{
		Assert.False(ContactReadAccess.Allows(true, "CBLANCHARD", "AUTRE", null, "AUTRE", null, "AUTRE", null));
		Assert.False(ContactReadAccess.Allows(true, "CBLANCHARD", null));
	}

	[Fact]
	public void Un_conseiller_lit_la_fiche_ou_il_figure()
	{
		Assert.True(ContactReadAccess.Allows(true, "CBLANCHARD", "CBLANCHARD", null, null, null, null, null));
		Assert.True(ContactReadAccess.Allows(true, "CBLANCHARD", null, "cblanchard", null, null, null, null));
		Assert.True(ContactReadAccess.Allows(true, "CBLANCHARD", null, null, "CBLANCHARD", null, null, null));
		Assert.True(ContactReadAccess.Allows(true, "CBLANCHARD", null, null, null, "CBLANCHARD", null, null));
		Assert.True(ContactReadAccess.Allows(true, "CBLANCHARD", null, null, null, null, "CBLANCHARD", null));
		Assert.True(ContactReadAccess.Allows(true, "CBLANCHARD", null, null, null, null, null, "CBLANCHARD"));
	}

	[Fact]
	public void Sans_filtre_une_fiche_existante_est_lisible()
	{
		Assert.True(ContactReadAccess.Allows(false, "CBLANCHARD", "AUTRE", null, "AUTRE", null, "AUTRE", null));
		Assert.False(ContactReadAccess.Allows(false, "CBLANCHARD", (ContactsRecherche)null));
	}

	[Fact]
	public void Un_login_vide_ne_passe_pas_le_filtre()
	{
		Assert.False(ContactReadAccess.Allows(true, "", null, null, null, null, null, null));
		Assert.False(ContactReadAccess.Allows(true, null, "CBLANCHARD", null, null, null, null, null));
	}

	[Fact]
	public void Un_evenement_sans_contact_reste_visible_un_contact_hors_perimetre_non()
	{
		Assert.True(ContactReadAccess.AllowsLinkedContact(true, "CBLANCHARD", null, null));
		Assert.True(ContactReadAccess.AllowsLinkedContact(true, "CBLANCHARD", 0, null));
		Assert.False(ContactReadAccess.AllowsLinkedContact(true, "CBLANCHARD", 12, null));
		ContactsRecherche own = new ContactsRecherche { CNegociateur = "CBLANCHARD" };
		Assert.True(ContactReadAccess.AllowsLinkedContact(true, "CBLANCHARD", 12, own));
		Assert.True(ContactReadAccess.AllowsLinkedContact(false, "CBLANCHARD", 12, null));
	}

	[Fact]
	public void Une_tache_sans_contact_nest_visible_que_par_son_assignataire()
	{
		Assert.True(ContactReadAccess.AllowsTask(true, "CBLANCHARD", 0, "cblanchard", null));
		Assert.False(ContactReadAccess.AllowsTask(true, "CBLANCHARD", 0, "AUTRE", null));
		Assert.False(ContactReadAccess.AllowsTask(true, "CBLANCHARD", 12, "CBLANCHARD", null));
		Assert.True(ContactReadAccess.AllowsTask(false, "CBLANCHARD", 12, "AUTRE", null));
	}

	[Fact]
	public void Un_mail_sans_contact_reste_a_son_auteur()
	{
		Assert.True(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, null, 7, null, null));
		Assert.True(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, 0, null, 7, null));
		Assert.False(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, null, 8, 9, null));
		Assert.False(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, 12, 7, 7, null));
		ContactsRecherche own = new ContactsRecherche { CNomFamilleConseiller = "CBLANCHARD" };
		Assert.True(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, 12, 8, 9, own));
		Assert.True(ContactReadAccess.AllowsMail(false, "CBLANCHARD", 7, 12, 8, 9, null));
	}

	[Fact]
	public void Un_modele_partage_sans_contact_est_propose_a_tous_les_conseillers()
	{
		Assert.True(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, null, 0, 0, null, 2));
		Assert.True(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, 0, null, null, null, 2));
		Assert.True(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, null, 8, 9, null, 2));
		Assert.False(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, null, 0, 0, null, 6));
		Assert.False(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, null, 8, 9, null, 1));
		Assert.False(ContactReadAccess.AllowsMail(true, "CBLANCHARD", 7, 12, 0, 0, null, 2));
	}
}
