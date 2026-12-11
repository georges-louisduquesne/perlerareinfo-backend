using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.BiensNonVus;
using ApiPerleRare.Application.Contacts;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace ApiPerleRare.Tests;

public class BiensNonVusCountTests
{
	[Fact]
	public void Sql_sums_unread_active_properties_of_active_search_clients_for_every_role()
	{
		string sql = BiensNonVusCount.Sql;
		Assert.Equal(6, BiensNonVusCount.RoleCount);
		Assert.Equal(1, CountOf(sql, "cr.C_Apporteur = @login0"));
		Assert.Equal(1, CountOf(sql, "cr.C_2emeApporteur = @login1"));
		Assert.Equal(1, CountOf(sql, "cr.C_Negociateur = @login2"));
		Assert.Equal(1, CountOf(sql, "cr.C_2emeNegociateur = @login3"));
		Assert.Equal(1, CountOf(sql, "cr.C_NomFamilleConseiller = @login4"));
		Assert.Equal(1, CountOf(sql, "cr.C_2emeConseiller = @login5"));
		Assert.Equal(5, CountOf(sql, "UNION"));
		Assert.DoesNotContain(" OR ", sql);
		Assert.Equal(6, CountOf(sql, "cr.C_Statut = 'CLIENT ACTIF'"));
		Assert.Equal(6, CountOf(sql, "cr.C_TypeRecherche = '0'"));
		Assert.DoesNotContain("PROSPECT", sql);
		Assert.Equal(6, CountOf(sql, "pc.PC_Actif = 1 AND pc.PC_Vu = 0"));
		Assert.DoesNotContain("PC_Vu <> 1", sql);
		Assert.Equal(6, CountOf(sql, "p.P_DateFin IS NULL"));
		Assert.Equal(6, CountOf(sql, "NOT EXISTS"));
		Assert.Contains("e.E_Statut = 1", sql);
		Assert.Contains("'RV COMPROMIS'", sql);
		Assert.Contains("'RV ACTE AUTHENT.'", sql);
		Assert.Contains("'RV ACTE AUTHENT'", sql);
		Assert.Contains("COUNT(DISTINCT grp) AS nonlus", sql);
		Assert.Contains("GROUP BY C_RefContact, C_Prenom, C_NomFamille", sql);
		Assert.Equal(6, CountOf(sql, "COALESCE(NULLIF(p.P_DoublonPropertyId, ''), p.P_PropertyId) AS grp"));
	}

	[Fact]
	public void Sql_deduplicates_multi_agency_properties_per_contact_and_accueil_stats_follow_suit()
	{
		string sql = BiensNonVusCount.Sql;
		Assert.Equal(6, CountOf(sql, "COALESCE(NULLIF(p.P_DoublonPropertyId, ''), p.P_PropertyId)"));

		string accueilSql = ListContactsRechercheAccueilUseCase.BuildAnnoncesStatsSql("101,102");
		Assert.Contains("COUNT(DISTINCT CASE WHEN pc.PC_Vu = 0 THEN COALESCE(NULLIF(p.P_DoublonPropertyId, ''), p.P_PropertyId) END) AS nonlus", accueilSql);
		Assert.Contains("MIN(p.P_DateCreation) AS max_aff", accueilSql);
		Assert.DoesNotContain(" AS lus", accueilSql);
		Assert.DoesNotContain(" AS total", accueilSql);
		Assert.DoesNotContain(" AS demi", accueilSql);
		Assert.DoesNotContain(" AS complete", accueilSql);
		Assert.Contains("p.P_DateFin IS NULL AND pc.PC_Actif=1", accueilSql);
		Assert.Contains("USE INDEX (IX_property_contact_non_vus)", accueilSql);
		Assert.Contains("PC_RefContact IN (101,102)", accueilSql);
	}

	[Fact]
	public void Annonce_id_chunks_stay_on_the_contact_index()
	{
		uint[] ids = Enumerable.Range(1, 100).Select((i) => (uint)i).ToArray();
		string[] chunks = ListContactsRechercheAccueilUseCase.ChunkIdLists(ids, ListContactsRechercheAccueilUseCase.AnnonceContactChunk).ToArray();
		Assert.Equal(2, chunks.Length);
		Assert.Equal(80, chunks[0].Split(',').Length);
		Assert.Equal(20, chunks[1].Split(',').Length);
		Assert.StartsWith("1,", chunks[0]);
		Assert.EndsWith(",100", chunks[1]);
		Assert.Throws<ArgumentException>(() => ListContactsRechercheAccueilUseCase.BuildAnnoncesStatsSql("1; DROP TABLE evenements"));
		Assert.Throws<ArgumentException>(() => ListContactsRechercheAccueilUseCase.BuildAnnoncesStatsSql(""));
	}

