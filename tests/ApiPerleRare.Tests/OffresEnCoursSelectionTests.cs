using System;
using ApiPerleRare.Application.Events;
using Xunit;

namespace ApiPerleRare.Tests;

public class OffresEnCoursSelectionTests
{
	private static readonly DateTime Today = new DateTime(2026, 12, 10);

	private static OffresEnCoursSelection.Slice Row(string type, int id, DateTime date, uint bien = 1, uint contact = 2, uint conseiller = 3)
	{
		return new OffresEnCoursSelection.Slice(type, bien, contact, conseiller, id, date);
	}

	[Fact]
	public void Latest_offer_wins_even_when_an_agency_event_exists()
	{
		OffresEnCoursSelection.Slice[] rows =
		{
			Row(OffresEnCoursSelection.Offre, 10, Today.AddDays(-1)),
			Row(OffresEnCoursSelection.Refus, 11, Today.AddDays(-2)),
			Row("RV COMPROMIS", 12, Today),
		};
		Assert.Equal(10, OffresEnCoursSelection.Pick(rows, Today));
	}

	[Fact]
	public void Equal_refusal_date_hides_the_offer()
	{
		DateTime same = Today.AddDays(-3);
		OffresEnCoursSelection.Slice[] rows =
		{
			Row(OffresEnCoursSelection.Offre, 10, same),
			Row(OffresEnCoursSelection.Refus, 11, same),
		};
		Assert.Null(OffresEnCoursSelection.Pick(rows, Today));
	}

	[Fact]
	public void Accepted_offer_shows_only_without_an_agency_follow_up()
	{
		OffresEnCoursSelection.Slice[] open =
		{
			Row(OffresEnCoursSelection.Offre, 10, Today.AddDays(-5)),
			Row(OffresEnCoursSelection.Acceptee, 20, Today.AddDays(-1)),
		};
		Assert.Equal(20, OffresEnCoursSelection.Pick(open, Today));

		OffresEnCoursSelection.Slice[] closed =
		{
			Row(OffresEnCoursSelection.Offre, 10, Today.AddDays(-5)),
			Row(OffresEnCoursSelection.Acceptee, 20, Today.AddDays(-1)),
			Row("RV ACTE AUTHENT.", 30, Today),
		};
		Assert.Null(OffresEnCoursSelection.Pick(closed, Today));
	}

	[Fact]
	public void Refusal_shows_only_when_its_timestamp_is_exactly_today()
	{
		Assert.Equal(7, OffresEnCoursSelection.Pick(new[] { Row(OffresEnCoursSelection.Refus, 7, Today) }, Today));
		Assert.Null(OffresEnCoursSelection.Pick(new[] { Row(OffresEnCoursSelection.Refus, 7, Today.AddHours(10)) }, Today));
		Assert.Null(OffresEnCoursSelection.Pick(new[] { Row(OffresEnCoursSelection.Refus, 7, Today.AddDays(-1)) }, Today));
	}

	[Fact]
	public void Each_bien_contact_conseiller_is_chosen_on_its_own()
	{
		OffresEnCoursSelection.Slice[] rows =
		{
			Row(OffresEnCoursSelection.Offre, 1, Today, bien: 8),
			Row(OffresEnCoursSelection.Offre, 2, Today.AddDays(-4), bien: 9),
			Row(OffresEnCoursSelection.Refus, 3, Today.AddDays(-1), bien: 9),
		};
		Assert.Equal(new[] { 1 }, OffresEnCoursSelection.GoodEventIds(rows, Today));
	}

	[Theory]
	[InlineData(0, false)]
	[InlineData(1, true)]
	[InlineData(96, true)]
	[InlineData(400, true)]
	[InlineData(401, false)]
	public void Contact_id_filter_stays_small(int count, bool expected)
	{
		Assert.Equal(expected, OffresEnCoursSelection.FilterByContactIds(count));
	}

	[Fact]
	public void Aggregate_sql_filters_known_clients_instead_of_joining_contacts()
	{
		string sql = OffresEnCoursSelection.AggregateSql(new[] { "OFFRE", "O'HARE", "RV COMPROMIS" }, new uint[] { 10, 20 }, 7);
		Assert.Contains("FROM evenements", sql);
		Assert.DoesNotContain("contacts_recherche", sql);
		Assert.Contains("'OFFRE'", sql);
		Assert.Contains("'O''HARE'", sql);
		Assert.Contains("E_RefContact IN (10, 20)", sql);
		Assert.Contains("E_RefConseiller=7", sql);
		Assert.Contains("GROUP BY E_TypeEvenement, E_RefBien, E_RefContact, E_RefConseiller", sql);
		string open = OffresEnCoursSelection.AggregateSql(new[] { "OFFRE" }, new uint[] { 10 }, 0);
		Assert.DoesNotContain("E_RefConseiller=", open);
	}

	[Fact]
	public void Active_client_lookup_is_the_statut_predicate_only()
	{
		Assert.Equal("SELECT C_RefContact FROM contacts_recherche WHERE C_Statut='CLIENT ACTIF'", OffresEnCoursSelection.ActiveClientSql);
		Assert.Equal(60, OffresEnCoursSelection.ActiveClientTtl.TotalSeconds);
		Assert.Equal(new[] { "OFFRE", "OFFRE REFUSEE", "OFFRE ACCEPTEE" }, OffresEnCoursSelection.OfferTypes);
	}
}
