using System;
using System.Collections.Generic;
using ApiPerleRare.Application.Doublons;
using Xunit;

namespace ApiPerleRare.Tests;

public class DoublonCandidateLogicTests
{
	private static DoublonCandidateLogic.Listing L(
		string id, string cp, double prix, double surface, DateTime? debut = null)
	{
		return new DoublonCandidateLogic.Listing(id, cp, prix, surface, debut, debut);
	}

	[Fact]
	public void BuildGroups_keeps_same_cp_price_and_surface_within_one_meter_from_size_3()
	{
		List<DoublonCandidateLogic.CandidateGroup> groups = DoublonCandidateLogic.BuildGroups(new[]
		{
			L("a", "92200", 5775, 132, new DateTime(2026, 10, 15)),
			L("b", "92200", 5775.4, 132.95, new DateTime(2026, 6, 24)),
			L("c", "92200", 5774.6, 132.4, new DateTime(2026, 9, 25)),
			L("far", "92200", 5775, 140, new DateTime(2026, 1, 1)),
			L("pair1", "75015", 269000, 25),
			L("pair2", "75015", 269000, 26),
		}, new HashSet<string>());

		Assert.Single(groups);
		Assert.Equal(3, groups[0].PropertyIds.Count);
		Assert.Equal(3, groups[0].PairCount);
		Assert.Equal("b", groups[0].PropertyIds[0]);
		Assert.Equal(5775, groups[0].Prix);
		Assert.Equal("92200", groups[0].Cp);
		Assert.Contains("a", groups[0].PropertyIds);
		Assert.Contains("c", groups[0].PropertyIds);
	}

	[Fact]
	public void BuildGroups_drops_a_fully_rejected_trio_and_sorts_by_pair_count_desc()
	{
		HashSet<string> rejected = new HashSet<string>
		{
			DoublonReviewLogic.CanonicalPairKey("a", "b"),
			DoublonReviewLogic.CanonicalPairKey("a", "c"),
			DoublonReviewLogic.CanonicalPairKey("b", "c"),
		};
		List<DoublonCandidateLogic.CandidateGroup> groups = DoublonCandidateLogic.BuildGroups(new[]
		{
			L("a", "92200", 5775, 132),
			L("b", "92200", 5775, 132.2),
			L("c", "92200", 5775, 132.8),
			L("w", "75016", 750000, 70),
			L("x", "75016", 750000, 70.3),
			L("y", "75016", 750000, 71),
			L("z", "75016", 750000, 70.8),
		}, rejected);

		Assert.Single(groups);
		Assert.Equal(4, groups[0].PropertyIds.Count);
		Assert.Equal(6, groups[0].PairCount);
		Assert.Equal("75016", groups[0].Cp);
	}

	[Fact]
	public void BuildGroups_does_not_chain_surfaces_more_than_one_meter_from_the_window_start()
	{
		List<DoublonCandidateLogic.Listing> listings = new List<DoublonCandidateLogic.Listing>();
		for (int surface = 28; surface <= 36; surface++)
		{
			listings.Add(L("s" + surface, "75018", 285000, surface));
		}
		List<DoublonCandidateLogic.CandidateGroup> groups = DoublonCandidateLogic.BuildGroups(listings, new HashSet<string>());
		Assert.All(groups, (DoublonCandidateLogic.CandidateGroup g) => Assert.True(g.SurfaceMax - g.SurfaceMin <= 1.001));
		Assert.DoesNotContain(groups, (DoublonCandidateLogic.CandidateGroup g) => g.PropertyIds.Count >= 5);
	}

	[Theory]
	[InlineData(7, null, true)]
	[InlineData(7, 202612011, false)]
	[InlineData(8, 202612011, true)]
	[InlineData(18, 202612020, true)]
	[InlineData(19, 202612021, false)]
	public void ShouldRebuild_follows_the_two_daily_slots(int hour, int? lastSlot, bool expected)
	{
		DateTime paris = new DateTime(2026, 12, 2, hour, 15, 0);
		Assert.Equal(expected, DoublonCandidateLogic.ShouldRebuild(lastSlot, paris));
	}
}
