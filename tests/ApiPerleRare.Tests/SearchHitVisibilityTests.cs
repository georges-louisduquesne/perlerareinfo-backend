using ApiPerleRare.Services;
using Xunit;

namespace ApiPerleRare.Tests;

public class SearchHitVisibilityTests
{
	[Fact]
	public void Une_fiche_hors_perimetre_ne_sort_pas_dans_la_recherche()
	{
		Assert.False(SearchService.KeepSearchHit(false));
		Assert.True(SearchService.KeepSearchHit(true));
	}
}
