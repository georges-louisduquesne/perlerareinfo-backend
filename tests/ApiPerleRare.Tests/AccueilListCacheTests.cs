using ApiPerleRare.Application.Contacts;
using Xunit;

namespace ApiPerleRare.Tests;

public class AccueilListCacheTests
{
	[Fact]
	public void ListKey_isolates_login_filter_and_query()
	{
		string alice = AccueilListCache.ListKey("alice", false, "CStatut eq 'CLIENT ACTIF'", "cNomFamille asc", 0, 0, 0, 1);
		string bob = AccueilListCache.ListKey("bob", false, "CStatut eq 'CLIENT ACTIF'", "cNomFamille asc", 0, 0, 0, 1);
		string filtered = AccueilListCache.ListKey("alice", true, "CStatut eq 'CLIENT ACTIF'", "cNomFamille asc", 0, 0, 0, 1);
		string withAds = AccueilListCache.ListKey("alice", false, "CStatut eq 'CLIENT ACTIF'", "cNomFamille asc", 0, 0, 1, 1);
		Assert.NotEqual(alice, bob);
		Assert.NotEqual(alice, filtered);
		Assert.NotEqual(alice, withAds);
		Assert.Equal(alice, AccueilListCache.ListKey("alice", false, "CStatut eq 'CLIENT ACTIF'", "cNomFamille asc", 0, 0, 0, 1));
	}

	[Fact]
	public void AnnoncesKey_isolates_login_and_filter()
	{
		string alice = AccueilListCache.AnnoncesKey("alice", false, "CStatut eq 'CLIENT ACTIF'");
		Assert.NotEqual(alice, AccueilListCache.AnnoncesKey("alice", true, "CStatut eq 'CLIENT ACTIF'"));
		Assert.NotEqual(alice, AccueilListCache.AnnoncesKey("bob", false, "CStatut eq 'CLIENT ACTIF'"));
		Assert.Equal(20, AccueilListCache.Ttl.TotalSeconds);
	}
}
