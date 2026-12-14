using ApiPerleRare.Application.Exchange;
using Xunit;

namespace ApiPerleRare.Tests;

public class AppointmentMailboxDeleteTests
{
	[Fact]
	public void Nettoyer_la_boite_du_connecte_laisse_le_rv_de_Laurence()
	{
		AppointmentMailboxDelete.Target target = AppointmentMailboxDelete.ForRequestedMailbox(0, 81, "AAMk-laurence-509312");
		Assert.Equal(0, target.MailboxId);
		Assert.Null(target.AppointmentId);
		Assert.False(target.ClearStoredAppointmentId);
	}

	[Fact]
	public void Un_invite_conserve_la_copie_dans_sa_boite()
	{
		Assert.False(AppointmentMailboxDelete.ShouldRemoveCallerCopy(
			"Alexandre.Gagnat@perle-rare.com",
			new[] { "ALEXANDRE.GAGNAT@PERLE-RARE.COM", "jean-guillaume.touze@orange.fr" },
			null));
		Assert.False(AppointmentMailboxDelete.ShouldRemoveCallerCopy(
			"ada@perle-rare.com",
			null,
			new[] { "Ada@perle-rare.com" }));
	}

	[Fact]
	public void Un_connecte_non_invite_est_retire_de_sa_boite()
	{
		Assert.True(AppointmentMailboxDelete.ShouldRemoveCallerCopy(
			"alexandre.gagnat@perle-rare.com",
			new[] { "jean-guillaume.touze@orange.fr" },
			new string[0]));
		Assert.True(AppointmentMailboxDelete.ShouldRemoveCallerCopy(
			"alexandre.gagnat@perle-rare.com",
			null,
			null));
	}

	[Fact]
	public void Supprimer_la_boite_organisatrice_efface_l_identifiant_stocke()
	{
		AppointmentMailboxDelete.Target target = AppointmentMailboxDelete.ForRequestedMailbox(81, 81, "AAMk-laurence-509312");
		Assert.Equal(81, target.MailboxId);
		Assert.Equal("AAMk-laurence-509312", target.AppointmentId);
		Assert.True(target.ClearStoredAppointmentId);
	}
}
