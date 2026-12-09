using System.Collections.Generic;
using ApiPerleRare.Application.Doublons;
using Xunit;

namespace ApiPerleRare.Tests;

public class DoublonRepublicationLogicTests
{
	private const string Text = "same-ad";

	private static DoublonRepublicationLogic.Row Row(
		string id,
		string parent,
		string num,
		string rue,
		double surface,
		string text,
		string transaction = "A")
	{
		return new DoublonRepublicationLogic.Row(id, parent, "75015", num, rue, surface, text, transaction);
	}

	[Fact]
	public void TwinsToLink_attaches_a_later_crawl_and_a_price_change_to_the_confirmed_group()
	{
		// Le maître réel n’a pas d’adresse : les enfants à l’adresse portent le lien.
		List<DoublonRepublicationLogic.Link> links = DoublonRepublicationLogic.TwinsToLink(new[]
		{
			Row("child-1", "master", "58", "Avenue Émile Zola", 96, Text),
			Row("child-2", "master", "58", "Avenue Emile Zola", 96, Text),
			Row("later", "", "58", "Avenue Emile Zola", 96, Text),
			Row("repriced", "", "58", "avenue emile zola", 96.4, Text),
			Row("other", "", "58", "Avenue Emile Zola", 96, "autre-annonce"),
		}, null);

		Assert.Equal(2, links.Count);
		Assert.Equal("later", links[0].Id);
		Assert.Equal("master", links[0].MasterId);
		Assert.Equal("repriced", links[1].Id);
		Assert.Equal("master", links[1].MasterId);
	}

	[Fact]
	public void TwinsToLink_skips_a_pair_marked_not_duplicate()
	{
		string rejected = DoublonReviewLogic.CanonicalPairKey("repriced", "child-1");
		List<DoublonRepublicationLogic.Link> links = DoublonRepublicationLogic.TwinsToLink(new[]
		{
			Row("child-1", "master", "58", "Avenue Emile Zola", 96, Text),
			Row("later", "", "58", "Avenue Emile Zola", 96, Text),
			Row("repriced", "", "58", "Avenue Emile Zola", 96, Text),
		}, new HashSet<string> { rejected });

		Assert.Single(links);
		Assert.Equal("later", links[0].Id);
		Assert.Equal("master", links[0].MasterId);
	}

	[Fact]
	public void TwinsToLink_does_not_merge_two_orphans_without_a_confirmed_group()
	{
		List<DoublonRepublicationLogic.Link> links = DoublonRepublicationLogic.TwinsToLink(new[]
		{
			Row("a", "", "58", "Avenue Emile Zola", 96, Text),
			Row("b", "", "58", "Avenue Emile Zola", 96, Text),
		}, null);

		Assert.Empty(links);
	}

	[Fact]
	public void TwinsToLink_skips_a_different_surface_transaction_or_address()
	{
		List<DoublonRepublicationLogic.Link> links = DoublonRepublicationLogic.TwinsToLink(new[]
		{
			Row("child", "master", "58", "Avenue Emile Zola", 96, Text),
			Row("bigger", "", "58", "Avenue Emile Zola", 98, Text),
			Row("rent", "", "58", "Avenue Emile Zola", 96, Text, "L"),
			Row("elsewhere", "", "12", "Rue de Rivoli", 96, Text),
		}, null);

		Assert.Empty(links);
	}

	[Fact]
	public void AddressKey_folds_accents_and_requires_a_street_number()
	{
		Assert.Equal(
			DoublonRepublicationLogic.AddressKey("75015", "58", "Avenue Émile Zola"),
			DoublonRepublicationLogic.AddressKey("75015", "58", "avenue emile zola"));
		Assert.Equal("", DoublonRepublicationLogic.AddressKey("75015", "", "Avenue Emile Zola"));
	}

	[Fact]
	public void Sql_only_links_open_properties_and_keeps_rattrapage_4()
	{
		Assert.Contains("CHAR_LENGTH(P_Description) >= 80", DoublonRepublicationLogic.SelectOpenSql);
		Assert.Contains("IFNULL(P_EstRattrapage, 0) <> 4", DoublonRepublicationLogic.LinkSql);
		Assert.Contains("P_DoublonPropertyId IS NULL OR P_DoublonPropertyId = ''", DoublonRepublicationLogic.LinkSql);
		Assert.Contains("P_State = 1", DoublonRepublicationLogic.SelectCohortSql);
	}
}
