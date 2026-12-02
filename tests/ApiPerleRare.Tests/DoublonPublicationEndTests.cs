using System;
using System.Collections.Generic;
using ApiPerleRare.Application.Doublons;
using Xunit;

namespace ApiPerleRare.Tests;

public class DoublonPublicationEndTests
{
	private static DoublonPublicationEnd.Member M(string id, string parent, bool open, string end = null)
	{
		return new DoublonPublicationEnd.Member(id, parent, open, end == null ? null : DateTime.Parse(end));
	}

	[Fact]
	public void OpenMembersToClose_closes_the_master_and_the_other_child_when_one_child_ends()
	{
		List<(string Id, DateTime End)> closed = DoublonPublicationEnd.OpenMembersToClose(new[]
		{
			M("master", "", true),
			M("a", "master", false, "2026-11-02"),
			M("b", "master", true),
			M("solo", "", true),
		});

		Assert.Equal(2, closed.Count);
		Assert.Equal("b", closed[0].Id);
		Assert.Equal("master", closed[1].Id);
		Assert.Equal(new DateTime(2026, 11, 2), closed[0].End);
	}

	[Fact]
	public void OpenMembersToClose_uses_the_earliest_end_in_the_group()
	{
		List<(string Id, DateTime End)> closed = DoublonPublicationEnd.OpenMembersToClose(new[]
		{
			M("master", "", false, "2026-12-01"),
			M("a", "master", false, "2026-10-15"),
			M("b", "master", true),
		});

		Assert.Single(closed);
		Assert.Equal("b", closed[0].Id);
		Assert.Equal(new DateTime(2026, 10, 15), closed[0].End);
	}

	[Fact]
	public void OpenMembersToClose_ignores_a_property_that_is_not_in_a_group()
	{
		List<(string Id, DateTime End)> closed = DoublonPublicationEnd.OpenMembersToClose(new[]
		{
			M("ended", "", false, "2026-11-01"),
			M("other", "", true),
		});
		Assert.Empty(closed);
	}

	[Fact]
	public void EarliestEnd_ignores_an_empty_sentinel_date()
	{
		Assert.Equal(new DateTime(2026, 11, 2), DoublonPublicationEnd.EarliestEnd(new DateTime(2026, 11, 2), null));
		Assert.Equal(new DateTime(2026, 10, 1), DoublonPublicationEnd.EarliestEnd(new DateTime(2026, 11, 2), new DateTime(2026, 10, 1)));
		Assert.Null(DoublonPublicationEnd.EarliestEnd(new DateTime(1, 1, 1), null));
	}

	[Fact]
	public void PropagateSql_closes_open_siblings_and_keeps_rattrapage_4()
	{
		Assert.Contains("SET s.P_State = 0", DoublonPublicationEnd.PropagateOpenSiblingsSql);
		Assert.Contains("s.P_DateFin = g.dateFin", DoublonPublicationEnd.PropagateOpenSiblingsSql);
		Assert.Contains("IFNULL(s.P_EstRattrapage, 0) <> 4", DoublonPublicationEnd.PropagateOpenSiblingsSql);
		Assert.Contains("MIN(c.P_DateFin)", DoublonPublicationEnd.PropagateOpenSiblingsSql);
	}
}
