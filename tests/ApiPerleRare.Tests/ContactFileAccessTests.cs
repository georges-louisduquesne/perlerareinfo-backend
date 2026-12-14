using ApiPerleRare.Application.Files;
using Xunit;

namespace ApiPerleRare.Tests;

public class ContactFileAccessTests
{
	[Fact]
	public void Un_mandat_sans_proprietaire_ne_se_telecharge_pas()
	{
		string path = ContactFileAccess.Normalize("mandats/MD_WOLFE_v7c5f9op3j.pdf");
		Assert.True(ContactFileAccess.IsClientDossier(path));
		Assert.False(ContactFileAccess.Allows(path, true, anyOwner: false, everyOwnerReadable: false));
	}

	[Fact]
	public void Un_mandat_porte_par_un_contact_illisible_est_refuse()
	{
		string path = ContactFileAccess.Normalize("/Mandats/MD_WOLFE_v7c5f9op3j.pdf");
		Assert.True(ContactFileAccess.FieldStores("Mandat.pdf|/mandats/MD_WOLFE_v7c5f9op3j.pdf", path));
		Assert.False(ContactFileAccess.Allows(path, true, anyOwner: true, everyOwnerReadable: false));
	}

	[Fact]
	public void Un_fichier_hors_dossier_sans_lien_reste_telechargeable()
	{
		string path = ContactFileAccess.Normalize("cp_files/RSAC.pdf");
		Assert.False(ContactFileAccess.IsClientDossier(path));
		Assert.True(ContactFileAccess.Allows(path, true, anyOwner: false, everyOwnerReadable: false));
		Assert.True(ContactFileAccess.Allows(path, true, anyOwner: true, everyOwnerReadable: true));
		Assert.False(ContactFileAccess.Allows(path, true, anyOwner: true, everyOwnerReadable: false));
	}

	[Fact]
	public void Sans_filtre_le_fichier_est_telechargeable_et_un_chemin_vide_non()
	{
		Assert.True(ContactFileAccess.Allows("mandats/md_x.pdf", false, false, false));
		Assert.Equal("", ContactFileAccess.Normalize("../secret.pdf"));
		Assert.False(ContactFileAccess.Allows("", true, false, false));
	}
}