	[Fact]
	public void Cache_serves_the_same_login_and_isolates_another()
	{
		using MemoryCache cache = new MemoryCache(new MemoryCacheOptions());
		int calls = 0;
		NonVusSnapshot Next()
		{
			calls++;
			return Snap(calls);
		}
		Assert.Equal(1L, BiensNonVusCount.GetOrCompute(cache, "alice", Next).Total);
		Assert.Equal(1L, BiensNonVusCount.GetOrCompute(cache, "alice", Next).Total);
		Assert.Equal(2L, BiensNonVusCount.GetOrCompute(cache, "bob", Next).Total);
		Assert.Equal(2, calls);
	}

	[Fact]
	public void Failed_count_is_not_cached()
	{
		using MemoryCache cache = new MemoryCache(new MemoryCacheOptions());
		Assert.Throws<InvalidOperationException>(() =>
			BiensNonVusCount.GetOrCompute(cache, "alice", () => throw new InvalidOperationException("boom")));
		Assert.Equal(4L, BiensNonVusCount.GetOrCompute(cache, "alice", () => Snap(4L)).Total);
	}

	[Fact]
	public void Expired_count_is_recomputed()
	{
		using MemoryCache cache = new MemoryCache(new MemoryCacheOptions());
		Assert.Equal(1L, BiensNonVusCount.GetOrCompute(cache, "alice", () => Snap(1L), TimeSpan.FromMilliseconds(20)).Total);
		Thread.Sleep(80);
		Assert.Equal(2L, BiensNonVusCount.GetOrCompute(cache, "alice", () => Snap(2L), TimeSpan.FromMilliseconds(20)).Total);
	}

	[Fact]
	public void Cache_ttl_covers_several_topbar_polls()
	{
		Assert.Equal(TimeSpan.FromMinutes(3), BiensNonVusCount.CacheTtl);
	}

	[Fact]
	public async Task Concurrent_calls_for_the_same_login_compute_once()
	{
		using MemoryCache cache = new MemoryCache(new MemoryCacheOptions());
		int calls = 0;
		using ManualResetEventSlim entered = new ManualResetEventSlim(false);
		using ManualResetEventSlim release = new ManualResetEventSlim(false);
		NonVusSnapshot Compute()
		{
			Interlocked.Increment(ref calls);
			entered.Set();
			Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
			return Snap(9L);
		}
		Task<NonVusSnapshot>[] tasks = new Task<NonVusSnapshot>[8];
		for (int i = 0; i < tasks.Length; i++)
		{
			tasks[i] = Task.Run(() => BiensNonVusCount.GetOrCompute(cache, "flight", Compute));
		}
		Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
		Thread.Sleep(150);
		release.Set();
		NonVusSnapshot[] results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(1, Volatile.Read(ref calls));
		foreach (NonVusSnapshot result in results)
		{
			Assert.Equal(9L, result.Total);
		}
		Assert.Equal(9L, BiensNonVusCount.GetOrCompute(cache, "flight", () => Snap(1L)).Total);
	}

	[Fact]
	public void ReadCount_accepts_the_scalar_types_the_driver_returns()
	{
		Assert.Equal(12L, BiensNonVusCount.ReadCount(12L));
		Assert.Equal(7L, BiensNonVusCount.ReadCount(7));
		Assert.Equal(-1L, BiensNonVusCount.ReadCount(null));
		Assert.Equal(-1L, BiensNonVusCount.ReadCount(DBNull.Value));
		Assert.Throws<Exception>(() => BiensNonVusCount.ReadCount("12"));
	}

	[Fact]
	public void Badge_is_the_sum_of_each_client_volume()
	{
		long total = BiensNonVusCount.Sum(new[]
		{
			new BienNonVuClient { Nonlus = 4 },
			new BienNonVuClient { Nonlus = 0 },
			new BienNonVuClient { Nonlus = 2 },
			null,
		});
		Assert.Equal(6L, total);
		Assert.Equal(0L, BiensNonVusCount.Sum(null));
	}

	private static NonVusSnapshot Snap(long total)
	{
		return new NonVusSnapshot { Total = total };
	}

	private static int CountOf(string text, string fragment)
	{
		int count = 0;
		int from = 0;
		while (true)
		{
			int at = text.IndexOf(fragment, from, StringComparison.Ordinal);
			if (at < 0)
			{
				return count;
			}
			count++;
			from = at + fragment.Length;
		}
	}
}
