using System;
using ApiPerleRare.Application.Mail;
using ApiPerleRare.Models;
using Xunit;

namespace ApiPerleRare.Tests;

public class AutomaticMailTests
{
	[Theory]
	[InlineData("OFFRE", true)]
	[InlineData(" offre acceptee ", true)]
	[InlineData("RV ACTE AUTHENT.", true)]
	[InlineData("rv acte authent", true)]
	[InlineData("CLIENT ACTIF > CLIENT Mort", true)]
	[InlineData("RV VISITE CLIENT", false)]
	[InlineData("REP. OFFRE", false)]
	[InlineData(null, false)]
	public void Watches_the_same_events_as_the_site(string type, bool expected)
	{
		Assert.Equal(expected, AutomaticMail.Watches(type));
	}

	[Fact]
	public void Offer_mail_matches_the_site_html()
	{
		AutomaticMailDraft mail = AutomaticMail.ForEvent(
			12,
			"OFFRE ACCEPTEE",
			"  DUPONT  ",
			"Offre à 1 < 2 & ok",
			2,
			new DateTime(2026, 11, 6, 11, 0, 0),
			"Marie DUPONT",
			"Paul MARTIN");
		Assert.Equal("evt:12", mail.Key);
		Assert.Equal("DOSSIER ACCEPTE DUPONT", mail.Subject);
		Assert.Equal("ct@perle-rare.com, mn@perle-rare.com, gld@perle-rare.com", mail.To);
		Assert.Equal("support@perle-rare.com", mail.FromEmail);
		Assert.True(mail.HighImportance);
		Assert.Equal(
			"<div>Offre à 1 &lt; 2 &amp; ok <br />\nNégociateur : Marie DUPONT <br />\nConseiller : Paul MARTIN</div>",
			mail.Html);
	}

	[Fact]
	public void Status_change_has_no_staff_block()
	{
		AutomaticMailDraft mail = AutomaticMail.ForEvent(
			4,
			"CLIENT ACTIF > CLIENT MORT",
			"DUPONT",
			"fin de suivi",
			2,
			new DateTime(2026, 12, 5, 9, 40, 0),
			"Marie DUPONT",
			"Paul MARTIN");
		Assert.Equal("CLIENT ACTIF > CLIENT MORT DUPONT", mail.Subject);
		Assert.Equal("<div>fin de suivi</div>", mail.Html);
	}

	[Fact]
	public void Appointment_subject_uses_the_stored_clock()
	{
		AutomaticMailDraft mail = AutomaticMail.ForEvent(
			8,
			"RV ACTE AUTHENT.",
			"DAHAN",
			"signature",
			2,
			new DateTime(2026, 11, 6, 11, 0, 0),
			"Marie DUPONT",
			"Paul MARTIN");
		Assert.Equal("RV SIGNATURE BAIL DAHAN le 06/11/26 à 11:00", mail.Subject);
	}

	[Fact]
	public void Visit_is_not_queued()
	{
		Assert.Null(AutomaticMail.ForEvent(1, "RV VISITE CLIENT", "MARTIN", "bonjour", 1, DateTime.Now, "", ""));
	}

	[Fact]
	public void Mandat_is_queued_only_on_the_transition()
	{
		ContactsRecherche before = Complete("PROSPECT ACTIF");
		ContactsRecherche after = Complete("CLIENT ACTIF");
		AutomaticMailDraft mail = AutomaticMail.ForMandat(before, after);
		Assert.Equal("mandat:9", mail.Key);
		Assert.Equal("Nouveau mandat signé !", mail.Subject);
		Assert.Equal("conseillers@perle-rare.com", mail.To);
		Assert.Contains("Mandat signé le : 2026-12-01", mail.Html);
		Assert.Contains("Type de mission : A", mail.Html);
		Assert.False(mail.HighImportance);
		Assert.Null(AutomaticMail.ForMandat(after, after));
		Assert.Null(AutomaticMail.ForMandat(before, Complete("PROSPECT ACTIF")));
	}

	[Fact]
	public void Prospect_without_an_address_is_kept_as_a_failure()
	{
		AutomaticMailDraft mail = AutomaticMail.ForProspect(15, "MARTIN", "Léa", "  ");
		Assert.Equal("prospect:15", mail.Key);
		Assert.Equal("failed", mail.InitialStatus);
		Assert.Equal("NOUVEAU PROSPECT : MARTIN Léa", mail.Subject);
		Assert.Contains("https://perle-rare.info/#/contact/15", mail.Html);
	}

	[Theory]
	[InlineData(1, "pending", 1)]
	[InlineData(4, "pending", 60)]
	[InlineData(5, "failed", 60)]
	public void Failures_are_retried_then_kept(int attempts, string status, int minutes)
	{
		Assert.Equal(status, AutomaticMail.StatusAfterFailure(attempts));
		Assert.Equal(minutes, AutomaticMail.RetryDelayMinutes(attempts));
	}

	private static ContactsRecherche Complete(string statut)
	{
		return new ContactsRecherche
		{
			CRefContact = 9,
			CStatut = statut,
			CNomFamilleConseiller = "CRAPPTREVISAN",
			CNegociateur = "ILERRE",
			CDate = new DateOnly(2026, 12, 1),
			CNumeroMandat = 42,
			CIdTypeMission = 1,
			CRecherche = "Paris 16"
		};
	}
}
