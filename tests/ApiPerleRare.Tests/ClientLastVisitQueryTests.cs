using System;
using System.Linq;
using System.Reflection;
using ApiPerleRare.Application.Catalog;
using ApiPerleRare.Application.Events;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ApiPerleRare.Tests;

public class ClientLastVisitQueryTests
{
	[Fact]
	public void Home_last_visits_skip_the_full_history_count()
	{
		Assert.True(ClientLastVisitQuery.SkipsFullHistoryCount(new EntityQuery
		{
			OrderBy = "eDate desc",
			Take = 10
		}));
		Assert.True(ClientLastVisitQuery.SkipsFullHistoryCount(new EntityQuery
		{
			OrderBy = "  eDate DESC  ",
			Take = 10
		}));
	}

	[Fact]
	public void Filtered_or_paged_calls_keep_the_history_count()
	{
		Assert.False(ClientLastVisitQuery.SkipsFullHistoryCount(new EntityQuery
		{
			OrderBy = "eDate desc",
			Take = 10,
			Where = "eTexte ne ''"
		}));
		EntityQuery paged = new EntityQuery
		{
			OrderBy = "eDate desc",
			Take = 10
		};
		typeof(EntityQuery).GetProperty(nameof(EntityQuery.Skip))!.SetValue(paged, 10);
		Assert.False(ClientLastVisitQuery.SkipsFullHistoryCount(paged));
		Assert.False(ClientLastVisitQuery.SkipsFullHistoryCount(new EntityQuery
		{
			OrderBy = "eDate asc",
			Take = 10
		}));
		Assert.False(ClientLastVisitQuery.SkipsFullHistoryCount(new EntityQuery
		{
			Take = 0
		}));
		Assert.False(ClientLastVisitQuery.SkipsFullHistoryCount(null));
	}

	[Fact]
	public void Merge_keeps_the_newest_visits_across_both_types()
	{
		DateTime day = new DateTime(2026, 12, 1);
		var seul = Enumerable.Range(0, 12)
			.Select((i) => (Id: 1000 + i, Date: day.AddHours(12 - i)))
			.ToArray();
		var client = Enumerable.Range(0, 8)
			.Select((i) => (Id: 2000 + i, Date: day.AddDays(-3).AddHours(i)))
			.ToArray();

		int[] top = ClientLastVisitQuery.MergeTopIds(seul.Concat(client), 10);

		Assert.Equal(10, top.Length);
		Assert.Equal(seul.OrderByDescending((row) => row.Date).Take(10).Select((row) => row.Id), top);
		Assert.DoesNotContain(top, (id) => id >= 2000);
	}

	[Fact]
	public void Merge_interleaves_types_by_date()
	{
		var rows = new (int Id, DateTime Date)[]
		{
			(1, new DateTime(2026, 11, 1, 9, 0, 0)),
			(2, new DateTime(2026, 11, 3, 9, 0, 0)),
			(3, new DateTime(2026, 11, 2, 9, 0, 0)),
			(4, new DateTime(2026, 11, 3, 9, 0, 0))
		};

		int[] top = ClientLastVisitQuery.MergeTopIds(rows, 3);

		Assert.Equal(new[] { 4, 2, 3 }, top);
	}

	[Fact]
	public void Top_of_one_visit_type_limits_in_sql_without_the_card_joins()
	{
		using ApplicationDbContext ctx = Create();
		DateTime today = new DateTime(2026, 12, 3);
		IQueryable<Evenements> datedActive = ctx.Evenements.AsNoTracking().Where((Evenements e) =>
			e.EStatut == 1 && e.EDate < today);
		string sql = ClientLastVisitQuery.TopOfType(datedActive, "RV VISITE CLIENT", 10)
			.Select((Evenements e) => new { e.ERefEvenement, e.EDate, e.ERefContact })
			.ToQueryString();

		Assert.Contains("LIMIT", sql);
		Assert.Contains("RV VISITE CLIENT", sql);
		Assert.Contains("E_Date", sql);
		Assert.DoesNotContain("contacts_recherche", sql, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("biens", sql, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("intermediaires_directs", sql, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("COUNT(", sql, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void Next_window_keeps_the_same_date_order_with_an_offset()
	{
		using ApplicationDbContext ctx = Create();
		DateTime today = new DateTime(2026, 12, 3);
		IQueryable<Evenements> datedActive = ctx.Evenements.AsNoTracking().Where((Evenements e) =>
			e.EStatut == 1 && e.EDate < today);
		string sql = ClientLastVisitQuery.TopOfType(datedActive, "RV VISITE SEUL", 40, 40)
			.Select((Evenements e) => e.ERefEvenement)
			.ToQueryString();

		Assert.Contains("OFFSET", sql);
		Assert.Contains("RV VISITE SEUL", sql);
		Assert.DoesNotContain("contacts_recherche", sql, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void Candidate_window_covers_a_few_non_client_visits()
	{
		Assert.Equal(0, ClientLastVisitQuery.CandidateWindow(0));
		Assert.Equal(40, ClientLastVisitQuery.CandidateWindow(10));
		Assert.Equal(320, ClientLastVisitQuery.MaxCandidatesPerType(10));
	}

	[Fact]
	public void Home_contact_keeps_active_and_dead_clients_only()
	{
		Assert.True(ClientLastVisitQuery.AcceptsHomeContact("CLIENT ACTIF", false, null, null, null, null, null, null, null));
		Assert.True(ClientLastVisitQuery.AcceptsHomeContact("CLIENT MORT", false, "x", null, null, null, null, null, null));
		Assert.False(ClientLastVisitQuery.AcceptsHomeContact("PROSPECT ACTIF", false, null, null, null, null, null, null, null));
		Assert.False(ClientLastVisitQuery.AcceptsHomeContact(null, false, null, null, null, null, null, null, null));
	}

	[Fact]
	public void Filtered_home_keeps_a_visit_when_the_login_is_any_role()
	{
		Assert.True(ClientLastVisitQuery.AcceptsHomeContact(
			"CLIENT ACTIF", true, "ada", null, null, null, "Ada", null, null));
		Assert.False(ClientLastVisitQuery.AcceptsHomeContact(
			"CLIENT ACTIF", true, "ada", "bob", null, null, null, null, null));
		Assert.True(ClientLastVisitQuery.AcceptsHomeContact(
			"CLIENT MORT", true, "", "bob", null, null, null, null, null));
	}

	private static ApplicationDbContext Create()
	{
		DbContextOptions<ApplicationDbContext> options = new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseMySql(
				"Server=127.0.0.1;Database=perle;User=x;Password=x",
				ServerVersion.Parse("10.5.23-mariadb"))
			.Options;
		return new ApplicationDbContext(options);
	}
}
