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
}
